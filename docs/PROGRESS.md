# PROGRESS — DBI Modbus Slave

> **Đây là file trạng thái để agent resume.** Cập nhật sau mỗi item, không xóa item đã xong.
> Cập nhật lần cuối: 2026-12-12 (baseline sau Phase 0).
>
> **RESUME (paste vào session mới):**
> `Đọc docs/PROGRESS.md và tiếp tục từ item chưa tick đầu tiên. Không hỏi lại, không dừng giữa đường.`
>
> **Kiểm tra tiến độ:** `powershell -ExecutionPolicy Bypass -File build/agent-check.ps1`
> → exit 1 = còn việc (agent phải tiếp tục), exit 0 = DONE.

## Trạng thái hiện tại

| Mục | Giá trị |
|---|---|
| Phase 0 | DONE — solution, Core PDU, conformance tests, WinForms shell, CLI shell, installer script |
| `dotnet build` | pass (0 warnings, 0 errors) |
| `dotnet test` | 167 passed, 0 failed |
| Transport | TCP, UDP, RTU-over-TCP, RTU-over-UDP; max clients, idle timeout, port 0, partial read, per-connection ordering |
| UI | Modbus Slave-style MDI data windows (Tx/Err/ID/function status line, find/goto, alias column, format column), F8 slave definition dialog, Ctrl+E device definition, print/preview, font, PLC base 1, 6-digit addresses, address-in-cell, hide names, clean MDI workspace without docked tree/panels (device commands use the active window, picker when none), communication traffic/statistics/log in a separate MDI window, direct edit, Start/Stop, auto-start, status bar, copy/paste, listen-only, block editor, simulation/fault editors, profile/CSV/workspace I/O, connection settings with Test |
| CLI | version + run profile.json (network and serial) |
| JSON/CSV I/O | profile JSON import/export + validation đầy đủ; register map CSV import/export (UTF-8, RFC 4180, lỗi kèm dòng/cột); workspace `.dbislave` atomic + backup |
| Simulation/fault | Simulation engine and transport fault actions implemented |

## Quy ước

- `[ ]` chưa xong · `[x]` xong + test pass + docs cập nhật + đã commit · `[!]` blocked (ghi lý do + cách gỡ)
- Mỗi item chỉ được đánh `[x]` khi: code xong, test xanh, `dotnet build` sạch, parity matrix đã cập nhật, đã commit.
- Không đánh `[x]` bằng niềm tin; phải dán output lệnh vào Handoff log hoặc commit message.

## Backlog

### Phase A — MVP P0 (làm trước, đúng thứ tự)

- [x] **A0 — Baseline + bookkeeping**: chạy build/test, cập nhật `docs/modbus-slave-parity-matrix.md` đúng thực tế (P1–P12, D1–D6, B1–B5 đã có code), tạo `docs/HANDOFF.md`.
- [x] **A1 — ValueCodec decode + format**: decode 9 kiểu × 4 word order, round-trip test, format signed/hex/binary.
- [x] **A2 — Profile JSON**: model đủ field như `samples/demo-energy-meter.json` (simulation/fault), load/save round-trip, lỗi kèm JSON path.
  - [x] A2.1: JSON configuration model, sample round-trip and initial validation.
  - [x] A2.2: Complete validation for null/missing fields, value ranges/overlap and initial data; negative tests and documentation.
