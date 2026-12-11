# Đặc tả chức năng — DBI Modbus Slave

> **Phiên bản:** 0.1 (Draft) — 11/12/2026
>
> **Trạng thái:** requirements, chưa scaffold code.
>
> **Nguồn yêu cầu:** [`modbus-slave-research.md`](modbus-slave-research.md), [`modbus-slave-parity-matrix.md`](modbus-slave-parity-matrix.md), [`protocol-conformance.md`](protocol-conformance.md).

---

## 1. Mục đích và phạm vi

DBI Modbus Slave là ứng dụng giả lập **Modbus server/slave** đa thiết bị, dùng để:

- Test master/client trước khi có thiết bị thật.
- Mô phỏng dữ liệu, thay đổi giá trị, inject lỗi.
- Chạy trong CI dưới dạng headless server.
- Kiểm tra protocol, timeout, reconnect, exception, scaling.

### 1.1. Trong phạm vi

- Modbus TCP, UDP, RTU serial, ASCII serial, RTU-over-TCP, RTU-over-UDP.
- Nhiều device/unit ID, nhiều vùng dữ liệu, cấu hình linh hoạt.
- Function code 01, 02, 03, 04, 05, 06, 08, 0B, 0F, 10, 11, 16, 17, 2B/0E.
- Exception, validate frame, broadcast, counters.
- Simulation, fault injection, traffic monitor, log.
- Workspace, register map CSV/JSON, import/export `.mbs` best-effort.
- UI WinForms, CLI headless, OLE/COM.

### 1.2. Ngoài phạm vi

- Không phải **master/client** (đã có DBI Modbus Poll).
- Không phải packet sniffer thụ động; chỉ thấy traffic của chính server.
- Không thay thế PLC logic đầy đủ; simulation chỉ ở mức register/coil và formula đơn giản.
- Không chứng nhận an toàn chức năng (SIL/PL).
- Không hỗ trợ fieldbus khác (Profibus, BACnet, OPC UA...) trong bản 1.0.

---

## 2. Người dùng và use case

### 2.1. Personas

| Persona | Nhu cầu |
|---|---|
| Kỹ sư tích hợp/SCADA | Giả lập nhanh thiết bị, sửa giá trị, xem traffic |
| Lập trình viên master | Test exception, timeout, reconnect, dữ liệu biên |
| QA/DevOps | Chạy slave headless trong pipeline, config-as-code |
| Nhà sản xuất thiết bị | Mô phỏng nhiều unit ID, nhiều profile |

### 2.2. Use case chính

1. **Giả lập thiết bị đơn giản:** 1 unit ID, 100 holding register, TCP port 502; master đọc/ghi.
2. **Nhiều thiết bị:** 20 unit ID trên cùng TCP server, mỗi unit có dữ liệu riêng.
3. **Test exception:** master đọc địa chỉ ngoài vùng → nhận exception 02.
4. **Test timeout:** inject delay 5 giây hoặc drop request.
5. **Test reconnect:** đóng connection sau 10 request.
6. **Mô phỏng dữ liệu:** holding register 0 tăng dần, register 2/3 là float nhiệt độ dao động.
7. **Test serial:** master RTU qua COM ảo, slave trả lời đúng CRC và unit ID.
8. **CI:** CLI đọc `devices.json`, chạy 60 giây, log traffic, trả exit code.

---

## 3. Kiến trúc

