# Khảo sát Modbus Slave — công cụ và khoảng trống

> **Mục đích:** làm rõ Modbus slave/server là gì, ai dùng, các sản phẩm tham chiếu có gì, và DBI nên xây gì để vừa đủ dùng thực tế vừa có khác biệt.
>
> **Ngày:** 11/12/2026

---

## 1. Modbus slave/server là gì

Trong Modbus, **slave** (thuật ngữ cũ) hay **server** (thuật ngữ mới trong spec) là bên **nhận request và trả response**. Master/client gửi request đọc/ghi; slave ánh xạ request vào 4 vùng dữ liệu và trả dữ liệu hoặc exception.

### 1.1. Bốn vùng dữ liệu

| Vùng | Địa chỉ quy ước | Kích thước phần tử | Master đọc | Master ghi |
|---|---|---|---|---|
| Coils | 0x | 1 bit | FC01 | FC05, FC0F |
| Discrete Inputs | 1x | 1 bit | FC02 | Không |
| Input Registers | 3x | 16 bit | FC04 | Không |
| Holding Registers | 4x | 16 bit | FC03 | FC06, FC10, FC16, FC17 |

Địa chỉ trên wire là **0-based**. Địa chỉ hiển thị theo quy ước thiết bị là **1-based** (40001, 40101, 110201...). Đây là nguồn lỗi phổ biến khi cấu hình slave.

### 1.2. Unit ID

- Serial: unit ID 1–247 theo spec, thực tế nhiều thiết bị cho 1–255. Unit 0 là **broadcast**: thực thi write nhưng không trả lời.
- TCP: unit ID dùng cho gateway/brigde, nhiều thiết bị bỏ qua. Unit 0 trên TCP **không phải broadcast** theo chuẩn; một số tool dùng 0 để nói trực tiếp với thiết bị TCP.
- Slave simulator cần cấu hình rõ: lọc theo unit ID, bỏ qua unit ID, hay map unit ID sang thiết bị.

### 1.3. Transport

| Transport | Frame | Ghi chú |
|---|---|---|
| Modbus RTU | Unit + PDU + CRC16 | Serial RS232/RS485; timing t3.5 giữa frame |
| Modbus ASCII | `:` + hex + LRC + CRLF | Serial; dễ debug, chậm hơn |
| Modbus TCP | MBAP 7 byte + PDU | Port 502; nhiều request trên một connection |
| Modbus UDP | MBAP + PDU | Không chuẩn hóa chính thức, phổ biến trong tool |
| RTU over TCP/UDP | RTU ADU đóng trong TCP/UDP | Không phải Modbus TCP chuẩn; dùng cho gateway/thiết bị đặc biệt |

---

## 2. Ai dùng Modbus slave simulator

| Nhóm | Nhu cầu chính |
|---|---|
| Kỹ sư PLC/SCADA | Giả lập thiết bị trước khi hàng thật về; test tag, scaling, alarm |
| Lập trình viên master app | Test đọc/ghi, timeout, reconnect, exception, dữ liệu biên |
| Nhà sản xuất thiết bị | Giả lập master để test firmware slave? (ngược lại) |
| QA/CI | Slave headless, deterministic, chạy trong pipeline |
| Tích hợp hệ thống | Kiểm tra gateway, protocol converter, unit ID mapping |

**Kịch bản điển hình:**

1. Master poll 10 holding register mỗi 1 giây; slave đổi giá trị liên tục để test chart/alarm.
2. Master ghi coil/register; slave giữ giá trị và phản hồi đúng.
3. Master gặp exception 02/03/04; kiểm tra thông báo lỗi và retry.
4. Master gặp timeout/mất kết nối; kiểm tra reconnect và chất lượng dữ liệu.
5. CI chạy integration test với slave cấu hình sẵn, không cần phần cứng.

---

## 3. Benchmark: Witte Modbus Slave

Nguồn: user manual chính thức (2025-01-22) và trang sản phẩm.

### 3.1. Tính năng nổi bật

