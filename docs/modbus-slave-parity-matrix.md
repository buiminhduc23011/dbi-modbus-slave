# Ma trận tính năng — DBI Modbus Slave

> Status updated for the current core and shell; partial means the full requirement is not yet verified.

> **Mục đích:** liệt kê toàn bộ yêu cầu chức năng, ưu tiên và trạng thái để triển khai và nghiệm thu.
>
> **Phiên bản:** 0.2 (Draft) — 12/12/2026
>
> **Trạng thái:** tất cả mục dưới đây đang là **Chưa làm** cho tới khi scaffold code ở Phase 0.
>
> **Bổ sung 0.2:** nhóm B1–B12 (branding, packaging, start failure, recent profiles, dialog/DPI) sau khi rà lại repo `dbi-modbus-poll`.

## Quy ước

- **P0 — MVP:** bắt buộc để bản đầu tiên dùng được để test master.
- **P1 — Parity:** cần để ngang tầm Modbus Slave (Witte) và đủ tính năng test thực tế.
- **P2 — Khác biệt DBI:** nâng cao, làm sau khi P0/P1 ổn định.
- **Trạng thái:** `Chưa làm` → `Đang làm` → `Done` → `Verified` (có test/interop).
- Mỗi mục `Done` phải kèm test tương ứng; mục protocol phải có golden vector.

---

## 1. Transport

| ID | Tính năng | Hành vi yêu cầu | Ưu tiên | Trạng thái |
|---|---|---|---|---|
| T1 | Modbus TCP server | MBAP header, protocol ID = 0, port và bind address cấu hình, port 0 cho ephemeral | P0 | Chưa làm |
| T2 | Nhiều TCP client | Phục vụ đồng thời nhiều connection; mỗi connection giữ thứ tự response | P0 | Chưa làm |
| T3 | Serial RTU | COM port, baud 300–921600, data bits 7/8, parity none/odd/even, stop 1/2, RTS toggle | P0 | Chưa làm |
| T4 | Serial ASCII | Frame `:` + hex + LRC + CRLF; timeout ký tự | P0 | Chưa làm |
| T5 | Modbus UDP | MBAP + PDU trên UDP; bind/port cấu hình | P1 | Chưa làm |
| T6 | RTU over TCP | RTU ADU (unit + PDU + CRC) trong TCP | P0 | Chưa làm |
| T7 | RTU over UDP | RTU ADU trong UDP | P1 | Chưa làm |
| T8 | IPv6 | Listen và kết nối qua IPv6 | P1 | Chưa làm |
| T9 | TCP keepalive / idle timeout | Phát hiện client chết, đóng connection | P1 | Chưa làm |
| T10 | Giới hạn tài nguyên | Max clients, max frame size, backpressure; client chậm không block client khác | P1 | Chưa làm |
| T11 | Modbus/TCP Security (TLS) | TLS 1.2/1.3, X.509, role-based access | P2 | Chưa làm |

---

## 2. Protocol — function code và exception