```
┌──────────────────────────────────────────────────────────────┐
│ Hosts                                                         │
│  WinForms App        CLI (headless)        COM Automation     │
└───────────────┬──────────────────┬──────────────────┬────────┘
                │                  │                  │
┌───────────────▼──────────────────▼──────────────────▼────────┐
│ DBI.ModbusSlave.Core                                          │
│                                                               │
│  ┌─────────────┐  ┌──────────────┐  ┌────────────────────┐   │
│  │ Transport   │→ │ Protocol     │→ │ Data               │   │
│  │ TCP/UDP/    │  │ PDU parse,   │  │ Device, Area,      │   │
│  │ Serial,     │  │ dispatch,    │  │ Block, Snapshot,   │   │
│  │ framing     │  │ exception    │  │ Transaction        │   │
│  └─────────────┘  └──────────────┘  └────────────────────┘   │
│         │                 │                    │              │
│  ┌──────▼──────┐  ┌───────▼────────┐  ┌────────▼───────────┐ │
│  │ Simulation  │  │ FaultInjection │  │ Observability      │ │
│  │ behaviors   │  │ rules          │  │ traffic, stats,log │ │
│  └─────────────┘  └────────────────┘  └────────────────────┘ │
│                                                               │
│  Configuration (workspace, profile, CSV)                      │
└───────────────────────────────────────────────────────────────┘
```

### 3.1. Nguyên tắc

- **Core không reference WinForms**, target `net8.0`; UI target `net8.0-windows`.
- Transport, Protocol, Data tách biệt; protocol handler không biết TCP hay serial.
- Mỗi device có lock/transaction riêng; không có global lock cho toàn bộ server.
- UI nhận change event đã coalesce; không poll toàn bộ grid.
- Mọi response đi qua một pipeline chung để thống nhất validate, fault injection, logging.

### 3.2. Luồng xử lý request

```
Frame → Transport decode → Unit ID routing → Fault policy
      → PDU validate → Function handler → Data transaction
      → Response encode → Fault policy (response) → Transport write
      → Traffic record + counters
```

---

## 4. Data model

### 4.1. Thực thể

```
SlaveServer
 ├─ TransportConfig
 ├─ List<SlaveDevice>
 │   ├─ UnitId, Name, Enabled, Description
 │   ├─ AreaSet
 │   │   ├─ Coils
 │   │   ├─ DiscreteInputs
 │   │   ├─ HoldingRegisters
 │   │   └─ InputRegisters
 │   ├─ List<ValueDefinition>
 │   ├─ List<SimulationBehavior>
 │   └─ List<FaultRule>
 └─ Workspace
```

### 4.2. Area và Block

- Mỗi area gồm một hoặc nhiều **block** rời: `{ start, length, defaultValue, access }`.
- Địa chỉ không khai báo → exception 02 (trừ khi bật "auto map toàn dải 0–65535" cho tương thích).
- Dữ liệu gốc là `ushort` (register) và `bool` (bit). Format/scaling chỉ là view.
- Access:
  - `readWrite`: master đọc và ghi.
  - `readOnly`: master chỉ đọc; ghi → exception 02 hoặc 04 theo policy.
  - `writeOnly`: ít dùng, dành cho test đặc biệt.
- UI luôn sửa được mọi vùng, kể cả input/discrete.

### 4.3. ValueDefinition

Một giá trị logic ánh xạ lên một hoặc nhiều register:

```json
{
  "area": "holdingRegisters",
  "address": 2,
  "name": "Temperature",
  "type": "float32",
  "wordOrder": "ABCD",
  "scale": 1.0,
  "offset": 0.0,
  "unit": "degC",
  "format": "0.00",
  "initial": 25.0,
  "access": "readWrite",
  "description": "Ambient temperature"
}
```

Hỗ trợ type: `int16`, `uint16`, `int32`, `uint32`, `int64`, `uint64`, `float32`, `float64`, `bool`, `bit`.

### 4.4. Quy tắc nhất quán

- Đọc nhiều register: lấy snapshot dưới lock của device, sau đó encode ngoài lock.
- Ghi nhiều register: validate toàn bộ trước, áp dụng trong một transaction.
- Formula/simulation chạy trên scheduler riêng, không chạy trong request thread.
- Change event chỉ phát khi giá trị thực sự đổi; coalesce tối đa 50–100 ms cho UI.

---

## 5. Transport

### 5.1. TCP

- Listen trên `IPAddress` cấu hình hoặc `Any`; port 0 → ephemeral, hiển thị port thực.
- MBAP: transaction ID echo, protocol ID 0, length = unit + PDU, unit ID.
- Hỗ trợ nhiều request liên tiếp trên cùng connection; response đúng thứ tự.
- Max PDU 253 byte; frame lỗi → đóng connection hoặc bỏ qua theo policy.
- Max clients cấu hình; client chậm không block accept loop.
- Optional: keepalive, idle timeout, TLS (P2).

