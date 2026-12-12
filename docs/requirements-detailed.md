# Yêu cầu chi tiết — DBI Modbus Slave

> **Phiên bản:** 0.2 (Baseline cho Phase 0/1)
> **Ngày:** 11/12/2026
> **Trạng thái:** Yêu cầu binding để agent triển khai. Mọi thay đổi hành vi phải cập nhật tài liệu này và test tương ứng.
> **Nguồn:** [`modbus-slave-research.md`](modbus-slave-research.md), [`modbus-slave-parity-matrix.md`](modbus-slave-parity-matrix.md), [`dbi-modbus-slave-spec.md`](dbi-modbus-slave-spec.md), [`protocol-conformance.md`](protocol-conformance.md), quy ước mới từ repo `dbi-modbus-poll`.

## 0. Thứ tự ưu tiên tài liệu

Khi có xung đột, áp dụng thứ tự sau:

1. `protocol-conformance.md` — tính đúng đắn protocol.
2. `requirements-detailed.md` — hành vi sản phẩm và acceptance criteria.
3. `dbi-modbus-slave-spec.md` — kiến trúc, luồng, roadmap.
4. `modbus-slave-parity-matrix.md` — phạm vi và ưu tiên tính năng.

Nếu yêu cầu mâu thuẫn hoặc không thể implement đúng protocol, **dừng và báo lại**, không tự chọn hành vi.

---

## 1. Mục tiêu, phạm vi, non-goals

### 1.1. Mục tiêu bản 1.0

- Giả lập **tối thiểu 100 Modbus server/slave** cùng lúc, mỗi device có dữ liệu riêng.
- Hỗ trợ **TCP, UDP, RTU serial, ASCII serial, RTU-over-TCP, RTU-over-UDP**.
- Trả lời đúng các FC: 01, 02, 03, 04, 05, 06, 08, 0B, 0F, 10, 11, 16, 17, 2B/0E.
- Có UI desktop để cấu hình, sửa dữ liệu, xem traffic, mô phỏng và inject lỗi.
- Có CLI headless chạy trên Linux/Docker cho CI.
- Có version/branding/installer nhất quán với hệ sinh thái DBI.

### 1.2. Trong phạm vi

- Modbus server/slave.
- Multi-device, multi-area, multi-block.
- Simulation, fault injection, traffic, log, statistics.
- Workspace, device profile, register map CSV, import/export `.mbs`.
- WinForms, CLI, COM automation.
- Standalone installer cho Windows.

### 1.3. Ngoài phạm vi

- Master/client/poll (thuộc `dbi-modbus-poll`).
- Sniffer thụ động toàn mạng.
- PLC runtime, logic ladder, motion control.
- Fieldbus khác (Profibus, BACnet, OPC UA, EtherCAT...).
- Chứng nhận SIL/PL, bảo mật cấp nhà nước.
- Đồng bộ cloud, multi-tenant.

### 1.4. Nguyên tắc bất biến

1. **Protocol đúng trước tính năng.** Không thêm UI khi handler chưa có golden vector.
2. **Dữ liệu per-device.** Không dùng một mảng toàn cục cho mọi unit ID.
3. **Core không phụ thuộc UI.** Core phải build và test trên Linux.
4. **Không sao chép mã/asset Witte.** Chỉ đối chiếu hành vi.
5. **Không reference repo `dbi-modbus-poll`.** Chỉ copy có chọn lọc code DBI sở hữu.
6. **Không nuốt lỗi.** Mọi lỗi khởi động/kết nối/cấu hình phải hiển thị hoặc trả exit code.

---

## 2. Thuật ngữ

| Thuật ngữ | Nghĩa |
|---|---|
| Slave/Server | Bên nhận request, trả response |
| Master/Client | Bên gửi request |
| Unit ID | Địa chỉ thiết bị trên serial hoặc unit identifier trên TCP |
| Device | Một slave ảo trong app, có unit ID và 4 vùng dữ liệu |
| Area | Coils, discrete inputs, holding registers, input registers |
| Block | Một dải địa chỉ liên tục trong area |
| Value | Giá trị logic ánh xạ lên 1 hoặc nhiều register/bit |
| Workspace | File lưu toàn bộ trạng thái làm việc |
| Profile | File mô tả transport + devices + simulation + faults |
| PDU | Protocol Data Unit, phần sau unit ID |
| ADU | Application Data Unit, frame đầy đủ trên wire |
| Fault rule | Quy tắc inject lỗi theo device/FC/address |
| Behavior | Quy tắc mô phỏng giá trị |

---

## 3. Personas và user journey

### 3.1. Personas

| Persona | Mục tiêu | Điểm đau cần giải |
|---|---|---|
| Kỹ sư tích hợp | Giả lập thiết bị nhanh | Cấu hình nhiều unit ID, sửa giá trị, xem traffic |
| Lập trình viên master | Test exception/timeout/reconnect | Inject lỗi có kiểm soát, tái lập được |
| QA/CI | Chạy slave trong pipeline | Headless, config-as-code, exit code rõ |
| Nhà sản xuất thiết bị | Mô phỏng nhiều profile | Template, import/export, nhiều device |

### 3.2. User journey bắt buộc

**J1 — Quick start TCP**

1. Mở app → New Workspace.
2. Chọn TCP, port 502, Start.
3. Tạo device unit 1 với 100 holding register.
4. Master đọc 10 register từ address 0 → nhận giá trị.
5. Sửa ô HR[0] = 1234 → master đọc lại thấy 1234.
6. Lưu workspace, đóng, mở lại → cấu hình và giá trị còn nguyên.

**J2 — Test exception**

1. Tạo fault rule FC03 address 50–60 → exception 02.
2. Master đọc address 50 → nhận `83 02`.
3. Đọc address 0 → vẫn bình thường.
4. Traffic hiển thị request, response, exception và counter tăng.

**J3 — Serial RTU**

1. Chọn COM ảo, 9600 8N1, RTU, Start.
2. Master RTU đọc 5 holding register → response đúng CRC.
3. Broadcast write unit 0 → giá trị đổi, master không nhận response.
4. CRC sai → slave im lặng, counter comm error tăng.

**J4 — CI headless**

1. `dbislave validate --config devices.json` → exit 0.
2. `dbislave run --config devices.json --port 1502 --duration 30` → chạy 30 giây, log JSON lines.
3. Master trong CI đọc/ghi thành công.
4. Config sai → exit code khác 0, log lỗi rõ.

**J5 — Branding/About**

1. Mở Help → About → thấy product, version, runtime, OS, protocol engine, website.
2. Footer hiển thị `v<version> • dbivn.com`; bấm mở website.
3. Version khớp `Directory.Build.props` và tên file installer.

---

## 4. Kiến trúc và ràng buộc

### 4.1. Solution