- [x] **A3 — TCP server + RTU-over-TCP**: MBAP, nhiều client, partial read, đúng thứ tự response/connection, max clients, idle timeout, port 0. Test bằng raw TcpClient (kèm UDP + RTU-over-UDP).
- [x] **A4 — ServerHost + stats**: state machine Starting/Running/Stopping/Stopped/Faulted, StartResult, counters, rate, traffic record.
- [x] **A5 — MVP UI**: device tree, grid 4 vùng, sửa trực tiếp, Start/Stop, status bar, traffic tab ring buffer (pause/clear/copy/save), statistics, profile I/O, device manager, connection settings.
- [x] **A6 — Workspace + recent**: `.dbislave` lưu profile + giá trị runtime + selection, ghi atomic + backup `.bak`, recent.json max 10 dedupe cho cả profile và workspace, file hỏng tự thử backup.
- [x] **A7 — CSV register map**: import/export UTF-8, invariant culture, lỗi kèm số dòng; thay thế value definitions của device đang chọn và validate lại theo block.
- [x] **A8 — Serial RTU + ASCII**: unit filter, CRC/LRC, t1.5/t3.5, RTS, echo removal, broadcast unit 0; test bằng fake stream, không cần phần cứng.
- [x] **A9 — Integration + interop**: test TCP in-process; script pymodbus/mbpoll nếu có, nếu không ghi rõ "skipped + lệnh chạy".

### Phase B — P1 parity (chỉ sau khi Phase A xong)

- [x] **B1 — FC P1**: 08 diagnostics, 0B, 11, 16, 17, 2B/0E — golden vector + negative test cho từng cái.
- [x] **B2 — UDP / RTU-over-UDP / IPv6**: T5, T7, T8.
- [x] **B3 — Simulation engine**: S1–S7 (increment, random có seed, ramp/sine/square, toggle, per-cell, write behavior).
- [x] **B4 — Fault engine**: F1–F9 (delay async, drop, corrupt, duplicate, disconnect after N, silent, probability, rule engine).
- [ ] **B5 — Observability**: O3–O6 (filter/pause, log file rotate, latency stats, decode chi tiết).
- [ ] **B6a — UI format/scale/address base**: U8/U9/U11 (đủ 28 format, scaling, base 1, 6 digit).
- [ ] **B6b — UI tìm/copy/paste/pause/layout**: U6, U7, U15, U16.
- [ ] **B6c — Chart/print/help**: U12, U13, U14.
- [ ] **B7 — CLI headless**: A6 (`run`, `validate`, `export-template`), config JSON, log, exit code; Docker A7.
- [ ] **B8 — Import/export `.mbs` (best-effort) + auto-save**: A2, A3, A4.

### Phase C — P2 (chỉ làm khi A + B đã DONE, timebox và báo cáo)

- [ ] TLS (T11), REST/gRPC (A8), scenario/assert (A9), record/replay (A10), formula/timeline (S8/S9), template thiết bị (D12), metrics (O7), COM (A5).

### Human-only (agent không tự verify được — ghi vào HANDOFF.md)

- [ ] N4: USB-RS485 thật, timing/RTS/echo.
- [ ] N3: Modbus Poll (cần license).
- [ ] N5: 100 device × 50 client × 1000 req/s trong 1 giờ.
- [ ] N6: soak 24h.
- [ ] Cài installer trên VM sạch (admin, shortcut, uninstall).

## Known issues (còn lại)

- Timing và RTS trên USB-RS485 thật chưa được xác nhận. PyModbus interop chỉ dùng TCP loopback.


## Next

- Các kiểm tra thủ công còn lại nằm trong docs/HANDOFF.md (USB-RS485, Modbus Poll, soak, installer và DPI).
- Lệnh kiểm tra: `dotnet build DBI.ModbusSlave.sln -c Debug`, `dotnet test DBI.ModbusSlave.sln -c Debug --no-build`, `build/agent-check.ps1`.
- Smoke UI: `src\DBI.ModbusSlave.App\bin\Debug\net8.0-windows\DBI.ModbusSlave.App.exe --smoke` (exit 0, log tại `%LOCALAPPDATA%\DBI\Modbus Slave\logs\startup.log`).

## Decisions

- Simulation keeps its own phase and sequence across master writes. P2 commit 62337f0 passed 121 tests and smoke.

- MBAP TCP/UDP routes unit 0 through the configured unit policy. An unresolved unit 0 returns gateway exception 0x0B.