### 5.2. Serial RTU

- Cấu hình: port, baud, data bits, parity, stop bits, RTS toggle, read timeout.
- Frame: `unit + PDU + CRC16` (CRC low byte trước).
- Timing: t3.5 giữa frame; t1.5 trong frame; với baud > 19200 dùng mốc cố định (thường 1.75 ms).
- CRC sai → bỏ frame im lặng.
- Unit không khớp → bỏ frame im lặng (trừ broadcast 0).
- Echo removal cho adapter RS485/RS232.

### 5.3. Serial ASCII

- Frame: `:` + hex(unit + PDU + LRC) + CRLF.
- LRC sai → bỏ frame im lặng.
- Timeout giữa các ký tự (mặc định 1 giây).
- Unit không khớp → bỏ frame.

### 5.4. UDP / RTU-over-TCP/UDP

- UDP: MBAP + PDU; trả về đúng endpoint gửi.
- RTU-over-TCP/UDP: RTU ADU nguyên bản; dùng cho gateway/thiết bị đặc biệt.
- Ghi rõ trong UI đây là biến thể không chuẩn hóa.

---

## 6. Protocol engine

### 6.1. Dispatch

- `FunctionCode` enum; handler registry.
- Handler nhận `ReadOnlySpan<byte> pdu`, `SlaveDevice`, `RequestContext`.
- Trả `PduResult` gồm response PDU hoặc exception.
- Mọi handler phải validate độ dài tối thiểu trước khi đọc byte.

### 6.2. Validate chung

- Quantity và byte count theo từng FC.
- Địa chỉ + quantity không vượt block và không overflow `ushort`.
- FC05 chỉ nhận `0x0000`/`0xFF00`.
- FC10/FC17 byte count phải khớp quantity × 2.
- FC0F byte count phải khớp `(quantity + 7) / 8`.
- PDU thừa byte: bỏ qua hay exception tùy policy; mặc định bỏ qua phần thừa.

### 6.3. Exception

| Code | Tên | Khi dùng |
|---|---|---|
| 01 | Illegal Function | FC không hỗ trợ |
| 02 | Illegal Data Address | Địa chỉ ngoài vùng/không tồn tại |
| 03 | Illegal Data Value | Quantity/byte count/value sai |
| 04 | Server Device Failure | Lỗi nội bộ, exception policy |
| 05 | Acknowledge | Chấp nhận nhưng xử lý lâu |
| 06 | Server Device Busy | Đang bận, thử lại sau |
| 0A | Gateway Path Unavailable | Gateway không có route |
| 0B | Gateway Target Failed | Thiết bị đích không phản hồi |

Response exception: `FC | 0x80` + code, không kèm dữ liệu.

### 6.4. Unit ID và broadcast

- Serial: unit 0 → thực thi write (FC05/06/0F/10), không trả lời; không thực thi read.
- TCP: unit 0 không phải broadcast. Cấu hình:
  - `strict`: unit 0 không khớp device nào → exception/ignore.
  - `ignoreUnitId`: mọi unit ID vào device mặc định.
  - `map`: map unit ID → device.
- Unit không khớp trên serial: im lặng.

### 6.5. Counters và diagnostics

- Bus message count, bus comm error, exception error, server message, server no-response, NAK, busy, overrun.
- FC08 subfunctions chính: 00 return query data, 01 restart communications, 02 return diagnostic register, 04 force listen only, 0A clear counters, 0B–12 đọc counter, 14 clear overrun.
- FC0B trả status word + event count.
- FC11 trả server ID, run indicator, additional data (có thể là vendor/product).

---

## 7. Simulation và fault injection

### 7.1. Simulation

Mỗi `ValueDefinition` có thể gắn một behavior:

| Behavior | Tham số |
|---|---|
| Static | value |
| Increment / Decrement | step, min, max, interval |
| Random | min, max, interval, seed |
| Ramp | from, to, step, interval, loop |
| Sine | amplitude, offset, period, interval |
| Square | low, high, period |
| Toggle | interval |
| Pattern | bit pattern, interval |
| Formula | expression, dependencies, interval |

Quy tắc:

- Behavior chạy trên scheduler của Core, không trong request thread.
- Khi master ghi vào ô có behavior: áp dụng policy `hold`, `reset`, `follow`, `autoRevert`.
- Seed cố định để tái lập.
- UI hiển thị rõ ô đang được simulation hay đang bị master ghi.

### 7.2. Fault injection

Rule gồm: `deviceId`, `functionCode`, `addressRange`, `probability`, `action`, `parameters`.

| Action | Mô tả |
|---|---|
| `exception` | Trả exception code chỉ định |
| `delay` | Delay cố định/ngẫu nhiên trước response |
| `drop` | Không trả lời |
| `corruptCrc` | Làm sai CRC/LRC (serial/RTU-over-TCP) |
| `corruptPdu` | Sai byte count, cắt frame |
| `duplicate` | Gửi response hai lần |
| `disconnect` | Đóng connection sau N request |
| `silent` | Device không bao giờ trả lời |
| `listenOnly` | Nhận nhưng không trả lời |

Rule ưu tiên theo thứ tự khai báo; rule đầu tiên khớp được áp dụng (hoặc cộng dồn nếu cấu hình).

---

## 8. Giao diện người dùng

### 8.1. Bố cục

- **Menu:** File (New/Open/Save/Import/Export/Print/Exit), Connection, Setup, Display, Functions, Help.
- **Toolbar:** Start/Stop, Connection, New window, Slave definition.
- **Device tree** bên trái: danh sách device, trạng thái, unit ID.
- **MDI area:** mỗi cửa sổ là một vùng dữ liệu của một device.
- **Bottom pane:** Traffic / Log / Statistics.
- **Status bar:** transport, listen state, client count, request rate, exception rate.

### 8.2. Grid

- Cột: Address, Name, Value, Signed, Hex, Type, Access.
- Sửa trực tiếp; validate theo type; hỗ trợ copy/paste nhiều ô.
- Format theo cell; scaling; conditional color; font.
- Address base 0/1; 5/6 digit; ẩn cột tên.
- Không refresh ô đang edit.
- Pause refresh; goto address; filter.

### 8.3. Connection dialog

- Chọn transport: TCP, UDP, RTU, ASCII, RTU-over-TCP, RTU-over-UDP.
- TCP: bind address, port, max clients, ignore unit ID, keepalive.
- Serial: COM, baud, data bits, parity, stop bits, RTS, timeout.
- Nút Test/Open/Close; hiển thị lỗi rõ ràng.

### 8.4. Slave definition dialog

- Unit ID, function/area, start address, quantity, rows.
- Name, format, scaling, color, access.
- Áp dụng cho cửa sổ hiện tại hoặc tạo device mới.

---

## 9. Cấu hình và lưu trữ

### 9.1. Workspace `.dbislave`

JSON có `schemaVersion`, transport, devices, values, simulation, faults, layout. Lưu/khôi phục toàn bộ trạng thái làm việc, không chỉ dữ liệu.

### 9.2. Device profile JSON

Xem [`templates/device-profile.example.json`](templates/device-profile.example.json). Dùng cho CLI và chia sẻ cấu hình.

### 9.3. Register map CSV

Cột tối thiểu:

```csv
area,address,name,type,wordOrder,access,initial,scale,offset,unit,format,description
holdingRegisters,0,Voltage L1,float32,ABCD,readWrite,230.5,1,0,V,0.0,Line voltage
```

### 9.4. Import/export

- Import `.mbs` từ Modbus Poll: best-effort, ghi rõ giới hạn.
- Export `.mbs`: dữ liệu holding register/coil để master mở.
- CSV/JSON: đầy đủ, round-trip không mất dữ liệu.

