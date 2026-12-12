# Protocol conformance — DBI Modbus Slave

> **Mục đích:** chuẩn tham chiếu để implement và test protocol. Mọi handler phải tuân thủ tài liệu này trước khi được coi là hoàn thành.
>
> **Nguồn:** Modbus Application Protocol V1.1b3, Modbus over Serial Line V1.02, Modbus/TCP Security (P2).
>
> **Ngày:** 11/12/2026

---

## 1. Frame format

### 1.1. Modbus TCP (MBAP)

```
Transaction ID (2) | Protocol ID (2) = 0 | Length (2) | Unit ID (1) | PDU (1..253)
```

- `Length` = số byte của Unit ID + PDU (2..254).
- ADU tối đa 260 byte.
- Transaction ID được echo nguyên vẹn.
- Protocol ID khác 0 → bỏ frame/đóng connection theo policy.
- Nhiều request trên một connection: response phải đúng thứ tự.

### 1.2. Modbus RTU

```
Unit ID (1) | PDU (1..253) | CRC16 (2, low byte trước)
```

- ADU tối đa 256 byte.
- CRC tính trên Unit ID + PDU.
- CRC sai → bỏ frame, **không** trả exception.

### 1.3. Modbus ASCII

```
':' | hex(Unit ID + PDU + LRC) | CR LF
```

- Mỗi byte mã hóa 2 ký tự hex.
- LRC = two's complement của tổng byte (bỏ carry).
- LRC sai → bỏ frame, không trả exception.
- Frame tối đa 513 ký tự.
- Timeout giữa ký tự mặc định 1 giây.

### 1.4. RTU over TCP/UDP

- RTU ADU nguyên bản trong payload TCP/UDP.
- Không có MBAP.
- Dùng cho gateway/thiết bị đặc biệt; ghi rõ trong UI là biến thể không chuẩn.

---

## 2. Function code

### 2.1. Bảng tổng hợp

| FC | Tên | Quantity | Byte count | Ghi chú |
|---|---|---|---|---|
| 01 | Read Coils | 1–2000 | `(qty+7)/8` | bit LSB-first |
| 02 | Read Discrete Inputs | 1–2000 | `(qty+7)/8` | |
| 03 | Read Holding Registers | 1–125 | `qty*2` | big-endian từng register |
| 04 | Read Input Registers | 1–125 | `qty*2` | |
| 05 | Write Single Coil | 1 | — | chỉ `0x0000`/`0xFF00` |
| 06 | Write Single Register | 1 | — | echo request |
| 08 | Diagnostics | — | — | serial line chính |
| 0B | Get Comm Event Counter | — | — | serial line |
| 0F | Write Multiple Coils | 1–1968 | `(qty+7)/8` | |
| 10 | Write Multiple Registers | 1–123 | `qty*2` | |
| 11 | Report Server ID | — | — | serial line |
| 16 | Mask Write Register | 1 | — | holding register |
| 17 | Read/Write Multiple Registers | read 1–125, write 1–121 | write `qty*2` | ghi trước, đọc sau |
| 2B/0E | Read Device Identification | — | — | MEI type 0x0E |

### 2.2. Request/response layout

**FC01/02**

```
Request:  FC | StartAddr(2) | Qty(2)
Response: FC | ByteCount(1) | CoilStatus(n)
```

**FC03/04**

```
Request:  FC | StartAddr(2) | Qty(2)
Response: FC | ByteCount(1) | RegisterValue(n*2)
```

**FC05**

```
Request:  FC | Address(2) | Value(2)
Response: echo request
```

**FC06**

```
Request:  FC | Address(2) | Value(2)
Response: echo request
```

**FC0F**

```
Request:  FC | StartAddr(2) | Qty(2) | ByteCount(1) | CoilStatus(n)
Response: FC | StartAddr(2) | Qty(2)
```

**FC10**

```
Request:  FC | StartAddr(2) | Qty(2) | ByteCount(1) | RegisterValue(n*2)
Response: FC | StartAddr(2) | Qty(2)
```

**FC16**

```
Request:  FC | Address(2) | AndMask(2) | OrMask(2)
Response: echo request
Result:   HR[addr] = (HR[addr] AND AndMask) OR (OrMask AND NOT AndMask)
```

**FC17**

```
Request:  FC | ReadAddr(2) | ReadQty(2) | WriteAddr(2) | WriteQty(2) | ByteCount(1) | WriteValues(n*2)
Response: FC | ByteCount(1) | ReadValues(n*2)
```

**FC08**

```
Request:  FC | SubFunction(2) | Data(2)
Response: echo hoặc dữ liệu theo subfunction
```

**FC0B**

```
Response: FC | Status(2) | EventCount(2)
```

**FC11**

```
Response: FC | ByteCount(1) | ServerId(1) | RunIndicator(1) | AdditionalData(n)
```