<!-- Agent ghi các quyết định phát sinh trong lúc làm, mỗi dòng 1 ý. -->

- 2026-12-12: TCP unit policy mặc định Strict; unknown unit im lặng, có option ExceptionOnMiss.
- 2026-12-12: Serial adapter dùng System.IO.Ports ở App/Cli; Core chỉ giữ interface.
- 2026-12-12: RTU-over-TCP framing đọc theo FC/byte-count và CRC; frame lạ fallback quét CRC có giới hạn 256 byte.
- 2026-12-12: UI MVP dùng device tree + tab 4 vùng thay MDI; preview giới hạn 4096 address/grid để không treo UI.
- 2026-12-12: Profile lưu cấu trúc + initial value; giá trị runtime sẽ thuộc workspace (A6), không ghi vào profile.
- 2026-12-12: `--smoke` trong App dựng MainForm, chạy message loop ngắn và ghi log để kiểm tra khởi động trên CI/desktop ẩn.\n- 2026-12-12: CSV import thay thế toàn bộ `values` của device đang chọn (có xác nhận); block/area giữ nguyên, ProfileJson.Validate chặn value nằm ngoài block hoặc overlap.
- 2026-12-12: Workspace `.dbislave` chứa profile + snapshot giá trị theo block + selection; ghi temp → `File.Replace` và giữ `.bak`; load tự fallback `.bak`. Chưa auto-save/crash recovery (A2).
- 2026-12-12: `Ctrl+S` lưu workspace; lưu profile JSON dùng `Ctrl+Alt+S`; recent profiles và recent workspaces lưu riêng (`recent.json`, `recent-workspaces.json`).
- 2026-12-12: Value definitions trong profile không phụ thuộc thứ tự khai báo; validation kiểm tra overlap theo interval từng area thay vì "end" tuần tự.
- 2026-12-12: Khi fault engine chưa hoàn thiện, chỉ fault rule có `action: exception` tác động lên PDU; các action khác được giữ trong profile nhưng chưa thực thi.

## Handoff log

<!-- Agent ghi mỗi lần hết context:
- Đang ở item:
- Đã xong:
- File đang sửa dở:
- Lệnh tiếp theo:
- Test đang fail (nếu có):
-->

- 2026-12-12 baseline: 33 test pass; chưa có transport; next = A0.

- 2026-12-12 A0: commits `02e1a14`, `1f26581`; `dotnet build DBI.ModbusSlave.sln -c Debug`: 0 warnings, 0 errors; `dotnet test DBI.ModbusSlave.sln -c Debug --no-build`: 33 passed, 0 failed. Existing implementation is partial against full matrix rows. Next: A1.

- A1: Decode reverses all four word orders and applies scale/offset; IEEE 754 values convert to decimal with the precision of .NET float/double conversion (non-finite and decimal-overflow values are rejected). `dotnet build DBI.ModbusSlave.sln -c Debug`: 0 warnings, 0 errors; `dotnet test DBI.ModbusSlave.sln -c Debug --no-build`: 39 passed, 0 failed.

- A1 commit: `f5a4685`. Next: A2.

- 2026-12-12 handoff: current item A2.2. A2.1 adds profile models, preservation of extension fields, sample round-trip and path-bearing checks for duplicate units, block overlap/length, unknown area, zero scale and simulation interval. Remaining: robust null/missing-field handling, value mapping and overlap, initial value and transport/fault validation, and further negative tests before A2 can be checked. Files being edited: `src/DBI.ModbusSlave.Core/DeviceProfile.cs`, `src/DBI.ModbusSlave.Tests/ProfileJsonTests.cs`, `docs/PROGRESS.md`. Last verification: `dotnet build DBI.ModbusSlave.sln -c Debug` succeeded (0 warnings, 0 errors); `dotnet test DBI.ModbusSlave.sln -c Debug --no-build` passed 45, failed 0. No known failing command. Exact next command: `Get-Content src/DBI.ModbusSlave.Core/DeviceProfile.cs -Raw` then implement A2.2.

