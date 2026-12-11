# Templates

Thư mục chứa mẫu cấu hình cho DBI Modbus Slave.

| File | Mô tả |
|---|---|
| `device-profile.example.json` | Profile đầy đủ: transport, nhiều device, 4 vùng dữ liệu, value, simulation, fault |
| `register-map.example.csv` | Register map CSV mẫu cho import/export |

## Quy ước

- Địa chỉ trong JSON/CSV là **0-based** (wire address).
- `type`: `int16`, `uint16`, `int32`, `uint32`, `int64`, `uint64`, `float32`, `float64`, `bool`.
- `wordOrder`: `ABCD` (big-endian), `DCBA` (little-endian), `BADC` (big-endian byte swap), `CDAB` (little-endian byte swap).
- `access`: `readWrite`, `readOnly`, `writeOnly`.
- `area`: `coils`, `discreteInputs`, `holdingRegisters`, `inputRegisters`.
- `probability`: 0.0–1.0.
- `behavior`: `static`, `increment`, `decrement`, `random`, `ramp`, `sine`, `square`, `toggle`, `pattern`, `formula`.

## Lưu ý

- JSON chỉ là ví dụ; schema chính thức sẽ được chốt ở Phase 0.
- Không đưa dữ liệu production hoặc thông tin nhạy cảm vào template.
