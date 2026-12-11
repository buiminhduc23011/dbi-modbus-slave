# Human verification handoff

The following remain to be verified after implementation:

- N3: Independent Modbus master interoperability, including licensed software where available.
- N4: Real USB-RS485 hardware, timing, RTS and echo.
- N5: 100 devices, 50 clients and 1000 requests/second for one hour.
- N6: 24-hour soak.
- Install and uninstall on a clean Windows VM.
- UI on 100/150/200% DPI and 1024×768: device tree, grids, dialogs, traffic table and dialogs with many fields.
- `DBI.ModbusSlave.App.exe --smoke` starts on a machine with an interactive desktop (the automated smoke run only verifies the form can be constructed and pumped).