| ID | Tính năng | Hành vi yêu cầu | Ưu tiên | Trạng thái |
|---|---|---|---|---|
| P1 | FC01 Read Coils | Quantity 1–2000; byte count `(qty+7)/8`; bit order LSB-first | P0 | Một phần |
| P2 | FC02 Read Discrete Inputs | Quantity 1–2000 | P0 | Một phần |
| P3 | FC03 Read Holding Registers | Quantity 1–125; big-endian từng register | P0 | Một phần |
| P4 | FC04 Read Input Registers | Quantity 1–125 | P0 | Một phần |
| P5 | FC05 Write Single Coil | Chỉ nhận `0x0000`/`0xFF00`; echo request | P0 | Một phần |
| P6 | FC06 Write Single Register | Ghi 1 holding register; echo request | P0 | Một phần |
| P7 | FC0F Write Multiple Coils | Quantity 1–1968; byte count khớp | P0 | Một phần |
| P8 | FC10 Write Multiple Registers | Quantity 1–123; byte count = qty × 2 | P0 | Một phần |
| P9 | Exception 01 Illegal Function | FC không hỗ trợ | P0 | Một phần |
| P10 | Exception 02 Illegal Data Address | Địa chỉ ngoài vùng cấu hình hoặc vượt biên | P0 | Một phần |
| P11 | Exception 03 Illegal Data Value | Quantity/byte count/value không hợp lệ | P0 | Một phần |
| P12 | Exception 04 Server Device Failure | Lỗi nội bộ khi xử lý | P0 | Một phần |
| P13 | FC08 Diagnostics | Các subfunction chính: return query, counters, listen-only, clear counters | P1 | Chưa làm |
| P14 | FC0B Get Comm Event Counter | Trả status word + event count | P1 | Chưa làm |
| P15 | FC11 Report Server ID | Server ID, run indicator, additional data | P1 | Chưa làm |
| P16 | FC16 Mask Write Register | `(current AND andMask) OR (orMask AND NOT andMask)` | P1 | Chưa làm |
| P17 | FC17 Read/Write Multiple Registers | Read 1–125, write 1–121; write trước, đọc sau; transaction nhất quán | P1 | Chưa làm |
| P18 | FC2B/0E Read Device Identification | Conformity 01/02/03; more follows; next object ID; vendor/product/revision | P1 | Chưa làm |
| P19 | Exception 05/06/0A/0B | Acknowledge, server busy, gateway path/target | P1 | Chưa làm |
| P20 | Broadcast | Serial unit 0: thực thi write, không response; TCP: cấu hình ignore/pass | P0 | Một phần |
| P21 | Lọc unit ID | Mỗi device một unit ID; unit không khớp thì im lặng (serial) hoặc theo policy (TCP) | P0 | Một phần |
| P22 | Counters | Bus message, bus comm error, exception, server message, no-response, NAK, busy, overrun | P1 | Chưa làm |
| P23 | Malformed frame | CRC/LRC sai: bỏ frame, không exception; PDU quá ngắn: exception phù hợp | P0 | Chưa làm |
| P24 | Transaction ordering | TCP: response đúng thứ tự request trên từng connection | P0 | Chưa làm |

---

## 3. Data model và cấu hình thiết bị

| ID | Tính năng | Hành vi yêu cầu | Ưu tiên | Trạng thái |
|---|---|---|---|---|
| D1 | Nhiều device | Tối thiểu 100 unit ID, mỗi device bật/tắt độc lập | P0 | Một phần |
| D2 | Bốn vùng dữ liệu riêng | Coils, discrete inputs, holding, input cho từng device | P0 | Một phần |
| D3 | Vùng địa chỉ cấu hình | Start address, length, giá trị mặc định; không bắt buộc 0–65535 | P0 | Một phần |
| D4 | Sparse storage | Chỉ cấp phát vùng đã khai báo; hỗ trợ nhiều block rời | P1 | Một phần |
| D5 | Access policy | Holding/coils read-write; input/discrete read-only từ master; UI vẫn sửa được | P0 | Một phần |
| D6 | Snapshot nhất quán | Đọc nhiều register trong một lock/snapshot; không trả dữ liệu nửa cũ nửa mới | P0 | Một phần |
| D7 | Write transaction | Ghi nhiều register/coil là một transaction; lỗi giữa chừng không để dữ liệu rác | P1 | Chưa làm |
| D8 | Giá trị mặc định / fill pattern | Khởi tạo 0, 0xFF, hoặc pattern theo vùng | P1 | Chưa làm |
| D9 | Giới hạn truy cập theo vùng | Read-only, write-protected, cho phép một phần dải địa chỉ | P1 | Chưa làm |
| D10 | Device profile | Import/export JSON mô tả transport, device, area, value, simulation, fault | P1 | Chưa làm |
| D11 | Register map CSV | Import/export address, name, type, format, scale, unit, initial, description | P0 | Chưa làm |
| D12 | Template thiết bị | Profile mẫu: energy meter, VFD, PLC, sensor | P2 | Chưa làm |