```
DBI.ModbusSlave.sln
src/
  DBI.ModbusSlave.Core/        net8.0
  DBI.ModbusSlave.App/         net8.0-windows, WinForms
  DBI.ModbusSlave.Cli/         net8.0
  DBI.ModbusSlave.Automation/  net8.0-windows (COM, Phase 2)
  DBI.ModbusSlave.Tests/       net8.0
Directory.Build.props
build/build-installer.ps1
installer/DBI.ModbusSlave.iss
docs/
samples/
```

### 4.2. Ràng buộc project

| ID | Yêu cầu | Acceptance |
|---|---|---|
| AR-001 | Core target `net8.0`, không reference `System.Windows.Forms`, `Microsoft.Win32.*`, project Windows | `dotnet build` Core trên Linux CI thành công |
| AR-002 | App target `net8.0-windows`, reference Core | Build Windows thành công |
| AR-003 | Cli target `net8.0`, reference Core, không reference App | Build/chạy Linux thành công |
| AR-004 | Tests target `net8.0`, reference Core; UI tests có thể target windows | `dotnet test` chạy được |
| AR-005 | Không reference project/file từ repo `dbi-modbus-poll` | `rg "dbi-modbus-poll"` không có trong code/build |
| AR-006 | Dependency ngoài BCL phải được justify trong PR/commit | Không thêm package nặng vô ích |
| AR-007 | Bật nullable, implicit usings; Core/Tests coi warning là error | Build sạch |
| AR-008 | `Directory.Build.props` là nguồn version duy nhất | Không hardcode version trong csproj/UI/installer |

### 4.3. Layer

| Layer | Trách nhiệm | Không được |
|---|---|---|
| Transport | TCP/UDP/serial, framing, connection lifecycle | Biết về UI, workspace |
| Protocol | Parse/validate PDU, dispatch FC, exception, counters | Gọi trực tiếp UI |
| Data | Device, area, block, value, snapshot, transaction | Chứa logic TCP/serial |
| Simulation | Behavior scheduler, write policy | Chạy trong request thread |
| FaultInjection | Rule matching, action | Làm thay đổi dữ liệu ngoài ý muốn |
| Observability | Traffic record, stats, log | Giữ bộ nhớ vô hạn |
| Configuration | Workspace/profile/CSV, validate | Phụ thuộc UI |
| Hosts | WinForms, CLI, COM | Chứa protocol logic |

### 4.4. Threading

| ID | Yêu cầu |
|---|---|
| AR-010 | Mỗi TCP connection có read loop riêng; ghi response tuần tự trên connection đó |
| AR-011 | Serial có một reader loop duy nhất; không đọc song song cùng port |
| AR-012 | Không `await` trong lock; lock chỉ bảo vệ thao tác dữ liệu ngắn |
| AR-013 | Simulation/fault delay không chạy trong accept loop hoặc UI thread |
| AR-014 | UI marshal bằng `BeginInvoke`; guard `IsDisposed`/`IsHandleCreated` |
| AR-015 | Không để exception .NET thoát ra transport loop; log + đóng connection/device theo policy |
| AR-016 | Response phải đúng thứ tự request trên từng TCP connection |

### 4.5. Error model

| ID | Yêu cầu |
|---|---|
| AR-020 | API public trả result/exception có mã lỗi rõ, không trả null mơ hồ |
| AR-021 | Lỗi khởi động server phải trả `StartResult` gồm success, error code, message, exception |
| AR-022 | UI hiển thị lỗi một lần, không spam MessageBox; status bar giữ trạng thái lỗi |
| AR-023 | CLI map lỗi cấu hình/bind sang exit code khác 0 |
| AR-024 | Log không chứa secret/token; không log toàn bộ file config nếu có dữ liệu nhạy cảm |

### 4.6. Quy ước mới từ repo poll (bắt buộc áp dụng)

Các mục này được bổ sung sau khi kiểm tra lại `dbi-modbus-poll`:

| ID | Yêu cầu | Acceptance |
|---|---|---|
| AR-030 | `Directory.Build.props` chứa `Version`, `Company`, `Authors`, `Copyright`, `RepositoryUrl` | Tất cả project dùng chung; đổi version một chỗ |
| AR-031 | `AppInfo` trong Core đọc Product/Version/Company từ assembly | Footer/About/installer cùng version |
| AR-032 | Footer status bar hiển thị `v<version> • dbivn.com`, click mở website | Không hardcode text |
| AR-033 | `AboutDialog` hiển thị product, version, company, runtime, OS, protocol engine, website, copyright; có nút Copy info | Mở từ Help → About |
| AR-034 | App có `App.ico` và dùng làm icon form/dialog/installer | Icon hiển thị trong taskbar/About/installer |
| AR-035 | Dialog dùng layout auto-size + scroll, checkbox `AutoSize = true`, dialog `Sizable` khi có nhiều field | Không cắt control ở 1024×768 và 200% DPI |
| AR-036 | Lỗi khởi động/kết nối ban đầu phải được surface, có auto-retry option | Không im lặng thất bại |
| AR-037 | Recent profiles dedupe theo stable ID, tối đa 10, file lỗi không làm crash | Mở lại app thấy danh sách đúng |
| AR-038 | Trạng thái transport phát event; UI cập nhật an toàn cross-thread | Không exception khi đóng app |
| AR-039 | Có test cho lỗi khởi động và recent profile | Test pass trong CI |

---

## 5. Functional requirements

### 5.1. Transport

| ID | Yêu cầu | Acceptance |
|---|---|---|
| FR-TR-001 | Start/Stop TCP server | Start bind đúng address/port; Stop đóng listener và client; start lại được |
| FR-TR-002 | Port 0 → ephemeral | UI hiển thị port thực sau khi start |
| FR-TR-003 | Bind address cấu hình | `0.0.0.0`, `127.0.0.1`, IPv6 `::`; lỗi bind trả message rõ |
| FR-TR-004 | MBAP validation | Protocol ID = 0; length 2–254; transaction ID echo; sai → discard/close theo policy |
| FR-TR-005 | Nhiều client | Tối thiểu 32 client; mỗi client độc lập; client chậm không block client khác |
| FR-TR-006 | Pipelining | Nhiều request liên tiếp trên một connection; response đúng thứ tự |
| FR-TR-007 | Partial read | Reassemble đủ header + body; không giả định một lần read |
| FR-TR-008 | Max PDU | PDU ≤ 253 byte; frame vượt → discard/close |
| FR-TR-009 | Idle timeout/keepalive | Cấu hình được; đóng connection treo |
| FR-TR-010 | TCP disconnect | Client ngắt đột ngột không làm crash; log + giảm client count |
| FR-TR-011 | UDP server | Nhận/gửi MBAP trên UDP; trả đúng endpoint |
| FR-TR-012 | RTU-over-TCP | RTU ADU trong TCP; CRC validate |
| FR-TR-013 | RTU-over-UDP | RTU ADU trong UDP; CRC validate |
| FR-TR-014 | Serial RTU | COM, baud, data bits, parity, stop bits; frame unit+PDU+CRC |
| FR-TR-015 | Serial ASCII | `:` + hex + LRC + CRLF; timeout ký tự |
| FR-TR-016 | RTS/echo | RTS toggle, RTS pre/post, remove echo; test với USB-RS485 |
| FR-TR-017 | Frame gap | RTU t3.5/t1.5 đúng; baud > 19200 dùng mốc cố định |
| FR-TR-018 | Unit filter serial | Unit không khớp im lặng; broadcast 0 xử lý theo 5.4 |
| FR-TR-019 | Start failure | Port bận/COM mở lỗi → `StartResult` fail, UI MessageBox + status Faulted, không crash/không retry mặc định |
| FR-TR-020 | State event | `StateChanged` phát Starting/Running/Stopping/Stopped/Faulted; UI cập nhật an toàn |
| FR-TR-021 | Max clients | Vượt giới hạn → từ chối connection mới, counter tăng, không crash |
| FR-TR-022 | Listener recovery | Listener loop không chết vì một exception; log và tiếp tục hoặc Faulted theo policy |