---

## 10. CLI headless

Tên lệnh dự kiến: `dbislave`.

```text
dbislave run --config devices.json [--port 1502] [--log traffic.csv] [--duration 60]
dbislave validate --config devices.json
dbislave export-template --output profile.json
dbislave version
```

- Exit code 0 nếu chạy đúng thời lượng; khác 0 nếu config lỗi/không bind được.
- Log ra stdout và file; hỗ trợ JSON lines cho CI.
- Không cần Windows; chạy Linux x64.

---

## 11. OLE/COM Automation

- ProgID: `DBI.ModbusSlave.Application`, `DBI.ModbusSlave.Document`.
- Application: Connection, ServerPort, IPAddress, AnyAddress, IgnoreUnitID, OpenConnection, CloseConnection.
- Document: SetupCoils/DiscreteInputs/HoldingRegisters/InputRegisters, SRegisters, URegisters, Floats, Doubles, SetFormat, SetName, Rows, EnableRefresh.
- Mục tiêu: script Excel/Python điều khiển slave giống workflow quen thuộc.

---

## 12. Yêu cầu phi chức năng

| Nhóm | Yêu cầu |
|---|---|
| Hiệu năng | 100 device, 50 TCP client, 1000 request/s; latency xử lý nội bộ < 5 ms trung bình |
| Độ trễ UI | Cập nhật grid không quá 100 ms; không block khi traffic cao |
| Bộ nhớ | Traffic ring buffer giới hạn; không tăng vô hạn |
| Ổn định | 24h soak không leak, không unhandled exception |
| Chính xác | Không trả response sai cho frame lỗi; không ghi vào vùng read-only |
| Bảo mật | Không chạy elevated mặc định; TLS ở P2; log không lộ dữ liệu nhạy cảm |
| Tương thích | Windows 10/11 x64; Linux x64 cho CLI; .NET 8 |
| Đóng gói | Self-contained win-x64; CLI linux-x64; không yêu cầu cài runtime |
| Ngôn ngữ | UI tiếng Anh bắt buộc; tiếng Việt ở P2 |
| Khả năng debug | Traffic decode, log, counters, exception rõ ràng |

---

## 13. Chiến lược test và nghiệm thu

### 13.1. Test tầng

1. **Unit:** parser/encoder PDU, validate, data model, format codec.
2. **Conformance:** golden vector request → response cho từng FC và exception.
3. **Integration:** TCP/UDP/serial (com0com), nhiều client, broadcast.
4. **Interop:** DBI Modbus Poll, pymodbus, mbpoll; Modbus Poll nếu có license.
5. **Fuzz:** PDU ngẫu nhiên, frame cắt, CRC sai; không crash, không treo.
6. **Load:** 100 device, 50 client, 1000 req/s.
7. **Soak:** 24h.
8. **UI:** thao tác grid, format, scaling, workspace, chart, traffic.

### 13.2. Golden vector mẫu

| Request | Response mong đợi |
|---|---|
| `01 00 00 00 0A` (FC01, addr 0, qty 10) | `01 02 00 00` nếu tất cả coil = 0 |
| `03 00 00 00 02` | `03 04 00 0A 00 14` nếu HR[0]=10, HR[1]=20 |
| `05 00 00 FF 00` | echo `05 00 00 FF 00` |
| `03 00 00 00 7E` (qty 126) | `83 03` |
| `06 00 00 00 01` | echo `06 00 00 00 01` |
| `01 00 00 00 00` | `81 03` |

### 13.3. Điều kiện nghiệm thu

- Toàn bộ P0 done + test.
- P1 cốt lõi done + test.
- Fuzz không crash; soak 24h ổn định.
- Interop với ít nhất 2 master độc lập.
- UI không block; memory ổn định.
- Tài liệu protocol conformance khớp hành vi thực tế.

---

## 14. Roadmap