---

## 4. Giao diện người dùng

| ID | Tính năng | Hành vi yêu cầu | Ưu tiên | Trạng thái |
|---|---|---|---|---|
| U1 | MDI nhiều cửa sổ | Mỗi device/cửa sổ hiển thị một vùng dữ liệu; mở/đóng/sắp xếp | P1 | Chưa làm |
| U2 | Grid dữ liệu | Address, name, value, signed, hex; sửa trực tiếp khi server chạy | P0 | Chưa làm |
| U3 | Tab theo vùng | Coils, discrete, holding, input cho device đang chọn | P0 | Chưa làm |
| U4 | Start/Stop server | Chọn transport, port/COM, trạng thái listen, số client | P0 | Chưa làm |
| U5 | Trạng thái trực quan | Đèn running, request rate, exception rate, last error | P0 | Chưa làm |
| U6 | Tìm / goto address | Nhảy nhanh tới địa chỉ, lọc theo tên/giá trị | P1 | Chưa làm |
| U7 | Copy/paste Excel | Dán nhiều ô, giữ format hiện tại | P1 | Chưa làm |
| U8 | Format hiển thị | 28 format: signed/unsigned/hex/binary/ASCII, 32/64-bit, float/double, 4 word order | P1 | Chưa làm |
| U9 | Scaling | Đường thẳng (X1,Y1)-(X2,Y2), precision; chỉ cho 16/32-bit integer | P1 | Chưa làm |
| U10 | Conditional color | 2 rule + default, 7 toán tử như Witte | P1 | Chưa làm |
| U11 | Font / address base / 5-6 digit | Tùy chỉnh font, hiển thị PLC base 1, địa chỉ 6 chữ số | P1 | Chưa làm |
| U12 | Chart realtime | 12 series, trục trái/phải, zoom/pan, export CSV | P1 | Chưa làm |
| U13 | Print / print preview | In grid và cấu hình | P1 | Chưa làm |
| U14 | Context help | F1, Shift+F1 | P1 | Chưa làm |
| U15 | Pause refresh | Tạm dừng cập nhật grid để đọc/soi giá trị | P1 | Chưa làm |
| U16 | Layout workspace | Lưu vị trí/kích thước cửa sổ, chart, connection | P1 | Chưa làm |
| U17 | Log viewer | Xem traffic/log trong app, filter, copy, lưu file | P0 | Chưa làm |

---

## 5. Simulation

| ID | Tính năng | Hành vi yêu cầu | Ưu tiên | Trạng thái |
|---|---|---|---|---|
| S1 | Sửa tay | Ghi giá trị vào cell, áp dụng ngay cho lần đọc kế tiếp | P0 | Chưa làm |
| S2 | Increment / decrement | Tự tăng/giảm theo bước và chu kỳ | P1 | Chưa làm |
| S3 | Random | Ngẫu nhiên trong khoảng, seed cấu hình | P1 | Chưa làm |
| S4 | Ramp / sine / square | Sóng theo biên độ, offset, chu kỳ | P1 | Chưa làm |
| S5 | Pattern / toggle | Bit pattern, toggle coil theo chu kỳ | P1 | Chưa làm |
| S6 | Per-cell behavior | Mỗi ô một behavior, interval riêng, bật/tắt | P1 | Chưa làm |
| S7 | Write behavior | Master ghi vào: giữ, reset, follow, auto-revert sau N ms | P1 | Chưa làm |
| S8 | Formula / dependency | Ô A tính từ ô B/C (ví dụ scale, offset, tổng) | P2 | Chưa làm |
| S9 | Scenario timeline | Chuỗi bước thay đổi giá trị theo thời gian | P2 | Chưa làm |
| S10 | Seed cố định | Chạy lại cho cùng kết quả | P2 | Chưa làm |