**FC2B/0E**

```
Request:  FC=2B | MEI=0E | ReadDeviceIdCode(1) | ObjectId(1)
Response: FC=2B | MEI=0E | ReadDeviceIdCode(1) | ConformityLevel(1) |
          MoreFollows(1) | NextObjectId(1) | NumberOfObjects(1) |
          [ObjectId(1) | Length(1) | Value(n)]...
```

---

## 3. Exception

### 3.1. Format

```
FC | 0x80 | ExceptionCode
```

Không kèm dữ liệu. Ví dụ FC03 lỗi địa chỉ: `83 02`.

### 3.2. Bảng mã

| Code | Tên | Tình huống |
|---|---|---|
| 01 | Illegal Function | FC không hỗ trợ |
| 02 | Illegal Data Address | Địa chỉ ngoài vùng/không tồn tại |
| 03 | Illegal Data Value | Quantity/byte count/value sai |
| 04 | Server Device Failure | Lỗi nội bộ hoặc policy |
| 05 | Acknowledge | Đã nhận, xử lý lâu |
| 06 | Server Device Busy | Đang bận |
| 07 | Negative Acknowledge | Từ chối thực thi |
| 08 | Memory Parity Error | Lỗi bộ nhớ |
| 0A | Gateway Path Unavailable | Gateway không có route |
| 0B | Gateway Target Failed | Thiết bị đích không phản hồi |

### 3.3. Quy tắc

- Validate độ dài PDU trước khi đọc byte.
- FC không hỗ trợ → 01.
- Địa chỉ ngoài block → 02.
- Quantity/byte count/value sai → 03.
- Lỗi nội bộ bất ngờ → 04; không để exception .NET thoát ra ngoài.
- CRC/LRC sai → không trả exception.
- Unit không khớp trên serial → không trả lời.

---

## 4. Địa chỉ và unit ID

### 4.1. Địa chỉ

- Wire address: 0-based, 0–65535.
- Hiển thị PLC: 1-based; 4x = holding, 3x = input, 1x = discrete, 0x = coil.
- 5 digit: 40001–49999. 6 digit: 400001–465536.
- Khi master gửi địa chỉ, luôn dùng wire address; UI có thể hiển thị base 1.
- Kiểm tra `address + quantity <= blockEnd` và không overflow `ushort`.

### 4.2. Unit ID

| Ngữ cảnh | Hành vi |
|---|---|
| Serial, unit khớp device | Xử lý bình thường |
| Serial, unit 0, FC ghi | Thực thi, không response |
| Serial, unit 0, FC đọc | Không response |
| Serial, unit không khớp | Im lặng |
| TCP, `strict` | Unit không khớp → exception/ignore theo policy |
| TCP, `ignoreUnitId` | Mọi unit vào device mặc định |
| TCP, `map` | Map unit → device; không có map → exception/ignore |

> Modbus TCP không định nghĩa broadcast. Không tự động coi unit 0 là broadcast trên TCP.

---

## 5. Serial timing

### 5.1. RTU

- `t1.5` = 1.5 character time, `t3.5` = 3.5 character time.
- Character time (11 bit: start + 8 data + parity + stop):
  - 9600 baud: ~1.146 ms → t1.5 ~1.72 ms, t3.5 ~4.01 ms.
  - 19200 baud: ~0.573 ms → t1.5 ~0.86 ms, t3.5 ~2.01 ms.
- Baud > 19200: dùng giá trị cố định t1.5 = 750 µs, t3.5 = 1.750 ms (theo khuyến nghị spec).
- Không dùng `ReadTimeout` của SerialPort làm timer chính; cần bộ đệm và timer riêng.

### 5.2. ASCII

- Timeout giữa ký tự: 1 giây (cấu hình được).
- Frame bắt đầu bằng `:`; kết thúc CRLF.
- Không dùng LRC để quyết định gửi exception; LRC sai thì bỏ frame.

### 5.3. RS485

- RTS toggle nếu converter không tự động.
- Echo removal: bỏ các byte echo của chính mình trước khi parse.
- Không bật RTS quá sớm/quá muộn; test với USB-RS485 thật.

---

## 6. TCP behavior

- Protocol ID = 0; nếu khác → discard.
- Transaction ID echo.
- Length = 2..254; nếu sai → discard/close.
- Hỗ trợ nhiều request liên tiếp; response đúng thứ tự trên từng connection.
- Client chậm không được block accept loop hoặc client khác.
- Max clients cấu hình; từ chối connection mới khi vượt.
- Idle timeout và keepalive tùy chọn.
- Unit ID không có ý nghĩa broadcast.
- TLS (P2): MBAPS, port mặc định 802, X.509, role-based access.

---

## 7. FC2B/0E — Read Device Identification

### 7.1. Object