- 2026-12-12 A2.2: full null/range/overlap validation with JSON paths; `ProfileFactory` maps a validated profile to runtime `SlaveDevice` instances; negative tests cover null devices/areas, value mapping, block/value initial ranges, fill pattern, simulation targets, faults, transport and duplicate area. Verification: build 0/0; tests 83 passed, 0 failed. Commit `997efda`.

- 2026-12-12 A3/A4: added `RtuFramer`, `ModbusServerHost` (TCP, UDP, RTU-over-TCP, RTU-over-UDP, state machine, counters, traffic records, max clients, idle timeout, port 0); tests cover round-trip, partial/pipelined requests, unknown unit, exceptions, max clients, idle timeout, RTU framing/broadcast, UDP, invalid MBAP, port conflict recovery and stop. Commit `ce4c438`. Tests 82 pass. Next: A5 UI.

- 2026-12-12 A5: rebuilt WinForms app: demo profile auto-load (embedded sample), device tree, 4 area grids with typed value display/editing and multi-register values, paste, pause, traffic virtual grid with filter/pause/copy/CSV, statistics tab, profile open/save (JSON), recent profiles, connection settings (TCP/UDP/RTU-over-TCP/RTU-over-UDP, unit policy + map), device manager, About/footer, start-failure surfacing, `--smoke` startup check. Verification: build 0/0; tests 83 pass; `DBI.ModbusSlave.App.exe --smoke` exit 0, log shows demo profile (2 devices, 11 tree nodes) and a live TCP read reply `00420000000701030443668000`. Next: A6 workspace or A7 CSV.

- 2026-12-12 A7: added `RegisterMapCsv` (RFC 4180 quoting, invariant numbers, line/column errors) and File menu import/export for the selected device. Import replaces the device value list on a cloned profile, revalidates blocks/overlap, then restarts the server if it was running. Verification: build 0/0; tests 95 passed, 0 failed; `--smoke` exit 0 with live TCP read. Next: A6 workspace or A8 serial.

- 2026-12-12 A6: added `WorkspaceFile`/`WorkspaceDocument` (profile + block snapshots + selection), atomic temp→replace write with `.bak`, automatic backup fallback, scoped recent lists for profiles/workspaces, File menu workspace open/save (Ctrl+S / Ctrl+Shift+S) and restore of the selected device/area. Tests cover value round-trip, backup fallback, corrupt-without-backup, unknown unit/out-of-range block and unsupported schema. Verification: build 0/0; tests 100 passed, 0 failed; `--smoke` logs workspace save/load (`workspaceBytes=17152`, 2 devices) and a live TCP read. Next: A8 serial RTU/ASCII.

- 2026-12-12 bugfix pass (found during MVP review): (1) profile validation no longer rejects non-overlapping value definitions declared out of address order (also fixes unsorted CSV imports); (2) RTU framer reads FC23 requests with the correct `13 + byteCount` length; (3) Start is rejected while the server is Stopping and a stale stop can no longer zero the new listener's port; (4) profile/workspace apply validates the replacement runtime image first, so a bad workspace no longer half-applies; (5) Device Manager preserves block initial value, fill pattern and extension data when editing; (6) only `exception` fault rules affect PDUs until B4; (7) StateChanged marshals safely and the grid no longer scans every value definition per row; (8) start/settings buttons and tree selection are now state/position aware. Verification: build Debug+Release 0/0; tests 104 passed; `--smoke` exit 0 (`workspaceBytes=17152`, TCP reply `00420000000701030443668000`). Next: A8 serial RTU/ASCII.

P1.1 — New/Open/Demo/Exit hỏi lưu workspace khi có thay đổi dữ liệu, thiết bị, CSV hoặc kết nối. Cancel giữ workspace hiện tại. Smoke bỏ qua hộp thoại.
P1.1 verification: 104 tests passed, Debug/Release 0 warnings/errors, smoke exit 0. Next P1.2.