- **Tới 100 slave trong 100 cửa sổ**, mỗi cửa sổ cấu hình unit ID, function, address, quantity riêng.
- **6 transport:** RTU, ASCII, TCP, UDP, RTU-over-TCP, RTU-over-UDP.
- **14 function code:** 01, 02, 03, 04, 05, 06, 08, 0B, 0F, 10, 11, 16, 17, 2B/0E.
- **28 display format:** signed/unsigned/hex/binary/ASCII; 32/64-bit int; float; double; 4 word/byte order.
- **Scaling**, conditional color, font, address base 0/1, 5/6 digit, ẩn cột tên, số dòng tùy chọn.
- **Auto increment/decrement**, sửa giá trị trực tiếp, giữ giá trị khi master ghi.
- **Real time chart** 12 series, zoom/pan, export CSV.
- **OLE Automation** cho Excel/VBA/Python; workspace `.msw`; export `.mbs`.
- **Traffic monitor**, print/print preview, context help.
- **TCP server:** bind IP/any, port, ignore unit ID.
- **Serial:** baud rate, data bits, parity, stop bits, RTS toggle, DSR/CTS.

### 3.2. Hạn chế quan sát được

- UI và workflow cũ; không có CLI/headless chính thức.
- Fault injection hạn chế: chủ yếu sửa giá trị, không có drop/corrupt/latency theo rule.
- Không có config-as-code, không tiện chạy CI.
- Không có REST/gRPC/metrics.
- Chart và automation mạnh nhưng gắn chặt Windows/COM.
- Không hỗ trợ Modbus/TCP Security (TLS).

---

## 4. Công cụ open-source tham chiếu

| Công cụ | Nền tảng | Điểm mạnh | Điểm yếu |
|---|---|---|---|
| **ModbusPal** | Java | Multi-slave, scripting, RTU/TCP, UI | Cũ, Java runtime, ít bảo trì |
| **pymodbus simulator** | Python | Nhẹ, config JSON, TCP/RTU, dễ CI | Không có UI; fault injection hạn chế |
| **diagslave** | C | Ổn định, đúng protocol, CLI | Không có UI, không mô phỏng phong phú |
| **Modbus Simulator (Witte)** | Windows | Nhiều thiết bị, mô phỏng nâng cao | Thương mại |
| **Simply Modbus** | Windows | Dễ dùng, master + slave | Ít automation, ít format |

### 4.1. Khoảng trống DBI có thể lấp

1. **UI hiện đại + engine cross-platform**: Windows app cho người dùng, CLI/Docker cho CI, cùng một core.
2. **Fault injection có cấu trúc**: theo device/FC/address, delay, drop, corrupt, silent, disconnect — phục vụ test master nghiêm túc.
3. **Config-as-code + scenario/assert**: khai báo bằng JSON/YAML, chạy lại được, seed cố định.
4. **Import/export linh hoạt**: CSV, JSON, `.mbs`, template thiết bị.
5. **Observability**: traffic decode, thống kê, log, metrics.
6. **Tích hợp hệ sinh thái DBI**: dùng chung định dạng workspace/profile với Modbus Poll ở mức hợp lý.

---

## 5. Hệ quả thiết kế

Từ khảo sát trên, các quyết định bắt buộc cho DBI Modbus Slave:

- **Dữ liệu phải thuộc từng device**, không dùng một mảng toàn cục cho mọi unit ID.
- **Phải có serial thật**, không chỉ RTU-over-TCP.
- **Phải validate chặt**: quantity, byte count, address range, value FC05.
- **Phải có exception policy rõ** và không trả exception cho frame CRC/LRC sai.
- **Phải có broadcast đúng ngữ cảnh** (serial vs TCP).
- **UI không được block engine**; traffic/refresh phải dùng queue/coalescing.
- **Phải tách Core khỏi WinForms** ngay từ đầu để CLI/CI dùng lại.
- **Phải có test vector** cho từng FC trước khi mở rộng tính năng.

---

## 6. Tài liệu tham chiếu

- Modbus Organization — *MODBUS Application Protocol Specification V1.1b3*: <https://modbus.org/specs.php>
- Modbus Organization — *MODBUS over Serial Line Specification and Implementation Guide V1.02*: <https://modbus.org/specs.php>
- Modbus Organization — *MODBUS/TCP Security Protocol Specification*: <https://modbus.org/specs.php>
- Witte Software — *Modbus Slave User Manual*: <https://www.modbustools.com/mbslave-user-manual.html>
- Witte Software — *Modbus Slave product page*: <https://www.modbustools.com/modbus_slave.html>
- pymodbus simulator: <https://pymodbus.readthedocs.io/>
- ModbusPal: <https://sourceforge.net/projects/modbuspal/>
- diagslave: <https://www.modbusdriver.com/diagslave.html>

> Các sản phẩm nêu trên thuộc chủ sở hữu tương ứng; tài liệu này chỉ dùng để tham chiếu tính năng, không sao chép mã nguồn hay tài sản.