### 5.2. Device và dữ liệu

| ID | Yêu cầu | Acceptance |
|---|---|---|
| FR-DEV-001 | Tạo/sửa/xóa/duplicate device | Unit ID 1–247 mặc định, cho phép 0–255 nếu bật; validate trùng |
| FR-DEV-002 | Tối thiểu 100 device | Tạo 100 device, mỗi device dữ liệu riêng, không lẫn |
| FR-DEV-003 | 4 area/device | Coils, discrete, holding, input; bật/tắt từng area |
| FR-DEV-004 | Block cấu hình | Start, length, initial, access; length > 0; start+length ≤ 65536 |
| FR-DEV-005 | Nhiều block/area | Cho phép block rời; validate không overlap; gap trả exception 02 |
| FR-DEV-006 | Access | readWrite/readOnly/writeOnly; master ghi readOnly → exception 02 (mặc định) |
| FR-DEV-007 | Unit policy | `strict` (mặc định), `ignoreUnitId`, `map`; cấu hình trong connection profile |
| FR-DEV-008 | Broadcast serial | Unit 0: FC05/06/0F/10 thực thi, không response; FC đọc bỏ qua |
| FR-DEV-009 | TCP unit 0 | Không coi là broadcast; strict → ignore, có option exception 0x0B |
| FR-DEV-010 | Address check | Dùng int để tránh overflow; ngoài block → 02; quantity sai → 03 |
| FR-DEV-011 | Snapshot | Đọc nhiều register lấy snapshot nhất quán |
| FR-DEV-012 | Write transaction | Ghi nhiều register/coil atomic; lỗi validate trước khi ghi |
| FR-DEV-013 | Fill pattern | Hỗ trợ 0x0000, 0xFFFF, pattern; khởi tạo đúng |
| FR-DEV-014 | Value definition | type, wordOrder, scale, offset, unit, format; validate overlap |
| FR-DEV-015 | UI edit | Sửa mọi area kể cả input/discrete; áp dụng ngay |

### 5.3. Protocol

| ID | Yêu cầu | Acceptance |
|---|---|---|
| FR-PDU-001 | FC01 Read Coils | Qty 1–2000; byte count đúng; bit LSB-first; golden vector |
| FR-PDU-002 | FC02 Read Discrete Inputs | Qty 1–2000; golden vector |
| FR-PDU-003 | FC03 Read Holding Registers | Qty 1–125; big-endian; golden vector |
| FR-PDU-004 | FC04 Read Input Registers | Qty 1–125; golden vector |
| FR-PDU-005 | FC05 Write Single Coil | Chỉ 0x0000/0xFF00; echo; golden vector |
| FR-PDU-006 | FC06 Write Single Register | Echo; golden vector |
| FR-PDU-007 | FC0F Write Multiple Coils | Qty 1–1968; byte count khớp; response addr+qty |
| FR-PDU-008 | FC10 Write Multiple Registers | Qty 1–123; byte count = qty×2; response addr+qty |
| FR-PDU-009 | FC08 Diagnostics | Sub 00,01,02,03,04,0A–12,14; counter đúng |
| FR-PDU-010 | FC0B Comm Event Counter | Status + event count |
| FR-PDU-011 | FC11 Report Server ID | Server ID, run indicator, additional data |
| FR-PDU-012 | FC16 Mask Write | Công thức đúng; echo; validate address |
| FR-PDU-013 | FC17 Read/Write Multiple | Read 1–125, write 1–121; write trước, đọc sau; atomic |
| FR-PDU-014 | FC2B/0E Device ID | Code 01/02/03/04; conformity; more follows; next object; object 00–06 |
| FR-PDU-015 | Exception 01 | FC không hỗ trợ |
| FR-PDU-016 | Exception 02 | Địa chỉ ngoài vùng/không tồn tại |
| FR-PDU-017 | Exception 03 | Quantity/byte count/value sai |
| FR-PDU-018 | Exception 04 | Lỗi nội bộ; không lộ stack trace ra wire |
| FR-PDU-019 | Exception 05/06/0A/0B | Hỗ trợ theo policy/fault rule |
| FR-PDU-020 | Malformed PDU | PDU rỗng/quá ngắn → exception phù hợp; không crash |
| FR-PDU-021 | Bad CRC/LRC | Im lặng, không response, counter comm error tăng |
| FR-PDU-022 | Truncated/extra bytes | Bỏ frame hoặc exception theo policy; test cả hai |
| FR-PDU-023 | Counters | Bus message, comm error, exception, server message, no-response, NAK, busy, overrun |
| FR-PDU-024 | Transaction order | TCP response đúng thứ tự |
| FR-PDU-025 | No response cases | Unit mismatch serial, broadcast read, drop rule, listen-only |
| FR-PDU-026 | PDU max | Không encode response vượt 253 byte; quantity đã giới hạn |

### 5.4. Simulation

| ID | Yêu cầu | Acceptance |
|---|---|---|
| FR-SIM-001 | Static value | Sửa tay, master đọc thấy ngay |
| FR-SIM-002 | Increment/decrement | Step, min, max, interval; wrap/clamp theo cấu hình |
| FR-SIM-003 | Random | Min/max, interval, seed; tái lập với seed |
| FR-SIM-004 | Ramp | From/to/step/interval/loop |
| FR-SIM-005 | Sine/square | Amplitude/offset/period/interval |
| FR-SIM-006 | Toggle/pattern | Coil toggle, bit pattern |
| FR-SIM-007 | Per-value behavior | Bật/tắt, interval riêng, hiển thị trạng thái |
| FR-SIM-008 | Write policy | Hold/reset/follow/autoRevert sau N ms |
| FR-SIM-009 | Scheduler | Không drift quá 10%; không chạy khi server stopped nếu policy tắt |
| FR-SIM-010 | Formula (P2) | Expression an toàn, dependency, không loop vô hạn |
| FR-SIM-011 | Seed/repro | Cùng seed + cùng timeline → cùng kết quả |
| FR-SIM-012 | UI indicator | Ô đang simulation có màu/icon; không lẫn với giá trị master ghi |