---

## 6. Fault injection

| ID | Tính năng | Hành vi yêu cầu | Ưu tiên | Trạng thái |
|---|---|---|---|---|
| F1 | Forced exception | Trả exception 01–0B theo device/FC/address | P0 | Chưa làm |
| F2 | Response delay | Delay cố định hoặc ngẫu nhiên trong khoảng | P0 | Chưa làm |
| F3 | Drop request | Không trả lời (timeout phía master) | P1 | Chưa làm |
| F4 | Corrupt response | Sai CRC/LRC, sai byte count, cắt frame | P1 | Chưa làm |
| F5 | Duplicate response | Gửi response 2 lần | P1 | Chưa làm |
| F6 | Disconnect after N | Đóng TCP connection sau N request | P1 | Chưa làm |
| F7 | Silent device | Device không bao giờ trả lời | P0 | Chưa làm |
| F8 | Listen only | FC08 subfunction 04: nhận nhưng không trả lời | P1 | Chưa làm |
| F9 | Rule engine | Kết hợp device + FC + address range + xác suất | P1 | Chưa làm |
| F10 | Fuzz / mutation | Tự sinh response lỗi để test độ bền master | P2 | Chưa làm |

---

## 7. Observability

| ID | Tính năng | Hành vi yêu cầu | Ưu tiên | Trạng thái |
|---|---|---|---|---|
| O1 | Traffic monitor | Hex + decode FC, timestamp, hướng, endpoint | P0 | Chưa làm |
| O2 | Ring buffer | Giới hạn bộ nhớ, không treo UI khi traffic cao | P0 | Chưa làm |
| O3 | Filter / pause | Lọc theo device/FC/hướng; tạm dừng để soi | P1 | Chưa làm |
| O4 | Log file | Text/CSV, rotate, timestamp, đầy đủ frame | P1 | Chưa làm |
| O5 | Statistics | Request, response, exception, latency min/avg/max, theo device | P1 | Chưa làm |
| O6 | Decode chi tiết | Address, quantity, byte count, exception, lỗi validate | P1 | Chưa làm |
| O7 | Metrics endpoint | Prometheus/OpenTelemetry | P2 | Chưa làm |

---

## 8. Lưu trữ, automation, vận hành

| ID | Tính năng | Hành vi yêu cầu | Ưu tiên | Trạng thái |
|---|---|---|---|---|
| A1 | Workspace `.dbislave` | Lưu transport, device, value, simulation, fault, layout | P0 | Chưa làm |
| A2 | Auto-save / crash recovery | Không mất cấu hình khi app tắt bất thường | P1 | Chưa làm |
| A3 | Import `.mbs` | Đọc file export từ Modbus Poll (best-effort) | P1 | Chưa làm |
| A4 | Export `.mbs` | Xuất dữ liệu để master mở | P1 | Chưa làm |
| A5 | OLE/COM | `DBI.ModbusSlave.Application` và `Document`; đọc/ghi giá trị, setup vùng | P1 | Chưa làm |
| A6 | CLI headless | `run`, `validate`, `export-template`; config JSON; log | P1 | Chưa làm |
| A7 | Docker/Linux | Image chạy CLI, không cần UI | P2 | Chưa làm |
| A8 | REST/gRPC control | Đổi giá trị, inject fault, đọc stats khi đang chạy | P2 | Chưa làm |
| A9 | Scenario/assert | Chạy kịch bản, assert request/response, exit code cho CI | P2 | Chưa làm |
| A10 | Record/replay | Ghi traffic, phát lại deterministically | P2 | Chưa làm |

---

## 8A. Branding, packaging, UX conventions (bổ sung sau khi rà repo poll)

