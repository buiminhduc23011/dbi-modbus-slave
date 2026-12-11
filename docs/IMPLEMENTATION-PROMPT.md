# Implementation brief — DBI Modbus Slave

> **Mục đích:** brief giao việc cho AI/dev bắt đầu triển khai repo này. Đọc kèm [`requirements-detailed.md`](requirements-detailed.md) (binding), [`dbi-modbus-slave-spec.md`](dbi-modbus-slave-spec.md), [`protocol-conformance.md`](protocol-conformance.md) và [`AGENT-PROMPT.md`](AGENT-PROMPT.md) (prompt copy-paste).
>
> **Ngày:** 12/12/2026

---

## 1. Mục tiêu

Xây dựng **DBI Modbus Slave** — Modbus server/slave simulator đa thiết bị:

- Core .NET 8 cross-platform, không phụ thuộc UI.
- WinForms .NET 8 cho desktop.
- CLI headless cho CI.
- Protocol đúng trước, tính năng đủ sau.

**Không làm trong giai đoạn này:**

- Không viết master/poll (đã có `dbi-modbus-poll`).
- Không tích hợp fieldbus khác.
- Không làm PLC logic đầy đủ.
- Không sao chép mã/asset của Witte Software.

---

## 2. Quyết định đã chốt

1. Repo: `dbi-modbus-slave`; solution `DBI.ModbusSlave.sln`.
2. UI WinForms; Core `net8.0`; App `net8.0-windows`.
3. Data model **per-device**, không dùng global store.
4. Transport thật: TCP, UDP, RTU serial, ASCII serial, RTU-over-TCP/UDP.
5. FC P0: 01, 02, 03, 04, 05, 06, 0F, 10.
6. Exception 01/02/03/04; broadcast serial đúng; CRC/LRC sai thì im lặng.
7. Test vector trước, tính năng sau.
8. Không reference repo `dbi-modbus-poll`; copy prototype nếu cần.
9. Docs là nguồn sự thật; thay đổi hành vi phải cập nhật docs + test.

---

## 3. Phase 0 — scaffold và nền tảng

### 3.1. Tạo solution

```
src/DBI.ModbusSlave.Core/        net8.0
src/DBI.ModbusSlave.App/         net8.0-windows, WinForms
src/DBI.ModbusSlave.Cli/         net8.0
src/DBI.ModbusSlave.Automation/  net8.0-windows (COM, có thể để sau)
src/DBI.ModbusSlave.Tests/       net8.0 (xUnit)
```

- Bật `Nullable`, `ImplicitUsings`, `TreatWarningsAsErrors` cho Core/Tests.
- Core không reference `System.Windows.Forms` hay project Windows.
- App reference Core; Cli reference Core; Tests reference Core (+ App nếu test UI).

### 3.1a. Branding, versioning, packaging (bổ sung từ repo poll)

Bắt buộc áp dụng ngay từ Phase 0:

1. `Directory.Build.props` ở root:
   - `Version` 0.1.0, `Company` Data Bridge Industrial (DBI), `Authors` DBI,
     `Copyright`, `RepositoryUrl` https://dbivn.com/, bỏ source revision trong InformationalVersion.
2. `AppInfo` trong Core:
   - Đọc Product/Version/Company từ assembly; strip `+hash`; fallback assembly version.
   - `WebsiteUrl`, `WebsiteDisplay`, `OpenWebsite()`.
3. App:
   - `<Product>DBI Modbus Slave</Product>`, `<Description>...</Description>`.
   - Title bar `DBI Modbus Slave vX.Y.Z`.
   - Footer `vX.Y.Z • dbivn.com`, click mở website.
   - `AboutDialog`: product/version/company/runtime/OS/protocol engine/website/copyright, nút Copy info.
   - `App.ico` cho form/taskbar/About/installer.
4. UI convention:
   - `DialogLayout`: fields auto-size + scroll, buttons bottom, clamp theo working area.
   - Checkbox/RadioButton `AutoSize = true`; dialog nhiều field `Sizable`.
   - Kiểm tra 1024×768 và 200% DPI.
5. Start failure:
   - `StartAsync` trả result success/error code/message/exception.
   - UI MessageBox một lần + status Faulted; không auto-retry mặc định.
   - `StateChanged` event; UI cập nhật qua `BeginInvoke`, guard dispose/handle.