### 5.5. Fault injection

| ID | Yêu cầu | Acceptance |
|---|---|---|
| FR-FLT-001 | Forced exception | Theo device/FC/address range; mã 01–0B; probability |
| FR-FLT-002 | Delay | Fixed hoặc random range; áp dụng trước response |
| FR-FLT-003 | Drop | Không response; counter no-response tăng |
| FR-FLT-004 | Corrupt CRC/LRC | Serial/RTU-over-TCP; master thấy frame lỗi |
| FR-FLT-005 | Corrupt PDU | Sai byte count/cắt frame; không crash server |
| FR-FLT-006 | Duplicate response | Gửi 2 lần; test master xử lý |
| FR-FLT-007 | Disconnect after N | Đóng connection sau N request; client reconnect được |
| FR-FLT-008 | Silent device | Device không bao giờ trả lời |
| FR-FLT-009 | Listen only | FC08 sub 04; nhận, không response |
| FR-FLT-010 | Rule matching | Thứ tự khai báo; first-match; probability 0–1; test boundary 0/1 |
| FR-FLT-011 | Rule validation | Address range, FC, device, action hợp lệ; lỗi config rõ |
| FR-FLT-012 | Observability | Traffic/counter phản ánh đúng action |
| FR-FLT-013 | No data corruption | Delay/drop/exception không làm thay đổi dữ liệu ngoài ý muốn |
| FR-FLT-014 | Concurrency | Nhiều client cùng bị rule; không race |
| FR-FLT-015 | Fuzz mode (P2) | Mutation có seed; không crash |

### 5.6. Observability

| ID | Yêu cầu | Acceptance |
|---|---|---|
| FR-OBS-001 | Traffic record | Timestamp, direction, endpoint, unit, FC, address, qty, hex, decode, latency, result |
| FR-OBS-002 | Ring buffer | Mặc định 10.000 record; cấu hình được; không tăng vô hạn |
| FR-OBS-003 | Traffic UI | Bảng, filter, pause, clear, copy, save |
| FR-OBS-004 | Log file | Text/CSV; timestamp; rotate 10 MB × 5; UTF-8 |
| FR-OBS-005 | Statistics | Request/response/exception/drop/latency theo device/FC |
| FR-OBS-006 | Counters | Hiển thị và reset được |
| FR-OBS-007 | Decode | Exception, validate error, raw PDU |
| FR-OBS-008 | No UI freeze | Traffic cao không block UI; coalesce refresh |
| FR-OBS-009 | Sensitive data | Không log secret; cho phép tắt payload log |
| FR-OBS-010 | Export | CSV/JSON lines cho CI |

### 5.7. UI

| ID | Yêu cầu | Acceptance |
|---|---|---|
| FR-UI-001 | Main window | Menu, toolbar, device tree, MDI area, bottom pane, status bar |
| FR-UI-002 | Menu tree | File/Edit/Connection/Setup/Display/Functions/Window/Help đầy đủ |
| FR-UI-003 | Shortcuts | F3 Connection, F8 Definition, F5 Start/Stop, Ctrl+N/S/O, F1 Help |
| FR-UI-004 | Device tree | Thêm/sửa/xóa/duplicate/enable; hiển thị unit ID, trạng thái |
| FR-UI-005 | MDI window | Mỗi device/area một cửa sổ; cascade/tile/close all |
| FR-UI-006 | Grid | Address, name, value, signed, hex, type, access; sửa trực tiếp |
| FR-UI-007 | Grid validation | Nhập sai type → không commit, hiển thị lỗi |
| FR-UI-008 | Grid editing | Không refresh ô đang edit; giữ caret/scroll |
| FR-UI-009 | Copy/paste | Nhiều ô, từ Excel, giữ format |
| FR-UI-010 | Format | 28 format; per-cell; word order |
| FR-UI-011 | Scaling | (X1,Y1)-(X2,Y2), precision; chỉ 16/32-bit int |
| FR-UI-012 | Conditional color | 2 rule + default; 7 toán tử |
| FR-UI-013 | Font/address base | Font, base 0/1, 5/6 digit, ẩn tên |
| FR-UI-014 | Pause refresh | Dừng cập nhật grid, vẫn chạy server |
| FR-UI-015 | Goto/filter | Nhảy địa chỉ, lọc theo tên/giá trị |
| FR-UI-016 | Connection dialog | Đủ field, default, validate, Test/Start/Cancel |
| FR-UI-017 | Slave definition dialog | Device/area/start/length/rows/access/fill |
| FR-UI-018 | Simulation dialog | Behavior, params, interval, seed, write policy |
| FR-UI-019 | Fault dialog | Device, FC, range, probability, action, params |
| FR-UI-020 | Traffic window | Bảng, filter, pause, copy, save |
| FR-UI-021 | Statistics window | Bảng theo device/FC, reset |
| FR-UI-022 | Chart (P1) | 12 series, trục trái/phải, zoom/pan, export CSV |
| FR-UI-023 | Print (P1) | Print/print preview grid |
| FR-UI-024 | Status bar | Transport, state, clients, request rate, exception rate, version |
| FR-UI-025 | Error dialogs | Message rõ, không stack trace; log chi tiết |
| FR-UI-026 | Start failure | MessageBox một lần + status Faulted; không auto retry mặc định |
| FR-UI-027 | Recent profiles | Menu Recent, max 10, dedupe, xóa được |
| FR-UI-028 | About | Product/version/company/runtime/OS/engine/website/copyright; Copy info |
| FR-UI-029 | Footer | `v<version> • dbivn.com`, click mở website |
| FR-UI-030 | Dialog layout | Auto-size, scroll, buttons bottom, không cắt control |
| FR-UI-031 | DPI | 100%/150%/200%; không overlap |
| FR-UI-032 | Window state | Lưu/khôi phục vị trí, kích thước, layout |
| FR-UI-033 | Keyboard-only | Tab order, Enter/Esc, access keys |
| FR-UI-034 | Context menu | Grid: copy/paste/format/scaling/color/simulation |
| FR-UI-035 | Unsaved changes | Prompt khi đóng/mở workspace mới |
| FR-UI-036 | Crash safety | Autosave/recovery; không mất cấu hình |
| FR-UI-037 | Multi-language | Tiếng Anh bắt buộc; tiếng Việt P2 |
| FR-UI-038 | Help | F1 context help; link docs |
| FR-UI-039 | Icon | App icon trên form/taskbar/About/installer |
| FR-UI-040 | Theme | Theo system; không hardcode màu chữ nền |

### 5.8. Configuration và persistence

