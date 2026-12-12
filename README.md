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
| [`docs/requirements-detailed.md`](docs/requirements-detailed.md) | **Yêu cầu chi tiết binding**: FR/AR/NFR, acceptance criteria, data contract, UI spec, error matrix, test plan, packaging |
| [`docs/modbus-slave-research.md`](docs/modbus-slave-research.md) | Khảo sát Modbus slave, benchmark Witte Modbus Slave, công cụ open-source, khoảng trống thị trường |
| [`docs/modbus-slave-parity-matrix.md`](docs/modbus-slave-parity-matrix.md) | Ma trận tính năng P0/P1/P2 kèm hành vi yêu cầu và trạng thái |
| [`docs/dbi-modbus-slave-spec.md`](docs/dbi-modbus-slave-spec.md) | Đặc tả chi tiết: phạm vi, kiến trúc, dữ liệu, transport, protocol, UI, FR/NFR, nghiệm thu, roadmap |
| [`docs/protocol-conformance.md`](docs/protocol-conformance.md) | Chuẩn tham chiếu: frame format, giới hạn FC, exception, timing, checklist chống lỗi |
| [`docs/AGENT-PROMPT.md`](docs/AGENT-PROMPT.md) | **Prompt copy-paste** giao agent triển khai Phase 0 + Phase 1, kèm checkpoint và DoD |
| [`docs/IMPLEMENTATION-PROMPT.md`](docs/IMPLEMENTATION-PROMPT.md) | Brief giao việc ngắn: mục tiêu, quyết định, Phase 0, quy tắc code, DoD |
| [`docs/IMPLEMENTATION-PROMPT-AUTONOMOUS.md`](docs/IMPLEMENTATION-PROMPT-AUTONOMOUS.md) | Prompt chạy dài: agent tự triển khai Phase A/B tới DONE, không dừng giữa đường, resume qua `PROGRESS.md` |
| [`docs/PROGRESS.md`](docs/PROGRESS.md) | File trạng thái/backlog để agent resume sau mỗi session; cập nhật sau từng item |
| [`samples/clean-slave.json`](samples/clean-slave.json) | Profile mặc định: 2 unit, dữ liệu ổn định, không simulation/fault, auto-start |
| [`samples/demo-energy-meter.json`](samples/demo-energy-meter.json) | Profile demo showcase: simulation + fault injection |
| [`docs/templates/device-profile.example.json`](docs/templates/device-profile.example.json) | Profile nhiều thiết bị mẫu: transport, data area, value, simulation, fault |
| [`docs/templates/register-map.example.csv`](docs/templates/register-map.example.csv) | Register map CSV mẫu |

## Quy ước kế thừa từ DBI Modbus Poll

Sau khi kiểm tra lại repo `dbi-modbus-poll`, các quy ước sau được đưa vào yêu cầu bắt buộc:

1. **Một nguồn version duy nhất** trong `Directory.Build.props`; footer, About, title bar và installer cùng lấy từ đó.
2. **Footer** `v<version> • dbivn.com`, click mở `https://dbivn.com/`.
3. **About dialog** hiển thị product, version, company, runtime, OS, protocol engine, website, copyright; có Copy info.
4. **App icon** dùng cho form, taskbar, About và installer.
5. **Dialog layout** auto-size + scroll, checkbox `AutoSize`, dialog nhiều field dùng `Sizable`, clamp theo working area.
6. **Start/connect failure phải được surface** một lần qua MessageBox + status Faulted; không im lặng, không auto-retry mặc định.
7. **Recent profiles** dedupe, tối đa 10, file lỗi không làm crash.
8. **Build installer** bằng script PowerShell + Inno Setup, output `artifacts/installer/DBI-ModbusSlave-Setup-<version>.exe`.
9. **Repo này sở hữu installer riêng**; suite installer (nếu có) do repo poll quản lý và chỉ consume published artifacts, không copy source.

## Phiên bản & đóng gói

- **Một nguồn version duy nhất:** `Directory.Build.props` (`<Version>`). Không hardcode version trong code/UI/installer.
- **Build bộ cài:**

  ```powershell
  powershell -ExecutionPolicy Bypass -File build/build-installer.ps1
  ```

  Tùy chọn: `-Version 0.1.0`, `-Configuration Debug`, `-Runtime win-x64`, `-SkipTests`, `-SkipInstaller`.

- **Output dự kiến:**

  ```text
  artifacts/publish/win-x64/app/
  artifacts/installer/DBI-ModbusSlave-Setup-<version>.exe
  ```