6. Recent profiles:
   - Max 10, dedupe theo stable ID/fingerprint, file lỗi bỏ qua.
   - Lưu `%LOCALAPPDATA%\DBI\Modbus Slave\recent.json`.
7. Packaging:
   - `build/build-installer.ps1` + `installer/DBI.ModbusSlave.iss`.
   - Output `artifacts/installer/DBI-ModbusSlave-Setup-<version>.exe`.
   - Hỗ trợ `-Version`, `-Configuration`, `-Runtime`, `-SkipTests`, `-SkipInstaller`.
   - Thiếu ISCC và không `-SkipInstaller` → fail rõ.
   - Repo này sở hữu installer riêng; suite installer do repo poll quản lý.

### 3.2. Copy prototype có chọn lọc

Từ `C:\Users\ducbu\Documents\GitHub\dbi-modbus-poll`:

| File | Dùng để |
|---|---|
| `src/DBI.ModbusPoll.Core/ModbusSlaveServer.cs` | Tham khảo store + TCP/UDP/RTU-over-TCP; **phải refactor** sang per-device |
| `src/DBI.ModbusPoll.Core/ValueCodec.cs` | Codec 16/32/64-bit, float/double, word order |
| `src/DBI.ModbusPoll.Core/ModbusAddress.cs` | Quy ước địa chỉ, PLC base, 5/6 digit |
| `src/DBI.ModbusPoll.Core/DisplayFormat.cs` | Format hiển thị |
| `src/DBI.ModbusPoll.Core/AdvancedTransports.cs` | Tham khảo CRC/LRC, framing |

**Không copy nguyên trạng:** prototype dùng một store chung cho mọi unit ID, không có serial thật, không có config. Chỉ lấy thuật toán/codec, viết lại data model.

### 3.3. Golden vector trước

Tạo `DBI.ModbusSlave.Tests/Conformance/` với vector cho:

- FC01/02/03/04/05/06/0F/10
- Exception 01/02/03/04
- CRC/LRC
- MBAP encode/decode
- Broadcast serial
- Negative matrix trong [`protocol-conformance.md`](protocol-conformance.md)

Vector nên ở dạng dễ đọc:

```csharp
[Fact]
public void FC03_ReadTwoHoldingRegisters_ReturnsBigEndianValues()
{
    var device = TestDevice.WithHoldingRegisters(0, 10, 20);
    var response = device.HandlePdu(0x03, [0x03, 0x00, 0x00, 0x00, 0x02]);
    Assert.Equal(new byte[] { 0x03, 0x04, 0x00, 0x0A, 0x00, 0x14 }, response);
}
```

### 3.4. DoD Phase 0

- [ ] Solution build sạch Debug/Release.
- [ ] Core target `net8.0`, build được trên Linux CI.
- [ ] Có data model `SlaveDevice` + 4 area, chưa cần transport.
- [ ] Có PDU dispatcher + 8 FC P0 + exception.
- [ ] Toàn bộ golden vector P0 pass.
- [ ] Có test CRC/LRC.
- [ ] `Directory.Build.props` + `AppInfo` + footer/About/title bar dùng cùng version.
- [ ] App có icon; dialog layout auto-size/scroll; kiểm tra 200% DPI.
- [ ] `build/build-installer.ps1 -SkipInstaller` chạy được.
- [ ] Có test start failure (port bận) và recent profile dedupe/hỏng file.
- [ ] README/docs khớp code.

---

## 4. Phase 1 — MVP

Thứ tự đề xuất:

1. **Data model per-device** + block/access/snapshot.
2. **PDU engine** + FC P0 + exception + counters.
3. **TCP server** + MBAP + nhiều client.
4. **Serial RTU/ASCII** + framing + timing + unit filter + broadcast.
5. **WinForms tối thiểu**: start/stop, chọn transport, grid 4 vùng, sửa giá trị, traffic.
6. **Workspace JSON + CSV import/export**.
7. **Integration test** với master DBI Modbus Poll và pymodbus.

### DoD Phase 1

