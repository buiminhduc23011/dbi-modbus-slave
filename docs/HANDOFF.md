# Human verification handoff

The following remain to be verified after implementation:

- N3: Licensed Modbus Poll remains a manual check. The automated PyModbus test passed.
- N4: Real USB-RS485 hardware, timing, RTS and echo.
- N5: 100 devices, 50 clients and 1000 requests/second for one hour.
- N6: 24-hour soak.
- Install and uninstall on a clean Windows VM.
- UI on 100/150/200% DPI and 1024×768: device tree, grids, dialogs, traffic table and dialogs with many fields.
- `DBI.ModbusSlave.App.exe --smoke` starts on a machine with an interactive desktop (the automated smoke run only verifies the form can be constructed and pumped).

### Independent master verification

PyModbus 3.11.4 passed against the Debug CLI via TCP loopback: FC1/3/5/6/15/16, address exception 02, mapped unit 42 to 1, and EOF after a disconnect-rule reply. Repeat with dotnet build DBI.ModbusSlave.sln -c Debug, python -m pip install pymodbus==3.11.4, then python build/test-interop.py. Without PyModbus the script prints skipped and the installation command. It starts and terminates its own CLI on an ephemeral port. TCP and UDP IPv6 tests run in dotnet test; discovery reports the socket error if IPv6 loopback is unavailable.