| ID | Tên | Mức |
|---|---|---|
| 00 | VendorName | Basic (bắt buộc) |
| 01 | ProductCode | Basic (bắt buộc) |
| 02 | MajorMinorRevision | Basic (bắt buộc) |
| 03 | VendorUrl | Regular |
| 04 | ProductName | Regular |
| 05 | ModelName | Regular |
| 06 | UserApplicationName | Regular |

### 7.2. Read Device ID code

| Code | Ý nghĩa |
|---|---|
| 01 | Basic |
| 02 | Regular |
| 03 | Extended |
| 04 | Specific (Object ID chỉ định) |

### 7.3. Conformity level

- `0x01` Basic, `0x02` Regular, `0x03` Extended.
- Bit 7 = 1 nếu hỗ trợ individual access (ví dụ `0x81`, `0x83`).

### 7.4. More follows

- `0xFF` nếu còn object tiếp theo.
- `0x00` nếu hết.
- `NextObjectId` là object ID kế tiếp (hoặc 0x00 nếu hết).

---

## 8. FC08 — Diagnostics subfunction

| Sub | Tên | Ghi chú |
|---|---|---|
| 00 | Return Query Data | Echo data |
| 01 | Restart Communications Option | Clear counters, restart |
| 02 | Return Diagnostic Register | Trả thanh ghi chẩn đoán |
| 03 | Change ASCII Input Delimiter | Đổi delimiter |
| 04 | Force Listen Only Mode | Nhận, không trả lời |
| 0A | Clear Counters and Diagnostic Register | Reset counter |
| 0B | Return Bus Message Count | |
| 0C | Return Bus Communication Error Count | |
| 0D | Return Bus Exception Error Count | |
| 0E | Return Server Message Count | |
| 0F | Return Server No Response Count | |
| 10 | Return Server NAK Count | |
| 11 | Return Server Busy Count | |
| 12 | Return Bus Character Overrun Count | |
| 14 | Clear Overrun Counter and Flag | |

---

## 9. Counters

| Counter | Tăng khi |
|---|---|
| Bus message | Mỗi frame nhận được |
| Bus comm error | CRC/LRC sai, frame lỗi |
| Bus exception error | Trả exception |
| Server message | Request hợp lệ xử lý cho device |
| Server no response | Request bị bỏ qua (unit mismatch, listen-only, drop) |
| Server NAK | Trả exception 07 |
| Server busy | Trả exception 06 |
| Overrun | UART overrun/character loss |

---

## 10. Negative test matrix

| # | Input | Kỳ vọng |
|---|---|---|
| 1 | FC03 quantity 0 | `83 03` |
| 2 | FC03 quantity 126 | `83 03` |
| 3 | FC01 quantity 2001 | `81 03` |
| 4 | FC0F byte count sai | `8F 03` |
| 5 | FC10 byte count lẻ | `90 03` |
| 6 | FC05 value `0x1234` | `85 03` |
| 7 | FC03 address `0xFFFF`, qty 2 | `83 02` |
| 8 | FC55 không hỗ trợ | `D5 01` |
| 9 | PDU rỗng | `80 01` |
| 10 | PDU quá ngắn cho FC | Exception 03/01 theo policy |
| 11 | TCP protocol ID khác 0 | Discard/close |
| 12 | TCP length sai | Discard/close |
| 13 | RTU CRC sai | Không response |
| 14 | ASCII LRC sai | Không response |
| 15 | Serial unit không khớp | Không response |
| 16 | Serial broadcast read | Không response |
| 17 | FC17 write quantity 122 | `97 03` |
| 18 | FC2B MEI khác 0E | `AB 01` |
| 19 | FC16 address ngoài vùng | `96 02` |
| 20 | FC11 trên TCP | Theo policy: hỗ trợ hoặc `8B 01` |

---

## 11. Checklist trước khi merge handler

- [ ] Validate độ dài PDU tối thiểu.
- [ ] Validate quantity theo bảng FC.
- [ ] Validate byte count khớp quantity.
- [ ] Validate địa chỉ theo block, không overflow.
- [ ] Response đúng layout, đúng endian.
- [ ] Exception đúng format, đúng mã.
- [ ] Không trả response cho frame CRC/LRC sai.
- [ ] Unit ID/broadcast đúng ngữ cảnh.
- [ ] Có golden vector pass.
- [ ] Có negative test cho các trường hợp trên.
- [ ] Counter được cập nhật đúng.
- [ ] Traffic record được phát đúng hướng.

FC07 returns zero status. FC08 supports 0000 and returns exception 01 for other subfunctions. FC0B reports status zero and a wrapping per-device count of completed successful functions except diagnostics/counter queries. FC11 uses the unit ID and run indicator FF. Device identification supports basic, regular, extended and individual access (83), continuation by object ID, and vendor-specific object 80 for the configured description. Text uses ASCII and at most 244 bytes per object.