| Phase | Nội dung | Kết quả |
|---|---|---|
| 0 | Scaffold solution, docs, golden vector, move prototype | Build sạch, test khung chạy |
| 1 | TCP + RTU + ASCII, multi-device, FC01–06/0F/10, grid, workspace, traffic | MVP test được master |
| 2 | P1: format, simulation, fault injection, FC mở rộng, MDI, chart, COM, `.mbs`, CLI | Ngang tầm Modbus Slave ở tính năng chính |
| 3 | P2: scenario/assert, Docker/Linux, REST, TLS, record/replay | Khác biệt DBI, CI/enterprise |

---

## 14A. Branding, versioning, packaging và quy ước UI mới

Các mục này được bổ sung sau khi rà lại repo `dbi-modbus-poll` (bao gồm phần chưa commit):

### 14A.1. Version và branding

- `Directory.Build.props` là nguồn version duy nhất (`Version`, `Company`, `Authors`, `Copyright`, `RepositoryUrl`).
- `AppInfo` trong Core đọc Product/Version/Company từ assembly; strip hậu tố `+hash`.
- Footer status bar: `v<version> • dbivn.com`, click mở website.
- Title bar: `DBI Modbus Slave v<version>`.
- `AboutDialog`: product, version, company, runtime, OS, protocol engine, website, copyright; nút Copy info.
- `App.ico` dùng cho form, taskbar, About và installer.

### 14A.2. Dialog layout và DPI

- Helper `DialogLayout` tương đương poll: fields auto-size + scroll, buttons bottom, clamp theo working area.
- Checkbox/RadioButton `AutoSize = true`.
- Dialog nhiều field dùng `FormBorderStyle.Sizable`, không cắt control ở 1024×768 và 200% DPI.

### 14A.3. Start failure và recent profiles

- `StartAsync` trả result gồm success/error code/message/exception.
- UI hiển thị lỗi một lần qua MessageBox và giữ status Faulted; không auto-retry mặc định.
- `StateChanged` phát Starting/Running/Stopping/Stopped/Faulted; UI cập nhật qua `BeginInvoke`, guard `IsDisposed`/`IsHandleCreated`.
- Recent profiles: tối đa 10, dedupe theo stable ID/fingerprint, file hỏng bỏ qua, lưu `%LOCALAPPDATA%\DBI\Modbus Slave\recent.json`.

### 14A.4. Đóng gói

- `build/build-installer.ps1` publish self-contained `win-x64` và gọi Inno Setup 6/7.
- Output: `artifacts/publish/win-x64/app/` và `artifacts/installer/DBI-ModbusSlave-Setup-<version>.exe`.
- Hỗ trợ `-Version`, `-Configuration`, `-Runtime`, `-SkipTests`, `-SkipInstaller`.
- Repo này sở hữu installer riêng; suite installer do repo poll quản lý, chỉ consume published artifacts.
- Thiếu ISCC và không có `-SkipInstaller` → fail rõ với hướng dẫn.

> Chi tiết acceptance criteria: xem [`requirements-detailed.md`](requirements-detailed.md) mục 4.6, 5.11, 7.10, 7.11, 10 và [`AGENT-PROMPT.md`](AGENT-PROMPT.md).

---

## 15. Rủi ro và cách giảm

| Rủi ro | Ảnh hưởng | Giảm thiểu |
|---|---|---|
| Serial timing trên Windows không chính xác | Master không nhận frame | Test com0com + USB-RS485; dùng timer đủ lớn; ghi rõ giới hạn |
| Dữ liệu toàn cục gây lẫn unit ID | Sai nghiêm trọng | Data model per-device ngay từ Phase 0 |
| UI block khi traffic cao | Trải nghiệm kém | Ring buffer + coalesce + xử lý nền |
| Fault injection làm sai protocol | Master không test được | Rule engine tập trung, test từng action |
| Phụ thuộc repo poll | Khó release độc lập | Copy prototype, không reference ngược |
| Đa nền tảng Core bị kéo bởi WinForms | Không chạy CI Linux | Tách project, cấm reference Windows trong Core |
| Scope creep sang master/PLC | Trễ tiến độ | Bám non-goals, ưu tiên P0/P1 |