- **Nâng version:** sửa `<Version>` trong `Directory.Build.props` rồi chạy lại script. Không sửa `.iss`.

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

- **Phiên bản tài liệu:** 0.2 (Baseline — requirements + agent prompt)
- **Ngày:** 12/12/2026
- **Nền tảng:** Windows 10/11 x64 cho UI; Linux x64 cho Core/CLI
- **Runtime:** .NET 8
- **UI:** WinForms .NET 8
- **Code:** Phase A/B đã có Core transport (TCP/UDP/RTU-over-TCP/RTU-over-UDP/serial RTU/ASCII), protocol PDU, profile JSON + validation, register map CSV, workspace `.dbislave` (atomic + backup), ServerHost thống kê, và app WinForms theo mô hình **MDI data window** kiểu Modbus Slave: không còn cây Devices/panel dock dưới, lệnh device dùng cửa sổ đang active (mở picker khi chưa có cửa sổ), traffic/statistics/log nằm trong cửa sổ MDI riêng, nhiều cửa sổ dữ liệu độc lập với dòng trạng thái Tx/Err/ID/function, cột Address/Alias/Value/Format, tìm/goto, F8 slave definition, Ctrl+E device definition, print/print preview, font, PLC base 1, địa chỉ 6 chữ số, address-in-cell, ẩn cột alias, menu File/Edit/Connection/Setup/Display/Functions/Window/Help, toolbar, sửa trực tiếp, copy/paste TSV, listen-only, block editor nhiều block/area, simulation/fault rule editor, profile/CSV/workspace I/O và lưu/khôi phục danh sách cửa sổ trong workspace. Mặc định mở profile sạch `samples/clean-slave.json` và tự start server nếu `transport.autoStart` bật. Chạy `dotnet test` từ thư mục gốc.
- **Smoke UI:** `src\DBI.ModbusSlave.App\bin\Debug\net8.0-windows\DBI.ModbusSlave.App.exe --smoke` → exit 0; log tại `%LOCALAPPDATA%\DBI\Modbus Slave\logs\startup.log`.
- **Tiến độ:** xem [`docs/PROGRESS.md`](docs/PROGRESS.md); kiểm tra tự động bằng `powershell -ExecutionPolicy Bypass -File build/agent-check.ps1` (exit 1 = còn việc, exit 0 = DONE).

> Tài liệu không sao chép mã nguồn hay tài sản của Witte Software; chỉ mô tả hành vi chức năng để triển khai sản phẩm độc lập của DBI.

P1.1 — New/Open/Demo/Exit hỏi lưu workspace khi có thay đổi dữ liệu, thiết bị, CSV hoặc kết nối. Cancel giữ workspace hiện tại. Smoke bỏ qua hộp thoại.

P1.2 — Profile validation reports the initial value path for non-finite float32/float64 conversions.

P1.3 — MBAP TCP/UDP routes unit 0 through the configured unit policy. An unresolved unit 0 returns gateway exception 0x0B.

P1.4 — Traffic displays Get Comm Event Counter for 0x0B and Report Server ID for 0x11.

P1.5 — The first unexpected UI exception shows the startup log location. Later exceptions are logged. Smoke mode suppresses the dialog.

P2 — Fault rules run in profile order. The first matching FC/address overlap that passes probability wins. Drop executes the request and loses its reply. Silent ignores the request, including writes. Delay uses delayMs. Corrupt flips the last response byte (CRC for RTU). Duplicate emits two replies. Disconnect sends one reply and closes TCP; UDP sends one datagram. ServerOptions.FaultSeed selects a reproducible random sequence.

P3 — Simulation runs while the host is Running, at each target’s intervalMs (minimum 50). The grid highlights simulated values and shows their interval in the tooltip. A master write remains visible until the next sample. It does not reset oscillator phase, ramp or RNG. Manual targets retain writes. Restart captures current values and resets phase and seeds.

P4 — FC07, FC08 Return Query Data, FC0B, FC11, FC16, FC17 and FC2B/0E are available on the host. FC17 validates both ranges and writes before reading under the device lock.

P5 — Select RTU or ASCII in Connection Settings and set the serial port, baud, bits, parity, stop bits, RTS and local echo. CLI: dotnet run --project src/DBI.ModbusSlave.Cli -- run profile.json. Serial unit 0 broadcasts FC5/6/15/16 without a reply; other unmatched IDs are silent. Core uses ISerialLine. App and CLI open the hardware port using System.IO.Ports.

P6 — IPv6 loopback tests cover TCP and UDP. Run build/test-interop.py after a Debug build for the independent PyModbus check.
