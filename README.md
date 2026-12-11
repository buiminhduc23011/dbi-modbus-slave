# DBI Modbus Slave

Tài liệu nghiên cứu và đặc tả để xây dựng **DBI Modbus Slave** — trình giả lập Modbus **server/slave** đa thiết bị trên **Windows desktop .NET 8**, cùng định hướng protocol với **DBI Modbus Poll**.

Repo này là **docs-first**: toàn bộ yêu cầu, ma trận parity, đặc tả protocol và tiêu chí nghiệm thu được chốt trước khi scaffold code.

## Mục tiêu

- Giả lập **nhiều slave/server** cùng lúc (tối thiểu 100 unit ID), mỗi thiết bị có không gian dữ liệu riêng.
- Hỗ trợ đầy đủ transport thực tế: **Modbus TCP, UDP, RTU serial, ASCII serial, RTU-over-TCP, RTU-over-UDP**.
- Hỗ trợ các function code mà master thường dùng, xử lý đúng exception, giới hạn quantity và địa chỉ.
- Cho phép **sửa dữ liệu trực tiếp**, mô phỏng giá trị, và **fault injection** để test master.
- Có **traffic monitor**, log, workspace, import/export register map.
- Có **headless CLI** chạy trên Linux/Docker để dùng trong CI.
- Tái sử dụng được protocol primitive từ hệ sinh thái DBI; không phụ thuộc UI.

## Quyết định đã chốt

1. **Tên repo:** `dbi-modbus-slave`; tên sản phẩm làm việc: **DBI Modbus Slave**.
2. **Slave là server**, không phải master; không trộn chức năng poll vào app này.
3. **WinForms .NET 8** cho UI Windows; **Core .NET 8 cross-platform** cho engine và CLI.
4. **Không sao chép mã/asset của Witte Software**; chỉ đối chiếu hành vi chức năng.
5. **Protocol engine tự viết trong repo**, chỉ dùng `DBI.Drivers.Modbus` cho primitive nếu phù hợp.
6. **Docs-first + test vector**: mỗi function code phải có golden vector trước khi coi là hoàn thành.
7. **Không phụ thuộc repo `dbi-modbus-poll`**: prototype hiện có sẽ được copy sang và mở rộng, không reference ngược.
8. **Ưu tiên đúng protocol hơn đủ tính năng**: slave trả sai byte sẽ làm hỏng bài test của master.

## Nội dung

| Tài liệu | Mô tả |
|---|---|
| [`docs/modbus-slave-research.md`](docs/modbus-slave-research.md) | Khảo sát Modbus slave, benchmark Witte Modbus Slave, công cụ open-source, khoảng trống thị trường |
| [`docs/modbus-slave-parity-matrix.md`](docs/modbus-slave-parity-matrix.md) | Ma trận tính năng P0/P1/P2 kèm hành vi yêu cầu và trạng thái |
| [`docs/dbi-modbus-slave-spec.md`](docs/dbi-modbus-slave-spec.md) | Đặc tả chi tiết: phạm vi, kiến trúc, dữ liệu, transport, protocol, UI, FR/NFR, nghiệm thu, roadmap |
| [`docs/protocol-conformance.md`](docs/protocol-conformance.md) | Chuẩn tham chiếu: frame format, giới hạn FC, exception, timing, checklist chống lỗi |
| [`docs/IMPLEMENTATION-PROMPT.md`](docs/IMPLEMENTATION-PROMPT.md) | Brief giao việc cho AI/dev: mục tiêu, quyết định, Phase 0, quy tắc code, DoD |
| [`docs/templates/device-profile.example.json`](docs/templates/device-profile.example.json) | Profile nhiều thiết bị mẫu: transport, data area, value, simulation, fault |
| [`docs/templates/register-map.example.csv`](docs/templates/register-map.example.csv) | Register map CSV mẫu |

## Cấu trúc dự kiến

```
dbi-modbus-slave/
├─ DBI.ModbusSlave.sln
├─ src/
│  ├─ DBI.ModbusSlave.Core/        net8.0, cross-platform: transport, protocol, data, simulation, fault
│  ├─ DBI.ModbusSlave.App/         net8.0-windows, WinForms MDI
│  ├─ DBI.ModbusSlave.Cli/         net8.0, headless
│  ├─ DBI.ModbusSlave.Automation/  COM interop
│  └─ DBI.ModbusSlave.Tests/       unit, integration, conformance, fuzz
├─ docs/
├─ samples/
└─ README.md
```

## Trạng thái

- **Phiên bản tài liệu:** 0.1 (Draft — requirements)
- **Ngày:** 11/12/2026
- **Nền tảng:** Windows 10/11 x64 cho UI; Linux x64 cho Core/CLI
- **Runtime:** .NET 8
- **UI:** WinForms .NET 8
- **Code:** chưa scaffold — bắt đầu ở Phase 0

> Tài liệu không sao chép mã nguồn hay tài sản của Witte Software; chỉ mô tả hành vi chức năng để triển khai sản phẩm độc lập của DBI.