- [ ] Master TCP đọc/ghi 4 vùng thành công.
- [ ] Master RTU qua com0com đọc/ghi thành công.
- [ ] Nhiều device cùng lúc, dữ liệu độc lập.
- [ ] Exception đúng cho địa chỉ/quantity/value sai.
- [ ] Broadcast serial không response; write vẫn áp dụng.
- [ ] UI start/stop, sửa giá trị, traffic hoạt động.
- [ ] Workspace lưu/khôi phục.
- [ ] Không crash khi client ngắt đột ngột.

---

## 5. Phase 2 — Parity

- FC08/0B/11/16/17/2B/0E.
- UDP, RTU-over-TCP/UDP, IPv6.
- 28 format, scaling, conditional color, font, address base.
- Simulation: ramp/sine/random/toggle/formula.
- Fault injection: exception/delay/drop/corrupt/disconnect/duplicate/silent.
- MDI, chart, print, COM automation, `.mbs`, CLI.
- Traffic filter/stats/log.

### DoD Phase 2

- [ ] Đối chiếu hành vi với Modbus Slave trên cùng kịch bản.
- [ ] Fault injection có test cho từng action.
- [ ] CLI chạy headless trên Linux.
- [ ] Interop với ít nhất 2 master độc lập.
- [ ] Load test 100 device/50 client/1000 req/s đạt.
- [ ] Soak 24h ổn định.

---

## 6. Quy tắc code

- **Không** dùng `lock` toàn cục cho mọi device; lock theo device/area.
- **Không** chạy simulation/fault delay trong thread accept.
- **Không** để exception .NET thoát ra protocol handler; map sang exception 04.
- **Không** trả response cho frame CRC/LRC sai.
- **Không** dùng `ushort` overflow im lặng; kiểm tra bằng `int`.
- **Không** hardcode 65536 cho mọi vùng; tôn trọng block đã cấu hình.
- **Không** block UI thread bằng I/O; dùng async và queue.
- **Không** thêm dependency nặng nếu BCL đủ.
- Code style theo repo `dbi-modbus-poll`: file-scoped namespace, nullable, async có `CancellationToken`.
- Mỗi handler mới phải có golden vector + negative test + cập nhật docs.

---

## 7. Test bắt buộc

| Loại | Nội dung |
|---|---|
| Unit | PDU encode/decode, validate, data model, codec, CRC/LRC |
| Conformance | Golden vector từng FC, exception, negative matrix |
| Integration | TCP nhiều client, UDP, serial com0com, broadcast, reconnect |
| Interop | DBI Modbus Poll, pymodbus, mbpoll |
| Fuzz | PDU ngẫu nhiên, frame cắt, CRC sai; không crash |
| Load | 100 device, 50 client, 1000 req/s |
| Soak | 24h, memory ổn định |
| UI | Grid, format, workspace, traffic, start/stop |

---

## 8. Câu hỏi phải chốt trước khi code thêm

1. Có cần hỗ trợ "auto map 0–65535" cho device không, hay bắt buộc khai báo block?
2. TCP unit ID policy mặc định: `strict`, `ignoreUnitId`, hay `map`?
3. Serial unit không khớp: im lặng (khuyến nghị) hay exception?
4. FC không hỗ trợ trên TCP: exception 01 hay đóng connection?
5. Có cần giữ tương thích workspace với Modbus Poll ở mức nào?
6. Có cần UI tiếng Việt ngay từ Phase 1 không?
7. Có cần TLS ngay trong bản 1.0 hay để P2?

> Mặc định đề xuất: block bắt buộc; TCP `strict` + tùy chọn ignore; serial im lặng; FC lạ trả exception 01; workspace riêng; UI tiếng Anh trước; TLS P2.

---

## 9. Lệnh tham khảo

```powershell
dotnet new sln -n DBI.ModbusSlave
dotnet new classlib -n DBI.ModbusSlave.Core -f net8.0 -o src/DBI.ModbusSlave.Core
dotnet new winforms -n DBI.ModbusSlave.App -f net8.0-windows -o src/DBI.ModbusSlave.App
dotnet new console -n DBI.ModbusSlave.Cli -f net8.0 -o src/DBI.ModbusSlave.Cli
dotnet new xunit -n DBI.ModbusSlave.Tests -f net8.0 -o src/DBI.ModbusSlave.Tests
dotnet sln add src/DBI.ModbusSlave.Core src/DBI.ModbusSlave.App src/DBI.ModbusSlave.Cli src/DBI.ModbusSlave.Tests
dotnet build
dotnet test
```