| ID | Tính năng | Hành vi yêu cầu | Ưu tiên | Trạng thái |
|---|---|---|---|---|
| B1 | Version một nguồn | `Directory.Build.props`; footer/About/title/installer cùng version | P0 | Một phần |
| B2 | Footer website | `v<version> • dbivn.com`; click mở https://dbivn.com/ | P0 | Một phần |
| B3 | About dialog | Product, version, company, runtime, OS, protocol engine, website, copyright; Copy info | P0 | Một phần |
| B4 | App icon | Form, taskbar, About, installer | P1 | Một phần |
| B5 | Dialog layout | Auto-size, scroll, buttons bottom, clamp theo working area | P1 | Một phần |
| B6 | DPI | 1024×768, 150%, 200% không cắt/overlap control | P1 | Chưa làm |
| B7 | Start failure surfacing | MessageBox một lần + status Faulted; không auto-retry mặc định | P0 | Chưa làm |
| B8 | State event an toàn | Cập nhật UI cross-thread không exception khi đóng app | P0 | Chưa làm |
| B9 | Recent profiles | Max 10, dedupe, file lỗi bỏ qua, lưu `%LOCALAPPDATA%` | P1 | Chưa làm |
| B10 | Standalone installer | `build/build-installer.ps1` + Inno Setup, output `DBI-ModbusSlave-Setup-<version>.exe` | P1 | Chưa làm |
| B11 | Suite boundary | Repo slave sở hữu installer riêng; suite installer consume published artifacts | P1 | Chưa làm |
| B12 | Test bổ sung | Test version/About/start failure/recent/dialog/installer | P0 | Chưa làm |

---

## 9. Nền tảng và chất lượng

| ID | Yêu cầu | Tiêu chí | Ưu tiên |
|---|---|---|---|
| N1 | Build | `dotnet build` sạch Debug/Release, không warning trong project | P0 |
| N2 | Test | Unit + integration + conformance + fuzz; coverage ≥ 70% Core | P0 |
| N3 | Interop | Master DBI Modbus Poll, pymodbus, mbpoll; Modbus Poll nếu có license | P0 |
| N4 | Serial | Test với com0com và USB-RS485 thật; timing, RTS, echo | P1 |
| N5 | Hiệu năng | 100 device, 50 TCP client, 1000 request/s; UI vẫn phản hồi | P1 |
| N6 | Ổn định | Soak 24h không leak, không unhandled exception, memory ổn định | P1 |
| N7 | Đa ngôn ngữ | UI tiếng Việt/tiếng Anh (tối thiểu tiếng Anh) | P2 |
| N8 | Đóng gói | Self-contained win-x64 zip; CLI linux-x64 | P1 |
| N9 | Tài liệu | README, spec, protocol conformance, changelog | P0 |

---

## 10. Liên hệ với Modbus Poll companion (S1–S6)

| Modbus Poll matrix | Repo này |
|---|---|
| S1 TCP/RTU/ASCII server | T1, T3, T4, T5, T6, T7 |
| S2 Data windows | D1–D3, U1–U3 |
| S3 Value simulation | S1–S9 |
| S4 Exception/latency | F1–F10 |
| S5 Import/export | D10–D12, A1–A4 |
| S6 Traffic/log | O1–O7 |
| S7 Branding/packaging/UX | B1–B12 |

---

## 11. Tiêu chí nghiệm thu bản 1.0

1. Toàn bộ mục **P0** hoạt động và có test.
2. Toàn bộ **P1** cốt lõi (transport, FC, format, simulation, fault, traffic, workspace, CLI) hoạt động.
3. Có golden vector cho từng FC; fuzz test không crash.
4. Interop thành công với master DBI Modbus Poll và ít nhất một master độc lập (pymodbus hoặc mbpoll).
5. Serial RTU/ASCII chạy với com0com; có biên bản test USB-RS485 thật.
6. 100 device + 50 client + 1000 req/s trong 1 giờ không lỗi.
7. Soak 24h không leak, không unhandled exception.
8. UI không block khi traffic cao; ring buffer hoạt động đúng.
9. Không có tính năng nào gây ghi nhầm vào vùng read-only của master.