| ID | Yêu cầu | Acceptance |
|---|---|---|
| FR-CFG-001 | Workspace `.dbislave` | Lưu transport, devices, values, simulation, faults, layout |
| FR-CFG-002 | Atomic save | Ghi temp + replace; không hỏng file khi crash |
| FR-CFG-003 | Backup/recovery | Giữ bản backup gần nhất; phát hiện file hỏng |
| FR-CFG-004 | Profile JSON | Schema version, validate, lỗi có JSON path |
| FR-CFG-005 | Register map CSV | UTF-8, header, invariant culture, bool 0/1 |
| FR-CFG-006 | Import CSV | Validate từng dòng, báo line number |
| FR-CFG-007 | Export CSV | Round-trip không mất dữ liệu |
| FR-CFG-008 | Import `.mbs` | Best-effort, báo phần không hỗ trợ |
| FR-CFG-009 | Export `.mbs` | Holding/coil hợp lệ |
| FR-CFG-010 | Recent files | Max 10, dedupe, file lỗi bỏ qua |
| FR-CFG-011 | Unknown fields | Bỏ qua + warning, không crash |
| FR-CFG-012 | Schema evolution | `schemaVersion`; migrate hoặc từ chối rõ |
| FR-CFG-013 | File paths | `%LOCALAPPDATA%\DBI\Modbus Slave\` cho config/log/recent |
| FR-CFG-014 | Portable mode | Cho phép đặt config cạnh exe nếu có `portable.flag` |
| FR-CFG-015 | Validation CLI | `validate` trả lỗi cấu trúc và giá trị |

### 5.9. CLI

| ID | Yêu cầu | Acceptance |
|---|---|---|
| FR-CLI-001 | `run` | Chạy server headless; `--config`, `--port`, `--log`, `--duration` |
| FR-CLI-002 | `validate` | Exit 0 nếu hợp lệ; khác 0 nếu lỗi; in lỗi rõ |
| FR-CLI-003 | `export-template` | Sinh profile mẫu |
| FR-CLI-004 | Exit codes | 0 OK, 2 config, 3 bind, 4 runtime, 130 Ctrl+C |
| FR-CLI-005 | Signals | Ctrl+C dừng sạch, đóng listener/port |
| FR-CLI-006 | Logging | stdout + file; `--json` cho JSON lines |
| FR-CLI-007 | No UI dependency | Chạy Linux x64 |
| FR-CLI-008 | Override | CLI override port/address nhưng không sửa file |
| FR-CLI-009 | Dry run | `--dry-run` validate + in cấu hình, không bind |
| FR-CLI-010 | Version | `--version` khớp `Directory.Build.props` |

### 5.10. Automation (P1)

| ID | Yêu cầu | Acceptance |
|---|---|---|
| FR-COM-001 | ProgID Application/Document | Tạo được từ PowerShell/Python |
| FR-COM-002 | Connection properties | Transport, port, serial settings |
| FR-COM-003 | Open/Close | Trả mã lỗi rõ |
| FR-COM-004 | Setup areas | SetupCoils/Discrete/Holding/Input |
| FR-COM-005 | Data properties | SRegisters/URegisters/Floats/Doubles/Coils |
| FR-COM-006 | Format/name/rows | SetFormat/SetName/Rows |
| FR-COM-007 | Threading | STA/MTA an toàn; không treo UI |
| FR-COM-008 | Registration | Script đăng ký COM; gỡ được |

### 5.11. Branding, versioning, packaging

| ID | Yêu cầu | Acceptance |
|---|---|---|
| FR-BRAND-001 | `Directory.Build.props` `<Version>0.1.0</Version>`, Company `Data Bridge Industrial (DBI)`, Authors `DBI`, Copyright, RepositoryUrl `https://dbivn.com/` | Build lấy đúng metadata |
| FR-BRAND-002 | App csproj có `<Product>DBI Modbus Slave</Product>`, `<Description>...` | `AppInfo.ProductName` đúng |
| FR-BRAND-003 | `AppInfo` đọc assembly, strip `+hash`, fallback assembly version | Version hiển thị đúng |
| FR-BRAND-004 | Footer status bar + link website | Click mở `https://dbivn.com/` |
| FR-BRAND-005 | About dialog đầy đủ + Copy info | Mở từ Help |
| FR-BRAND-006 | `App.ico` dùng cho form/dialog/installer | Icon đúng |
| FR-BRAND-007 | Version hiển thị trong title bar | `DBI Modbus Slave vX.Y.Z` |
| FR-PKG-001 | `build/build-installer.ps1` publish self-contained win-x64 | Tạo output |
| FR-PKG-002 | Inno Setup `installer/DBI.ModbusSlave.iss` | Tạo `DBI-ModbusSlave-Setup-<version>.exe` |
| FR-PKG-003 | Script hỗ trợ `-Version`, `-Configuration`, `-Runtime`, `-SkipTests`, `-SkipInstaller` | Chạy đúng |
| FR-PKG-004 | Artifacts vào `artifacts/publish/win-x64` và `artifacts/installer` | Không commit artifacts |
| FR-PKG-005 | Installer tạo shortcut Start Menu/Desktop, App Paths, uninstall | Cài/gỡ sạch |
| FR-PKG-006 | Standalone installer cho slave; suite installer do repo poll quản lý | Không nhúng source poll |
| FR-PKG-007 | CLI publish riêng `linux-x64` (Phase 2) | Chạy trong Docker |
| FR-PKG-008 | Build script fail rõ nếu thiếu ISCC và không có `-SkipInstaller` | Message hướng dẫn |

---

## 6. Data contracts

### 6.1. Device profile JSON

Top-level:

| Field | Kiểu | Bắt buộc | Mặc định | Ghi chú |
|---|---|---|---|---|
| `schemaVersion` | int | Có | 1 | Chỉ hỗ trợ 1 ở bản 1.0 |
| `name` | string | Có | — | 1–100 ký tự |
| `description` | string | Không | "" | ≤ 500 ký tự |
| `transport` | object | Có | — | Xem 6.1.1 |
| `devices` | array | Có | — | 1–100 phần tử |

Transport:

| Field | Kiểu | Bắt buộc | Mặc định |
|---|---|---|---|
| `type` | enum | Có | `tcp` |
| `bindAddress` | string | TCP/UDP | `0.0.0.0` |
| `port` | int | TCP/UDP | 502 |
| `maxClients` | int | Không | 32 |
| `unitIdPolicy` | enum | Không | `strict` |
| `keepAlive` | bool | Không | true |
| `idleTimeoutMs` | int | Không | 0 (tắt) |
| `serialPort` | string | Serial | `COM1` |
| `baudRate` | int | Serial | 9600 |
| `dataBits` | int | Serial | 8 |
| `parity` | enum | Serial | `none` |
| `stopBits` | int | Serial | 1 |
| `rtsToggle` | bool | Serial | false |
| `rtsPreMs` | int | Serial | 0 |
| `rtsPostMs` | int | Serial | 0 |
| `removeEcho` | bool | Serial | false |
| `asciiCharTimeoutMs` | int | ASCII | 1000 |

Device:

| Field | Kiểu | Bắt buộc | Mặc định |
|---|---|---|---|
| `unitId` | int | Có | 1 |
| `name` | string | Có | — |
| `enabled` | bool | Không | true |
| `description` | string | Không | "" |
| `areas` | object | Có | — |
| `values` | array | Không | [] |
| `simulation` | array | Không | [] |
| `faults` | array | Không | [] |

Area block:

| Field | Kiểu | Bắt buộc | Mặc định |
|---|---|---|---|
| `start` | int | Có | 0 |
| `length` | int | Có | 1 |
| `initial` | number/bool | Không | 0/false |
| `access` | enum | Không | `readWrite`/`readOnly` theo area |
| `fillPattern` | string | Không | null |

Value:

| Field | Kiểu | Bắt buộc | Mặc định |
|---|---|---|---|
| `area` | enum | Có | — |
| `address` | int | Có | — |
| `name` | string | Có | — |
| `type` | enum | Có | `uint16` |
| `wordOrder` | enum | Không | `ABCD` |
| `access` | enum | Không | theo area |
| `initial` | number/bool | Không | 0 |
| `scale` | double | Không | 1.0 |
| `offset` | double | Không | 0.0 |
| `unit` | string | Không | "" |
| `format` | string | Không | "" |
| `description` | string | Không | "" |

Validation:

- `start >= 0`, `length >= 1`, `start + length <= 65536`.
- Không overlap block trong cùng area/device.
- `unitId` duy nhất trong workspace; 0–255, cảnh báo nếu > 247.
- Value không overlap register với value khác (trừ khi cùng address và cùng type? Cấm overlap để tránh ambiguity).
- `scale != 0`.
- `probability` 0.0–1.0.
- `intervalMs >= 50`.
- `wordOrder` hợp lệ với type.

### 6.2. Workspace `.dbislave`

Ngoài profile:

| Field | Ghi chú |
|---|---|
| `window` | vị trí/kích thước/state |
| `mdiLayout` | danh sách cửa sổ, vị trí |
| `activeDeviceId` | device đang chọn |
| `display` | format mặc định, font, address base, màu |
| `traffic` | filter, cột, vị trí |
| `statistics` | lựa chọn |
| `recentFiles` | đường dẫn gần đây |

Yêu cầu:

- Lưu atomically.
- Không lưu dữ liệu transient (traffic ring) trừ khi người dùng chọn.
- File hỏng → thử backup, nếu không được báo lỗi và mở workspace trống.

### 6.3. Register map CSV

Header bắt buộc:

```csv
area,address,name,type,wordOrder,access,initial,scale,offset,unit,format,description
```

- UTF-8, dấu phẩy, quote theo RFC 4180.
- `area`: `coils|discreteInputs|holdingRegisters|inputRegisters`.
- `type`: `int16|uint16|int32|uint32|int64|uint64|float32|float64|bool`.
- `initial` bool dùng `0|1`.
- Số dùng invariant culture (`1234.5`, không `1.234,5`).
- Dòng lỗi → báo số dòng + cột.

### 6.4. File paths

