# Agent prompt — DBI Modbus Slave

> **Lưu ý:** prompt này dừng ở Phase 0 + Phase 1 và có lệnh "stop and ask", nên agent sẽ dừng giữa đường.
> Cho các lần chạy dài tới DONE, dùng [`IMPLEMENTATION-PROMPT-AUTONOMOUS.md`](IMPLEMENTATION-PROMPT-AUTONOMOUS.md)
> cùng file trạng thái [`PROGRESS.md`](PROGRESS.md).
>
> Copy the block below into a fresh coding-agent session opened at:
> `C:\Users\ducbu\Documents\GitHub\dbi-modbus-slave`
>
> This prompt covers **Phase 0 and Phase 1 (MVP)**. Do not start Phase 2.

---

```text
You are the implementation agent for DBI Modbus Slave.

Repository: C:\Users\ducbu\Documents\GitHub\dbi-modbus-slave
Platform: Windows 11, .NET 8 SDK, PowerShell.
Current state: docs-only repository. No solution or source code yet.

MISSION
Build a production-quality Modbus server/slave simulator:
- Core .NET 8 cross-platform, UI-free.
- WinForms .NET 8 desktop app.
- Headless CLI .NET 8.
- Correct Modbus protocol first, features second.
- Phase 0 and Phase 1 only; stop before Phase 2.

READ FIRST, IN THIS ORDER
1. README.md
2. docs/requirements-detailed.md        (binding requirements and acceptance criteria)
3. docs/protocol-conformance.md        (protocol correctness; highest precedence)
4. docs/dbi-modbus-slave-spec.md       (architecture and behavior)
5. docs/modbus-slave-parity-matrix.md  (scope and priority)
6. docs/IMPLEMENTATION-PROMPT.md       (short implementation brief)
7. docs/templates/device-profile.example.json
8. docs/templates/register-map.example.csv

If any document conflicts, protocol-conformance.md wins for protocol behavior,
then requirements-detailed.md wins for product behavior. If ambiguity remains,
stop and ask; do not invent behavior.

NON-NEGOTIABLE CONSTRAINTS
- Do not modify C:\Users\ducbu\Documents\GitHub\dbi-modbus-poll.
- Do not add a ProjectReference, file link, or package reference to the poll repo.
- You may read DBI-owned assets from the poll repo:
  - ..\dbi-modbus-poll\src\DBI.ModbusPoll.App\App.ico
  - ..\dbi-modbus-poll\src\DBI.ModbusPoll.App\DialogLayout.cs (for convention only)
  - ..\dbi-modbus-poll\src\DBI.ModbusPoll.Core\AppInfo.cs (for convention only)
  Copy/adapt; never reference. Do not copy any Witte Software code or assets.
- Core must target net8.0 and must not reference System.Windows.Forms or Windows-only APIs.
- No global 65536-entry store shared by all unit IDs. Data must be per device.
- No lock held across await. No protocol handler may throw an unhandled .NET exception.
- Never return a Modbus response for a frame with bad CRC/LRC.
- Do not disable, skip, or weaken tests to make a build pass.
- Do not commit bin/, obj/, artifacts/, or user-specific files.
- Do not hardcode the product version anywhere. Use Directory.Build.props + AppInfo.

DELIVERABLE STRUCTURE
DBI.ModbusSlave.sln
Directory.Build.props
src/DBI.ModbusSlave.Core/
src/DBI.ModbusSlave.App/
src/DBI.ModbusSlave.Cli/
src/DBI.ModbusSlave.Tests/
build/build-installer.ps1
installer/DBI.ModbusSlave.iss
docs/ (existing; update if behavior changes)
samples/

Use these targets:
- Core: net8.0
- App: net8.0-windows, UseWindowsForms=true
- Cli: net8.0
- Tests: net8.0, xUnit
Enable Nullable and ImplicitUsings. Core/Tests should treat warnings as errors.

============================================================
PHASE 0 — SCAFFOLD, BRANDING, PROTOCOL CORE
============================================================

Step 0.1 — Repository hygiene
- Run git status. Confirm the working tree is clean before starting.
- Create the solution and projects with dotnet CLI.
- Add a root Directory.Build.props:
  Version 0.1.0
  Company "Data Bridge Industrial (DBI)"
  Authors "DBI"
  Copyright "Copyright © 2026 DBI — https://dbivn.com/"
  RepositoryUrl "https://dbivn.com/"
  IncludeSourceRevisionInInformationalVersion false
- Do not put Version in individual csproj files.

Step 0.2 — Branding foundation
- Add DBI.ModbusSlave.Core/AppInfo.cs:
  ProductName from AssemblyProductAttribute, fallback "DBI Modbus Slave".
  Version from AssemblyInformationalVersion, strip everything after '+',
  fallback AssemblyVersion, then "0.0.0".
  VersionLabel => "v" + Version.
  Company, RuntimeDescription, OperatingSystemDescription, WebsiteUrl
  ("https://dbivn.com/"), WebsiteDisplay ("dbivn.com"), OpenWebsite().
- Add Product and Description to the App csproj:
  Product "DBI Modbus Slave"
  Description "Multi-device Modbus server/slave simulator for TCP, UDP, RTU and ASCII."
- Add AboutDialog in the App project. It must show:
  icon, product, version, company, runtime, OS, protocol engine "DBI.ModbusSlave.Core",
  website, copyright; buttons OK, DBI Website, Copy info.
  It must not hardcode version text.
- Add a minimal main form with:
  title "DBI Modbus Slave vX.Y.Z", menu File/Help, Help -> DBI Website,
  Help -> About DBI Modbus Slave, status bar with the version/website link
  "vX.Y.Z  •  dbivn.com".
- Add DialogLayout helper in the App project:
  fields Dock=Top + AutoSize + GrowAndShrink, scrollable viewport,
  buttons Dock=Bottom, clamp dialog size to screen working area, AutoSize buttons.
- Copy App.ico from the poll repo if available; otherwise create a simple
  placeholder .ico and note it in the final report. Set ApplicationIcon.
- Ensure checkboxes/radio buttons in dialogs use AutoSize=true and
  multi-field dialogs use FormBorderStyle.Sizable.

Step 0.3 — Core data model
Implement in DBI.ModbusSlave.Core:
- ModbusArea enum: Coils, DiscreteInputs, HoldingRegisters, InputRegisters.
- AccessMode enum: ReadWrite, ReadOnly, WriteOnly.
- AreaBlock: Start, Length, InitialValue, Access, FillPattern.
- SlaveDevice: UnitId, Name, Enabled, Description, Areas, Values, Simulation, Faults;
  methods for validated reads/writes and snapshots.
- DataStore per device, not global. Use sparse blocks or validated address ranges.
- ValueDefinition: area, address, type, word order, scale, offset, unit, format,
  access, initial, name, description.
- Value types: int16, uint16, int32, uint32, int64, uint64, float32, float64, bool.
- Word order: ABCD, DCBA, BADC, CDAB (big-endian, little-endian, byte swaps).
- Validation:
  start >= 0, length >= 1, start + length <= 65536 using int arithmetic;
  no overlapping blocks within the same device/area;
  no duplicate unit IDs; unit ID 0..255; warn above 247;
  scale != 0; simulation interval >= 50 ms.
- Thread safety: short lock or per-device synchronization; no await inside lock.
- Read multiple registers as a consistent snapshot; write multiple registers atomically.
- Expose change events/queues suitable for UI coalescing.

Step 0.4 — PDU engine
Implement:
- PduDispatcher / function handler registry.
- FC01, FC02, FC03, FC04, FC05, FC06, FC0F, FC10.
- Exception 01, 02, 03, 04.
- CRC16 (RTU) and LRC (ASCII) utilities.
- MBAP encode/decode helpers (header parse, transaction ID echo, length validation).
- Counters: bus messages, communication errors, exceptions, server messages,
  no-response, NAK, busy, overrun.
- Unit routing policy: Strict, IgnoreUnitId, Map.
- Broadcast behavior: serial unit 0 executes writes and does not respond;
  TCP unit 0 is not broadcast.
- Validate exact quantity limits:
  FC01/02 1..2000; FC03/04 1..125; FC0F 1..1968; FC10 1..123.
- Validate byte counts and address overflow. FC05 accepts only 0x0000/0xFF00.
- Bad CRC/LRC: silent drop, no exception.
- Malformed/truncated PDU: return a valid exception, never crash.

Step 0.5 — Conformance tests
Create DBI.ModbusSlave.Tests/Conformance with at minimum:
- One happy-path golden vector per P0 FC.
- Quantity boundary and address boundary tests.
- FC05 invalid value test.
- Exception 01/02/03 tests.
- CRC16 and LRC known vectors.
- MBAP encode/decode tests (protocol ID, length, transaction ID).
- Broadcast unit 0 serial test.
- Fuzz-style test: random PDU bytes never throw; result is a response or exception.
- Multi-device isolation test: writing unit 1 must not change unit 2.
- Snapshot/transaction test.
All tests must pass with `dotnet test`.

Step 0.6 — Publish + installer skeleton
- Add build/build-installer.ps1:
  parameters Version, Configuration (Debug/Release), Runtime (win-x64),
  SkipTests, SkipInstaller.
  Read version from Directory.Build.props if not supplied; validate semver.
  Run tests unless SkipTests.
  Publish App self-contained to artifacts/publish/<runtime>/app.
  Publish Cli to artifacts/publish/<runtime>/cli (can be best-effort in Phase 0).
  If not SkipInstaller, locate ISCC.exe (Inno Setup 6/7, Program Files,
  LocalAppData) and build installer/DBI.ModbusSlave.iss.
  Output artifacts/installer/DBI-ModbusSlave-Setup-<version>.exe.
  If ISCC is missing and SkipInstaller is not set, fail with a clear message.
- Add installer/DBI.ModbusSlave.iss:
  new AppId GUID (do not reuse the poll GUID), AppName "DBI Modbus Slave",
  publisher DBI, website https://dbivn.com/, DefaultDirName
  "{autopf}\DBI Modbus Slave", x64, admin, modern wizard,
  SetupIconFile from App.ico, Start Menu + optional desktop shortcut,
  uninstall icon, App Paths entry for DBI.ModbusSlave.App.exe.
  Do not install the poll app.
- Add artifacts/ to .gitignore if not present.
- Verify at least:
  powershell -ExecutionPolicy Bypass -File build/build-installer.ps1 -SkipInstaller
  and, if Inno Setup is installed, the full build.

PHASE 0 GATE
Do not proceed until all are true:
- dotnet build succeeds for the solution.
- dotnet test succeeds.
- Core builds on Linux (verify by inspecting references; CI can be added later).
- Golden vectors pass.
- App starts, shows footer version, About dialog works, icon is set.
- Installer script works with -SkipInstaller.
- No reference to the poll repo.
- Git working tree contains only intended files.
Commit:
  chore: scaffold DBI Modbus Slave solution and shared build metadata
  feat(core): add per-device data model and Modbus PDU engine
  test(core): add protocol conformance vectors
  feat(app): add branded shell, about dialog and dialog layout
  build: add self-contained publish and Inno Setup installer

============================================================
PHASE 1 — MVP TRANSPORT + UI + WORKSPACE
============================================================

Only start after the Phase 0 gate passes.

Step 1.1 — TCP server
- Implement TCP listener with MBAP framing, transaction ID echo, protocol ID 0,
  length 2..254, PDU <= 253, partial-read reassembly, multiple clients,
  max clients, per-connection response ordering, disconnect handling.
- StartResult with success/error code/message/exception.
- StateChanged event: Starting/Running/Stopping/Stopped/Faulted.
- Start failure must be surfaced to the UI exactly once (MessageBox + Faulted status).
- Add tests: port in use, client disconnect, pipelined requests, large/split frame.

Step 1.2 — Serial RTU and ASCII
- RTU: COM settings, unit+PDU+CRC, t1.5/t3.5 handling, RTS toggle,
  echo removal, unit filtering, broadcast unit 0.
- ASCII: ':' + hex + LRC + CRLF, inter-character timeout, silent on bad LRC.
- Add tests with a fake stream/port abstraction; com0com integration test if available.
- Do not block the UI thread.

Step 1.3 — MVP UI
- Device tree + add/edit/duplicate/delete/enable device.
- Device manager / slave definition dialog.
- MDI data windows with grid: address, name, value, signed, hex, type, access.
- Direct edit with validation; do not refresh the cell being edited.
- Start/Stop with transport selection and connection dialog.
- Traffic tab with ring buffer and pause/clear/copy/save.
- Status bar: state, clients, request rate, exception rate, version link.
- Recent profiles: max 10, dedupe by stable ID or endpoint fingerprint,
  corrupt file ignored, save failures surfaced in status bar.
- Use DialogLayout for all multi-field dialogs; test 1024x768 and 200% DPI.

Step 1.4 — Workspace and CSV
- Workspace .dbislave JSON with atomic save and backup.
- Device profile JSON load/save with validation errors including JSON path.
- Register map CSV import/export with UTF-8 and invariant culture.
- Import .mbs best-effort with a clear warning about unsupported parts.

Step 1.5 — Integration tests
- Start TCP server in-process and use the DBI Modbus Poll master or a raw
  TCP client to read/write all four areas.
- Verify multi-device isolation.
- Verify exception 02/03.
- Verify broadcast serial behavior with fake transport.
- Verify start failure, state events, recent profile dedupe.
- Add a small load smoke test: 10 devices, 10 clients, 10 seconds.

PHASE 1 GATE
- dotnet build/test clean.
- J1, J2, J3 journeys from requirements-detailed.md pass.
- 100 devices can be configured; data isolation verified.
- UI remains responsive during traffic.
- Installer builds (or SkipInstaller is explicitly reported).
- No unhandled exceptions in logs.
Commit at each step with a focused message.

============================================================
CHECKPOINT AND REPORT PROTOCOL
============================================================
After Phase 0 and after Phase 1, stop and report. Do not start Phase 2.
If a gate fails, fix it before continuing. If a protocol or product decision
is ambiguous, stop and ask rather than guessing.

Final report must include:
1. What was implemented, mapped to requirement IDs (FR-*, AR-*).
2. Files/projects created.
3. Exact commands run and their results:
   dotnet build
   dotnet test
   build/build-installer.ps1 -SkipInstaller
   installer build if available
4. Test count and pass/fail.
5. Any skipped items with reasons.
6. Open questions/risks.
7. Confirmation that dbi-modbus-poll was not modified.
8. Next recommended step.

============================================================
DO NOT
============================================================
- Do not start Phase 2 (UDP, IPv6, extended FCs, chart, COM, CLI full, TLS).
- Do not add a shared store for all devices.
- Do not copy poll source files into project references.
- Do not hardcode version numbers.
- Do not use Thread.Sleep in request handlers for delay (use async delay).
- Do not log full config or secrets.
- Do not commit build artifacts.
- Do not claim success without command output.
```

---

## Ghi chú cho người giao việc

- Prompt trên cố tình dừng ở **Phase 1** để tránh agent làm lan sang P2 khi nền chưa chắc.
- Nếu muốn agent chỉ làm Phase 0, thêm dòng: `Stop after the Phase 0 gate; do not start Phase 1.`
- Nếu muốn agent làm luôn Phase 2, tạo prompt riêng dựa trên mục 11 của `requirements-detailed.md`; không nới scope trong cùng một lần chạy.
- Trước khi giao, kiểm tra máy có .NET 8 SDK và Inno Setup 6/7. Nếu không có Inno Setup, agent vẫn phải chạy được với `-SkipInstaller`.