P1.2 — Profile validation reports the initial value path for non-finite float32/float64 conversions.
P1.2 verification: 105 tests passed, Debug/Release 0 warnings/errors, smoke exit 0. Next P1.3.

P1.3 — MBAP TCP/UDP routes unit 0 through the configured unit policy. An unresolved unit 0 returns gateway exception 0x0B.
P1.3 verification: 107 tests passed, Debug/Release 0 warnings/errors, smoke exit 0. Next P1.4.

P1.4 — Traffic displays Get Comm Event Counter for 0x0B and Report Server ID for 0x11.
P1.4 verification: 113 tests passed, Debug/Release 0 warnings/errors, smoke exit 0. Next P1.5.

P1.5 — The first unexpected UI exception shows the startup log location. Later exceptions are logged. Smoke mode suppresses the dialog.

P1 commits: P1.1 3a42a97 (104 tests), P1.2 fd09248 (105), P1.3 683ca2 (107), P1.4 65626c3 (113).
P1.5 verification: 113 tests passed, Debug/Release 0 warnings/errors, smoke exit 0. Next P2/B4.

P2 — Fault rules run in profile order. The first matching FC/address overlap that passes probability wins. Drop executes the request and loses its reply. Silent ignores the request, including writes. Delay uses delayMs. Corrupt flips the last response byte (CRC for RTU). Duplicate emits two replies. Disconnect sends one reply and closes TCP; UDP sends one datagram. ServerOptions.FaultSeed selects a reproducible random sequence.
P2 verification: 121 tests passed, Debug/Release 0 warnings/errors, smoke exit 0. Next P3.

P3 — Simulation runs while the host is Running, at each target’s intervalMs (minimum 50). The grid highlights simulated values and shows their interval in the tooltip. A master write remains visible until the next sample. It does not reset oscillator phase, ramp or RNG. Manual targets retain writes. Restart captures current values and resets phase and seeds.
P3 verification: 133 tests passed, Debug/Release 0 warnings/errors, smoke exit 0. Next P4.

P4 — FC07, FC08 Return Query Data, FC0B, FC11, FC16, FC17 and FC2B/0E are available on the host. FC17 validates both ranges and writes before reading under the device lock.

P3 commit 94562af, 133 tests passed, smoke exit 0.
P4 verification: 154 tests passed, Debug/Release 0 warnings/errors, smoke exit 0. Next P5.

P5 — Select RTU or ASCII in Connection Settings and set the serial port, baud, bits, parity, stop bits, RTS and local echo. CLI: dotnet run --project src/DBI.ModbusSlave.Cli -- run profile.json. Serial unit 0 broadcasts FC5/6/15/16 without a reply; other unmatched IDs are silent. Core uses ISerialLine. App and CLI open the hardware port using System.IO.Ports.

P4 commit 5f1dee8, 154 tests passed, smoke exit 0. USB-RS485 timing, physical echo and direction control remain hardware checks.
P5 verification: 156 tests passed, Debug/Release 0 warnings/errors, smoke exit 0. Next P6.

P6 — IPv6 loopback tests cover TCP and UDP. Run build/test-interop.py after a Debug build for the independent PyModbus check.

P1.5 commit 735a373 passed 113 tests and smoke. P5 commit d5ff0bc passed 156 tests and smoke. PyModbus 3.11.4 independent master passed all requested checks.
P6 verification: 158 tests passed, Debug/Release 0 warnings/errors, smoke exit 0. Next hardware/DPI checks (HANDOFF.md).
P1.1 audit verification: 163 tests passed, Debug/Release 0 warnings/errors, smoke exit 0. Next hardware/DPI checks (HANDOFF.md).

P6 commit 38966c7 passed 158 tests and smoke. Workspace review added explicit save, discard and cancel buttons, with tests for canceled/failed saves, concurrent writes and unattended mode. The smoke log samples counters after the host finishes sending.