| Loại | Đường dẫn |
|---|---|
| Config | `%LOCALAPPDATA%\DBI\Modbus Slave\` |
| Recent | `%LOCALAPPDATA%\DBI\Modbus Slave\recent.json` |
| Logs | `%LOCALAPPDATA%\DBI\Modbus Slave\logs\` |
| Workspace mặc định | `%USERPROFILE%\Documents\DBI Modbus Slave\` |
| Portable | cạnh exe nếu có `portable.flag` |

---

## 7. UI specification

### 7.1. Main window

```
┌ MenuStrip ───────────────────────────────────────────────┐
├ ToolStrip: Start | Stop | Connection | New | Definition ┤
├──────────────┬───────────────────────────────────────────┤
│ Device tree  │ MDI area (các cửa sổ dữ liệu)             │
│              │                                           │
├──────────────┴───────────────────────────────────────────┤
│ Bottom tabs: Traffic | Statistics | Log                  │
├ StatusStrip: state | clients | rate | exceptions | vX.Y.Z • dbivn.com ┤
└──────────────────────────────────────────────────────────┘
```

- Kích thước tối thiểu 1024×700; mặc định 1280×800.
- Device tree rộng 240–320 px, resizable.
- Bottom pane cao 180–260 px, resizable/collapsible.
- MDI window mặc định 800×500.

### 7.2. Menu tree và shortcut

| Menu | Item | Shortcut |
|---|---|---|
| File | New Window | Ctrl+N |
| | New Workspace | Ctrl+Shift+N |
| | Open Workspace | Ctrl+O |
| | Save Workspace | Ctrl+S |
| | Save As | Ctrl+Shift+S |
| | Import CSV/JSON/.mbs | — |
| | Export CSV/JSON/.mbs | — |
| | Print / Print Preview | Ctrl+P |
| | Recent | — |
| | Exit | Alt+F4 |
| Edit | Copy / Paste / Select All | Ctrl+C/V/A |
| Connection | Start / Stop | F5 |
| | Connection Settings | F3 |
| Setup | Device Manager | — |
| | Slave Definition | F8 |
| | Simulation | — |
| | Fault Rules | — |
| Display | Format submenu | — |
| | Scaling / Colors / Font | — |
| | Address Base / 5-6 digit / Hide Names | — |
| | Pause Refresh | — |
| | Traffic / Statistics / Chart | — |
| Functions | Clear Counters | — |
| | Listen Only | — |
| Window | Cascade / Tile / Close All | — |
| Help | Help | F1 |
| | DBI Website | — |
| | About DBI Modbus Slave | — |

### 7.3. Connection dialog

| Field | Control | Default | Validate |
|---|---|---|---|
| Name | TextBox | "Connection 1" | 1–100 ký tự |
| Transport | ComboBox | TCP | Tất cả enum |
| Bind address | TextBox | 0.0.0.0 | IP hợp lệ |
| Port | NumericUpDown | 502 | 1–65535, cho 0 |
| Max clients | NumericUpDown | 32 | 1–256 |
| Unit policy | ComboBox | strict | strict/ignore/map |
| Keepalive | CheckBox | true | — |
| Idle timeout | NumericUpDown | 0 | 0–86400000 |
| COM port | ComboBox + Refresh | COM1 | Tồn tại |
| Baud | ComboBox | 9600 | 300–921600 |
| Data bits | ComboBox | 8 | 7/8 |
| Parity | ComboBox | None | None/Odd/Even |
| Stop bits | ComboBox | 1 | 1/2 |
| RTS toggle | CheckBox | false | — |
| RTS pre/post | NumericUpDown | 0 | 0–1000 |
| Remove echo | CheckBox | false | — |
| ASCII timeout | NumericUpDown | 1000 | 100–10000 |

Behavior:

- Chọn transport → bật/tắt group tương ứng.
- Test: thử bind/open rồi đóng ngay, không đổi trạng thái server.
- Start: validate, gọi `StartAsync`; fail → MessageBox + status Faulted.
- Dialog sizable, auto-size, scroll khi cần.

### 7.4. Device Manager

- Bảng: Enabled, Unit ID, Name, Areas, Values, Status.
- Add/Edit/Duplicate/Delete.
- Delete confirm nếu device đang có dữ liệu.
- Không cho trùng unit ID.
- Edit mở dialog với 4 tab area.

### 7.5. Slave Definition dialog

- Device (combo hoặc tạo mới), Unit ID, Name.
- Area (4 tab).
- Start address, quantity, rows, access, initial/fill.
- Danh sách block hiện có; add/remove.
- Validate inline; không đóng nếu lỗi.

### 7.6. Grid

- Cột: Address, Name, Value, Signed, Hex, Type, Access.
- Address hiển thị base 0 hoặc 1 theo setting; có hậu tố area.
- Value edit theo type; Enter commit, Esc cancel.
- Ô read-only từ master vẫn sửa được trong UI.
- Simulation indicator: icon/chữ `SIM`; fault indicator: `F`.
- Multi-select copy/paste TSV.
- Conditional color ưu tiên rule 1 > rule 2 > default.
- Không refresh ô đang edit; giữ scroll.
- Filter theo text; goto address.

### 7.7. Traffic window

| Cột | Nội dung |
|---|---|
| Time | `HH:mm:ss.fff` |
| Dir | Tx/Rx |
| Endpoint | IP:port hoặc COM |
| Unit | Unit ID |
| FC | `0x03` + tên |
| Address | start address |
| Qty | quantity |
| Latency | ms |
| Result | OK/Exception/Drop/Corrupt |
| Hex | raw frame |
| Decode | mô tả |

- Filter: device, FC, direction, result, text.
- Pause/Clear/Copy/Save CSV.
- Ring buffer; tự cuộn nếu đang ở cuối.
- Không làm chậm server khi bật.

### 7.8. Statistics window

- Theo device và FC: requests, responses, exceptions, drops, avg/min/max latency.
- Reset counters.
- Export CSV.

### 7.9. About dialog

- Header: icon, product name, subtitle "Modbus slave/server simulator".
- Body: version, company, runtime, OS, protocol engine, website, copyright.
- Buttons: OK, DBI Website, Copy info.
- Version lấy từ `AppInfo`, không hardcode.

### 7.10. Dialog layout convention

- Dùng `DialogLayout` tương đương poll:
  - Fields `Dock = Top`, `AutoSize = true`, `AutoSizeMode = GrowAndShrink`.
  - Viewport `AutoScroll = true`.
  - Buttons `Dock = Bottom`, padding chuẩn.
  - Load: tính preferred width/height, clamp theo working area.
- Checkbox/RadioButton `AutoSize = true`.
- Dialog nhiều field: `FormBorderStyle.Sizable`, `MaximizeBox = false`, `MinimizeBox = false`.
- Không cắt control ở 1024×768, 150%, 200% DPI.

### 7.11. Recent profiles

- Lưu tối đa 10.
- Dedupe theo `ProfileId` (GUID) hoặc fingerprint transport+endpoint nếu thiếu ID.
- Mới nhất lên đầu.
- Menu File → Recent; click mở connection dialog với profile đã điền.
- Xóa một mục / Clear recent.
- File hỏng → bỏ qua, không crash.

### 7.12. Error messages (mẫu)

| Tình huống | Message | Hành vi |
|---|---|---|
| Port bận | `Cannot start server: port 502 is already in use.` | Status Faulted, không retry |
| Bind address sai | `Cannot bind to 10.0.0.999: The requested address is not valid.` | Status Faulted |
| COM không mở được | `Cannot open COM3: Access denied.` | Status Faulted |
| Config sai | `Invalid configuration at devices[0].areas.holdingRegisters.blocks[0]: length must be >= 1.` | Không start |
| CSV lỗi | `Line 12, column address: 'abc' is not a valid integer.` | Không import dòng lỗi |
| Workspace hỏng | `Workspace is corrupted. A backup was restored / A new workspace was opened.` | Mở tiếp |
| Client ngắt | Không MessageBox; log | Tiếp tục |
| CRC sai | Không MessageBox; counter | Tiếp tục |

---

## 8. Non-functional requirements

| ID | Nhóm | Yêu cầu | Đo lường |
|---|---|---|---|
| NFR-001 | Hiệu năng | 100 device, 50 client, 1000 req/s | p95 latency nội bộ < 10 ms; CPU hợp lý |
| NFR-002 | UI | Không freeze khi traffic cao | Thao tác UI phản hồi < 100 ms |
| NFR-003 | Bộ nhớ | Ring buffer giới hạn | 24h soak, RSS tăng < 10% |
| NFR-004 | Ổn định | Không unhandled exception | 24h soak, 0 crash |
| NFR-005 | Khởi động | App mở < 2 s; server start < 500 ms | Đo trên máy tham chiếu |
| NFR-006 | Tương thích | Windows 10/11 x64; Linux x64 CLI | CI matrix |
| NFR-007 | DPI | 100/150/200% | Manual/automation |
| NFR-008 | Bảo mật | Không chạy elevated mặc định; TLS P2 | Review |
| NFR-009 | Log | Không lộ secret; rotate | Review |
| NFR-010 | Maintainability | Core coverage ≥ 70%; không warning | CI |
| NFR-011 | Accessibility | Tab order, access key, contrast | Manual |
| NFR-012 | Localization | UI tiếng Anh; resource-ready | Review |
| NFR-013 | Packaging | Self-contained, không cần runtime | Cài trên máy sạch |
| NFR-014 | Observability | Traffic/stats đủ debug | Demo |

---

## 9. Test plan và traceability

### 9.1. Test levels

| Level | Nội dung | Bắt buộc |
|---|---|---|
| Unit | PDU encode/decode, validate, data model, codec, CRC/LRC | P0 |
| Conformance | Golden vector từng FC + exception | P0 |
| Integration | TCP/UDP/serial, multi-client, broadcast, reconnect | P0/P1 |
| Interop | DBI Modbus Poll, pymodbus, mbpoll | P1 |
| Fuzz | Random PDU, truncated frame, bad CRC | P0 |
| Load | 100 device/50 client/1000 req/s | P1 |
| Soak | 24h | P1 |
| UI | Grid, dialog, workspace, traffic, About, DPI | P0/P1 |
| Installer | Cài/gỡ/mở app trên máy sạch | P1 |

### 9.2. Test cases bắt buộc cho các bổ sung mới

| ID | Test | Kỳ vọng |
|---|---|---|
| T-BRAND-001 | `AppInfo.Version` so với `Directory.Build.props` | Khớp |
| T-BRAND-002 | Footer text | `v<version> • dbivn.com` |
| T-BRAND-003 | About dialog | Đủ field, Copy info hoạt động |
| T-BRAND-004 | Click footer/website | Mở URL, không crash nếu lỗi |
| T-UI-030 | Mở Connection dialog ở 1024×768 | Không cắt control, có scroll |
| T-UI-031 | 200% DPI | Không overlap, button thấy đủ |
| T-UI-032 | Checkbox `AutoSize` | Text không bị cắt |
| T-TR-019 | Bind port đang bận | Start fail, MessageBox một lần, status Faulted |
| T-TR-020 | State change khi đóng app | Không cross-thread exception |
| T-CFG-010 | Recent 12 profile trùng | Còn 10, không trùng, mới nhất đầu |
| T-CFG-011 | `recent.json` hỏng | App mở bình thường |
| T-PKG-001 | Chạy build script `-SkipInstaller` | Có publish output |
| T-PKG-002 | Chạy build script đầy đủ | Có setup exe đúng version |
| T-PKG-003 | Cài/gỡ trên máy sạch | Shortcut, App Paths, uninstall sạch |
| T-PKG-004 | Thiếu ISCC | Fail rõ, hướng dẫn |

### 9.3. Golden vector

Tham chiếu [`protocol-conformance.md`](protocol-conformance.md) mục 10. Mỗi FC P0 phải có ít nhất:

- 1 happy path.
- 1 quantity boundary.
- 1 address boundary.
- 1 malformed/exception.

### 9.4. Traceability summary

| Nhóm FR | Test |
|---|---|
| FR-TR | Unit + integration + T-TR-019/020 |
| FR-DEV | Unit + integration multi-device |
| FR-PDU | Conformance + negative matrix |
| FR-SIM | Unit scheduler + UI |
| FR-FLT | Integration từng action |
| FR-OBS | UI + load |
| FR-UI | UI automation/manual |
| FR-CFG | Unit round-trip + corrupt file |
| FR-CLI | Process test + exit codes |
| FR-BRAND/PKG | T-BRAND/T-PKG |

---

## 10. Packaging và release

### 10.1. Version

- `Directory.Build.props`:

```xml
<Project>
  <PropertyGroup>
    <Version>0.1.0</Version>
    <Company>Data Bridge Industrial (DBI)</Company>
    <Authors>DBI</Authors>
    <Copyright>Copyright © 2026 DBI — https://dbivn.com/</Copyright>
    <RepositoryUrl>https://dbivn.com/</RepositoryUrl>
    <IncludeSourceRevisionInInformationalVersion>false</IncludeSourceRevisionInInformationalVersion>
  </PropertyGroup>
