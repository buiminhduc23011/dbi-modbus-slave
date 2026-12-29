<p align="center">
  <img src="docs/images/hero.svg" alt="dbi-modbus-slave" width="100%">
</p>

<p align="center"><img alt="Windows · Linux" src="https://img.shields.io/badge/Windows%20·%20Linux-0078D4?style=for-the-badge"> <img alt=".NET 8" src="https://img.shields.io/badge/.NET%208-512BD4?style=for-the-badge&logo=dotnet&logoColor=white"> <img alt="Modbus Server Simulator" src="https://img.shields.io/badge/Modbus%20Server%20Simulator-7C3AED?style=for-the-badge"> <img alt="Headless CLI" src="https://img.shields.io/badge/Headless%20CLI-059669?style=for-the-badge"></p>

---

# DBI Modbus Slave

**Trình giả lập Modbus server/slave đa thiết bị cho Windows và Linux: dựng hàng chục unit ID, mô phỏng giá trị, tiêm lỗi và soi traffic để kiểm thử master Modbus.**

DBI Modbus Slave dành cho lập trình viên và kỹ sư đang phát triển master/SCADA/gateway Modbus. Ứng dụng mô phỏng nhiều thiết bị Modbus độc lập trên một tiến trình, hỗ trợ transport thực tế lẫn mô phỏng, có giao diện MDI theo phong cách Modbus Slave và CLI headless chạy trên Linux/Docker cho CI.

## Giao diện

<p align="center"><img src="docs/images/modbus-slave-ui.jpg" alt="DBI Modbus Slave — cửa sổ dữ liệu và traffic monitor" width="100%"></p>

<p align="center"><em>DBI Modbus Slave — cửa sổ dữ liệu và traffic monitor</em></p>

## Tính năng nổi bật

### Transport và giao thức

- **Modbus TCP**, **UDP**, **RTU-over-TCP**, **RTU-over-UDP**, **RTU serial** và **ASCII serial**; hỗ trợ IPv4/IPv6 loopback.
- Cấu hình serial đầy đủ: cổng COM, baud, dữ liệu, parity, stop bit, RTS toggle, remove local echo; tùy chọn keepalive, auto-start server, port tùy chọn hoặc port 0 (OS tự cấp).
- Function code: `01` Read Coils, `02` Read Discrete Inputs, `03` Read Holding Registers, `04` Read Input Registers, `05` Write Single Coil, `06` Write Single Register, `07` Read Exception Status, `08` Diagnostics, `0B` Get Comm Event Counter, `0F` Write Multiple Coils, `10` Write Multiple Registers, `11` Report Server ID, `16` Mask Write Register, `17` Read/Write Multiple Registers, `2B/0E` Read Device Identification.
- Xử lý exception, giới hạn quantity/địa chỉ, chính sách Unit ID 0 và broadcast RTU (FC05/06/15/16).

### Nhiều thiết bị, nhiều vùng nhớ

- Tạo nhiều slave độc lập với Unit ID riêng; mỗi thiết bị có vùng Coils, Discrete Inputs, Holding Registers, Input Registers với block địa chỉ, giá trị khởi tạo và chế độ truy cập riêng.
- Định nghĩa giá trị theo địa chỉ: alias, scale, offset, đơn vị, định dạng hiển thị, mô tả; hỗ trợ nhiều kiểu dữ liệu và word order.
- **Device Manager** để thêm/sửa/nhân bản/xóa thiết bị, xuất/nhập register map CSV và profile JSON.

### Mô phỏng và tiêm lỗi

- **Simulation engine** chạy khi server ở trạng thái Running: manual, constant, increment, decrement, random, ramp, sine, square, triangle, toggle, pattern; cấu hình chu kỳ riêng cho từng target (tối thiểu 50 ms).
- **Fault injection** theo profile: drop, silent, delay, corrupt byte (CRC với RTU), duplicate reply, disconnect TCP/UDP; xác suất, thứ tự rule và seed tái lập được.
- Master ghi xuống sẽ hiển thị ngay trên lưới; lần lấy mẫu kế tiếp tiếp tục theo cấu hình mô phỏng.

### Cửa sổ dữ liệu MDI

- Nhiều cửa sổ dữ liệu độc lập, dòng trạng thái Tx/Err/ID/function; bảng Address/Alias/Value/Format, tìm kiếm và Go to, copy/paste TSV, print/preview, font tùy chọn, PLC base 1, địa chỉ 6 chữ số, address-in-cell, ẩn cột alias.
- Workspace `.dbislave` lưu cửa sổ, thiết bị, cấu hình mạng và trạng thái kết nối; ghi atomic kèm backup.
- Cửa sổ **Communication Traffic**, **Statistics** và **Log** riêng: xem frame, lọc, đếm requests/exceptions, lưu CSV, tạm dừng, copy.
- Chế độ **listen-only**, công cụ sửa nhiều block/area, rule editor cho simulation/fault, quick help (`F1`).

### Headless CLI

Chạy cùng engine mà không cần giao diện, phù hợp CI/Docker/Linux:

```powershell
dotnet run --project src/DBI.ModbusSlave.Cli -- run samples/clean-slave.json
```

## Bắt đầu nhanh

Yêu cầu Windows 10/11 x64 cho ứng dụng desktop; CLI và Core chạy cross-platform với .NET 8.

```powershell
powershell -ExecutionPolicy Bypass -File build/build-installer.ps1
```

Tạo bộ cài và bản publish:

```text
artifacts/publish/win-x64/app/
artifacts/installer/DBI-ModbusSlave-Setup-<version>.exe
```

Tùy chọn: `-Version 0.1.1`, `-Configuration Debug`, `-Runtime win-x64`, `-SkipTests`, `-SkipInstaller`.

Chạy kiểm thử:

```powershell
dotnet test
```

### Profile mẫu

- [`samples/clean-slave.json`](samples/clean-slave.json) — 2 unit, dữ liệu ổn định, không mô phỏng/fault, tự khởi động server.
- [`samples/demo-energy-meter.json`](samples/demo-energy-meter.json) — profile demo có simulation và fault injection.

## Thông tin sản phẩm

- **Nền tảng:** Windows 10/11 x64 (UI) · Linux x64 (Core/CLI) · .NET 8
- **UI:** WinForms MDI
- **Định dạng:** profile JSON, register map CSV, workspace `.dbislave`
- **Kiểm tra nhanh UI:** `src\DBI.ModbusSlave.App\bin\Debug\net8.0-windows\DBI.ModbusSlave.App.exe --smoke` (log tại `%LOCALAPPDATA%\DBI\Modbus Slave\logs\startup.log`)
- **Ứng dụng đồng hành:** [DBI Modbus Poll](../dbi-modbus-poll) để đọc/ghi từ phía master
- **Website:** [dbivn.com](https://dbivn.com)

---

<p align="center"><img src="docs/images/dbi-logo.png" alt="DBI" height="36"> <strong>DBI</strong> · <a href="https://dbivn.com">dbivn.com</a></p>