</Project>
```

- Không hardcode version trong code, UI, installer.
- `AppInfo.Version` strip `+hash`.

### 10.2. Build script

`build/build-installer.ps1`:

- Tham số: `-Version`, `-Configuration`, `-Runtime`, `-SkipTests`, `-SkipInstaller`.
- Đọc version từ `Directory.Build.props` nếu không truyền.
- Validate semver.
- Publish App self-contained.
- Publish CLI (optional Phase 2).
- Gọi ISCC nếu có; nếu thiếu và không `-SkipInstaller` → lỗi hướng dẫn.
- Output:
  - `artifacts/publish/<runtime>/app/`
  - `artifacts/installer/DBI-ModbusSlave-Setup-<version>.exe`

### 10.3. Installer

- Inno Setup 6/7.
- `AppId` GUID riêng cho slave.
- `DefaultDirName={autopf}\DBI Modbus Slave`.
- Start Menu shortcut, optional desktop shortcut, App Paths, uninstall icon.
- `SetupIconFile=src/DBI.ModbusSlave.App/App.ico`.
- `CloseApplications=force`.
- Không cài poll; suite installer do repo poll quản lý.

### 10.4. Suite boundary

- Repo này sở hữu binary/app/installer của **DBI Modbus Slave**.
- Repo `dbi-modbus-poll` có thể đóng gói suite; khi đó consume **published artifacts** của slave, không copy source.
- Không để hai installer ghi đè lẫn nhau; AppId và thư mục riêng.

---

## 11. Roadmap và Definition of Done

### Phase 0 — Scaffold + protocol core

**Deliverables:**

- Solution + 5 project.
- `Directory.Build.props`, `AppInfo`, `AboutDialog`, `App.ico`, `DialogLayout`.
- Core data model per-device.
- PDU dispatcher + FC01–06/0F/10 + exception + counters.
- Golden vector + unit test.
- Build script + installer skeleton.
- README cập nhật.

**DoD:**

- [ ] `dotnet build` sạch.
- [ ] `dotnet test` pass.
- [ ] Core build Linux.
- [ ] Golden vector P0 pass.
- [ ] About/footer version đúng.
- [ ] Installer `-SkipInstaller` chạy được.
- [ ] Không reference poll repo.

### Phase 1 — MVP

**Deliverables:**

- TCP + serial RTU/ASCII + RTU-over-TCP.
- Multi-device UI, grid, start/stop, traffic.
- Workspace, CSV.
- Start failure surfacing, recent profiles.
- Integration test với master.

**DoD:**

- [ ] J1–J3 pass.
- [ ] 100 device, dữ liệu độc lập.
- [ ] Exception/negative matrix pass.
- [ ] Broadcast serial đúng.
- [ ] UI không freeze.
- [ ] Installer cài được.

### Phase 2 — Parity

- P1 features: FC mở rộng, UDP/IPv6, format/scaling/color, simulation, faults, MDI/chart/print, COM, CLI, `.mbs`.
- DoD theo parity matrix.

### Phase 3 — Khác biệt

- Scenario/assert, Docker/Linux, REST/metrics, TLS, record/replay.
- DoD theo P2.

---

## 12. Open questions và default

| # | Câu hỏi | Default đề xuất |
|---|---|---|
| 1 | Có auto-map 0–65535? | Không; bắt buộc block, có template quick start |
| 2 | TCP unit policy mặc định | `strict` |
| 3 | Unit không khớp serial | Im lặng |
| 4 | FC lạ trên TCP | Exception 01 |
| 5 | Ghi readOnly | Exception 02 |
| 6 | Unit 0 TCP | Ignore (không broadcast) |
| 7 | Auto-retry start | Tắt mặc định |
| 8 | Workspace format | JSON riêng, không cố tương thích `.msw` |
| 9 | UI tiếng Việt | P2; tiếng Anh trước |
| 10 | TLS | P2 |
| 11 | Chart/print | P1 |
| 12 | .NET version | 8 LTS |

> Agent không được tự đổi default nếu chưa được duyệt.

### Simulation profile parameters

Use min/max and step for increment/decrement, min/max and seed for random, from/to/step for ramp, amplitude/offset/periodMs for sine/square/triangle. Constant uses from, then offset, then the starting cell value. Toggle alternates zero and one. Pattern accepts an optional numeric array named pattern (default [0, 1]). Loop defaults to true; disabling it holds the final ramp or pattern value, or clamps increment/decrement at the configured bound. Values use engineering units for typed cells. Each sample writes the full cell under the device lock. An unrepresentable sample retains the last value.
