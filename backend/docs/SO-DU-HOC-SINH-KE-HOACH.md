# Số dư riêng của từng học sinh: kế hoạch

Trạng thái: **đã chốt nghiệp vụ 30/12/2026; Đợt 1–4 đã viết code (30/12), Đợt 5 dừng lại chờ đo trên sandbox SePay**. Module `Finance`. Liên quan: `HOC-PHI.md` (H7, H11, H12, H18–H21), `THANH-TOAN-QR-KE-HOACH.md`.

## 1. Quyết định đã chốt

| # | Câu hỏi | Chốt |
|---|---|---|
| S1 | Số dư và nợ | **Tách riêng.** Số dư là tiền đã nộp chưa dùng, **không bao giờ âm**. Nợ vẫn theo từng kỳ, có hạn |
| S2 | Trừ tiền | **Tự trừ, khoản cũ nhất trước.** Tiền theo mã QR của khoản nào thì trả khoản đó trước. Mỗi lần trừ là một dòng lịch sử |
| S3 | Nạp trước | **Có**, số tiền tuỳ ý, mã QR nạp riêng, kể cả khi không nợ |
| S4 | Hoàn tiền | **Có**: tạo yêu cầu thì giữ tiền, duyệt, trung tâm tự chuyển, đối chiếu với giao dịch tiền ra trên SePay rồi mới trừ hẳn |
| S5 | Quyền hoàn tiền | Học sinh, nhân viên, quản lý **tạo**. Chỉ **Chủ duyệt** và xác nhận đã trả |
| S6 | Huỷ biên lai đã dùng | Khoản đã trả **trở lại thành nợ**, lịch sử ghi dòng đảo. Tiền **đang giữ hoặc đã hoàn** thì không cho huỷ |
| S7 | Anh chị em | **Không chuyển** số dư giữa hai em. Nhầm thì huỷ biên lai và ghi lại; tiền chuyển khoản thì gán lại từ hàng chờ |
| S8 | Cộng trừ tay | **Không có.** Số dư chỉ đổi khi có tiền vào, trừ học phí, giảm học phí, hoàn tiền |

**Mặc định tôi đề xuất, báo lại nếu muốn đổi:**

| # | Nội dung | Mặc định |
|---|---|---|
| M1 | Phạm vi | Mỗi em một số dư **ở mỗi trung tâm**. Tiền nằm ở tài khoản của từng trung tâm nên không dùng chung |
| M2 | Mức nạp mỗi lần | 10.000đ – 20.000.000đ. Phụ huynh chuyển khác số trên QR thì ghi đúng số thực nhận |
| M3 | Nạp khi đang nợ | Trừ nợ trước, phần còn lại vào số dư. Màn hình nói rõ trước khi tạo mã |
| M4 | Tài khoản nhận hoàn | Mã hoá khi lưu, chỉ hiện 4 số cuối. Chủ xem đủ lúc chuyển |
| M5 | Yêu cầu hoàn chưa xử lý | Giữ tiền đến khi duyệt, từ chối hoặc rút lại. Quá 3 ngày thì nhắc Chủ, không tự nhả |
| M6 | Tên hiển thị | "**Số dư học phí**", không gọi là "ví" (mục 8) |
| M7 | Dữ liệu cũ | Mỗi em có số dư nhận một dòng "Số dư chuyển sang". Biên lai cũ giữ nguyên |
| M8 | Email | Khi nhận tiền (đã có), trừ học phí từ số dư, hoàn tiền xong hoặc bị từ chối |

## 2. Hiện có gì, thiếu gì

| Đã có, giữ nguyên | Còn thiếu |
|---|---|
| Tiền thừa thành số dư, tự trừ kỳ sau | Số dư chỉ là số **tính ra**: Σ (biên lai − phần đã phân bổ) |
| Biên lai liên tục, chỉ huỷ | Phân bổ bị **sửa đè và xoá dòng** khi giảm học phí hoặc huỷ: không xem lại được đã cộng trừ gì |
| SePay: API là nguồn duy nhất, hai lớp chống trùng, đối soát đêm | Giao dịch **tiền ra bị bỏ qua** khi kéo, nên không đối chiếu được hoàn tiền |
| Khoá theo trung tâm và học sinh, ghi sổ trong một transaction | Chưa có trạng thái **giữ tiền** |
| Mã QR theo khoản nợ | Chưa có mã QR nạp trước |

Mọi thay đổi tiền hiện đi qua vài hàm của `Receipt` (`Create`, `Allocate`, `Release`, `Void`, `MoveToStudent`), nên gắn sổ vào được mà không phải viết lại cách tính học phí.

## 3. Mô hình

Mỗi em có hai con số: **Dùng được** và **Đang giữ**. Cả hai đều ≥ 0.

| Loại dòng | Dùng được | Đang giữ | Khi nào |
|---|--:|--:|---|
| `Opening` Số dư chuyển sang | + | | Lúc nâng cấp |
| `Deposit` Nhận tiền | + | | Mọi biên lai: tiền mặt, tự động, gán tay |
| `Charge` Trừ học phí | − | | Phân bổ vào một kỳ |
| `ChargeBack` Trả lại từ học phí | + | | Giảm buổi nghỉ (H18), nghỉ giữa kỳ (H20), hoặc bước đầu khi huỷ biên lai |
| `DepositVoid` Huỷ biên lai | − | | Bước sau của huỷ biên lai |
| `RefundHold` Giữ để hoàn | − | + | Tạo yêu cầu |
| `RefundRelease` Nhả | + | − | Từ chối hoặc rút yêu cầu |
| `RefundPaid` Đã hoàn | | − | Khớp giao dịch tiền ra, hoặc Chủ xác nhận |
| `MergeOut` / `MergeIn` | − / + | − / + | Gộp hai hồ sơ của cùng một em |

**Ví dụ.** Bình đóng 1.000.000đ cho kỳ 800.000đ, được giảm 100.000đ, rồi xin hoàn 300.000đ:

| Dòng | Thay đổi | Dùng được | Đang giữ |
|---|--:|--:|--:|
| Nhận tiền PT-000002 | +1.000.000 | 1.000.000 | 0 |
| Trừ học phí Toán kỳ 1 | −800.000 | 200.000 | 0 |
| Giảm buổi nghỉ 22/12 | +100.000 | 300.000 | 0 |
| Giữ để hoàn HT-000001 | −300.000 | 0 | 300.000 |
| Đã hoàn HT-000001 | 0 | 0 | 0 |

### Bảng dữ liệu

- **`student_balances`**: `(center_id, student_id)` là khoá, `available`, `held`, `last_seq` (cũng là số chống ghi đè). CHECK cả hai số ≥ 0.
- **`balance_entries`**: `seq`, `kind`, `available_delta`, `held_delta`, số dư sau dòng này, liên kết tới biên lai / khoản thu / yêu cầu hoàn, người làm, lý do, thời điểm.
  - Unique `(center_id, student_id, seq)` và unique `(center_id, idempotency_key)`.
  - `cause`: vì sao tiền quay lại (giảm buổi, nghỉ giữa kỳ, miễn giảm, vào lại lớp, huỷ biên lai). `actor_user_id` rỗng khi hệ thống tự làm.
  - **Trigger chặn UPDATE, DELETE và TRUNCATE.** Sai thì ghi dòng đảo. Chỉ khi xoá hẳn một trung tâm thử mới mở được DELETE, trong đúng một transaction: `SELECT set_config('finance.purge_balances', 'on', true);`
- **`refund_requests`**: số `HT-000001`, số tiền, hình thức, tài khoản nhận (mã hoá), trạng thái, ai tạo / duyệt / trả, `bank_transaction_id`.
- **`refund_sources`**: tiền hoàn lấy từ biên lai nào, cũ nhất trước. Nhờ bảng này mà S6 biết biên lai nào không được huỷ.
- `payment_intents` thêm `purpose` (`Charges` / `TopUp`). `bank_transactions` thêm chiều tiền.

`receipt_allocations` giữ nguyên để trả lời "biên lai này trả kỳ nào"; `balance_entries` trả lời "đã cộng trừ gì, lúc nào".

## 4. Transaction và chống trùng

1. Mọi thao tác: **khoá → đọc lại → kiểm tra → ghi biên lai, phân bổ, dòng sổ, số dư, email → commit**. Lỗi ở đâu thì huỷ hết.
2. Một chỗ ghi sổ duy nhất: `Receipt` tự ghi nhận mỗi lần tiền của nó di chuyển, và `FinanceDbContext.SaveChanges` viết các dòng sổ cùng lúc với biên lai. Vì vậy không đường nào lưu được biên lai mà quên ghi sổ.
3. `idempotency_key` theo tác động: `{receiptId}:{phiên bản biên lai}:{loại}:{khoản thu}`; đợt 4 thêm `refund-hold:{refundId}`, `refund-paid:{refundId}`. Bấm hai lần hoặc Worker chạy lại không sinh dòng thứ hai.
4. **Không gọi SePay khi đang giữ khoá** (như hiện tại).
5. Hai người cùng tiêu một số dư: người sau chờ khoá, đọc số mới, không đủ thì báo lỗi. CHECK ≥ 0 là chốt cuối.
6. Số dư chỉ đổi qua `StudentBalance.Apply`, trả về đúng dòng sổ tương ứng; không đủ tiền thì huỷ cả thao tác.
7. Mỗi giờ Worker kiểm tra B1 và B2 cho mọi trung tâm (`BalanceAudit`). Lệch thì email cho Chủ, **không tự sửa**.

**Khi nâng cấp:** dừng API và Worker cũ trước khi chạy DbMigrator. Bản cũ không biết ghi sổ, nên tiền ghi bằng bản cũ sau lúc nâng cấp (kể cả khi quay lại bản cũ) sẽ làm số dư lệch.

**Điều phải luôn đúng:**

| # | Bất biến |
|---|---|
| B1 | Số dư = Σ các dòng sổ, cho từng em |
| B2 | Dùng được + Đang giữ = Σ phần chưa dùng của biên lai còn hiệu lực |
| B3 | Σ biên lai còn hiệu lực = Σ đã trừ học phí + Σ dùng được + Σ đang giữ + Σ đã hoàn |
| B4 | Σ giao dịch tiền vào đã ghi = Σ biên lai của chúng |
| B5 | Mỗi yêu cầu hoàn bằng chuyển khoản đã đối chiếu có đúng một giao dịch tiền ra, đúng số tiền |

## 5. Hoàn tiền

```
Đã yêu cầu (giữ tiền) ──Chủ duyệt──► Chờ chuyển ──khớp SePay / Chủ xác nhận──► Đã hoàn
        │                                 │
        └── Từ chối / Rút lại ────────────┴──► Nhả tiền về số dư
```

1. Chỉ hoàn được phần **Dùng được**. Tiền đã trừ học phí muốn hoàn thì Chủ hoặc Quản lý chuyển thành số dư trước (H20).
2. Duyệt xong, hệ thống tạo **mã QR chuyển đi** điền sẵn tài khoản phụ huynh, số tiền và nội dung `HT…`. Chủ quét bằng app ngân hàng: không gõ tay thì không sai số.
3. SePay báo tiền ra → đúng mã `HT` **và** đúng số tiền **và** đúng tài khoản trung tâm → tự chuyển "Đã hoàn", gửi email. Sai số tiền → vào hàng chờ của Chủ, không tự trừ.
4. Tiền mặt, hoặc trung tâm chưa nối SePay: Chủ xác nhận, nhập lại mật khẩu, ghi rõ "**chưa đối chiếu ngân hàng**".
5. Đang "Chờ chuyển" mà rút lại: phải xác nhận chưa chuyển. Giao dịch tiền ra đến sau vẫn được bắt và cảnh báo Chủ.
6. Giao dịch hoàn bị ngân hàng trả về là một khoản **tiền vào mới**, vào hàng chờ và gán lại cho em đó.

**Đang chạy (Đợt 4):** bước 3 và phần "giao dịch tiền ra đến sau" của bước 5 thuộc Đợt 5, **chưa có**. Hiện mọi lần hoàn đều do Chủ xác nhận bằng mật khẩu và ghi "chưa đối chiếu ngân hàng". Bước 6: tiền bị trả về vào hàng chờ tiền vào như mọi khoản khác, trung tâm tự gán lại.

Số tài khoản nhận hoàn được mã hoá bằng cùng khoá với thông tin SePay (`Payments:EncryptionKeys`), kể cả khi trung tâm chưa nối SePay. **Đổi khoá (A7) phải mã hoá lại cả `refund_requests.account_encrypted`.**

## 6. Đối soát với bên thứ ba

Giữ nguyên cách đang chạy: **chỉ dữ liệu từ API SePay mới được ghi tiền**, webhook chỉ là chuông.

| Kiểm tra mỗi đêm | Lệch thì |
|---|---|
| Tiền vào ngân hàng ↔ biên lai (đang có) | Cảnh báo Chủ |
| **Tiền ra có mã HT ↔ yêu cầu hoàn** (mới) | "Đã hoàn nhưng không thấy tiền ra" hoặc "Tiền ra nhưng yêu cầu chưa duyệt" |
| **Sổ số dư: B1–B3** (mới) | Cảnh báo Chủ, **không tự sửa** |
| **Số dư ngân hàng liền mạch** (mới): số dư trước + vào − ra = số dư sau, theo trường `accumulated` | Dấu hiệu SePay báo thiếu giao dịch |

- Tiền ra **không có** mã `HT` (lương, tiền thuê nhà…) không lưu nội dung, vì không liên quan đến học phí.
- Tiền mặt không có bên thứ ba xác nhận. Màn hình luôn tách "đã đối chiếu ngân hàng" và "ghi tay".

**Phải đo trước trên sandbox, không đạt thì dừng Đợt 5 và dùng xác nhận tay:** API có trả giao dịch tiền ra không; nội dung `HT…` có còn nguyên không; `accumulated` có giá trị thật không, trên tài khoản thật có khác không.

**Tình trạng 30/12/2026:** chưa đo được, vì cần kết nối SePay của trung tâm và một giao dịch tiền ra thử. Các kiểm tra tiền ra và `accumulated` trong bảng trên chưa có; kiểm tra tiền vào và sổ số dư đã chạy. Việc cần làm để mở lại Đợt 5: nối SePay sandbox, tạo một giao dịch tiền ra có nội dung `HT000001 HOAN HOC PHI`, rồi xem API trả về gì.

## 7. Màn hình

**Học sinh → Học phí:** thẻ "Số dư học phí" (Dùng được, Đang giữ), nút **Nạp trước** và **Xin hoàn**, danh sách **Lịch sử giao dịch**.
**Trung tâm → trang học phí của học sinh:** cùng lịch sử đó, thêm người thực hiện, lý do, mã giao dịch ngân hàng, lọc theo loại và ngày, xuất CSV.
**Trung tâm → Học phí:** tab **Hoàn tiền** (chờ duyệt, chờ chuyển, đã xong); thống kê thêm "Tổng số dư đang giữ hộ" và "Đã hoàn tháng này".

Hai bên đọc **cùng một sổ** nên luôn thấy cùng con số. Học sinh không thấy tên nhân viên và ghi chú nội bộ. Giáo viên không thấy gì.

## 8. Rủi ro cần biết

- **Pháp lý:** tiền nằm trong tài khoản trung tâm, app chỉ ghi sổ "học phí đóng trước". Không cho chuyển số dư giữa người dùng, không dùng ở trung tâm khác, không để nền tảng giữ tiền. Ví điện tử là dịch vụ phải có giấy phép, nên **hỏi luật sư trước khi thương mại hoá**, nhất là phần nạp trước và hoàn tiền.
- **Chia thu nhập:** hoàn tiền phải trừ khỏi phần "Đóng trước, chưa chia". Phần này chưa chia cho ai nên không đòi lại của giáo viên.
- **Đổi thứ tự hiển thị:** tiền đóng đúng một khoản sẽ hiện hai dòng (nhận tiền, trừ học phí). Màn hình gộp chúng thành một nhóm cho dễ đọc.

## 9. Các đợt làm

Mỗi đợt một cặp PR (BE trước, FE sau), dùng được ngay cả khi dừng ở đó.

| Đợt | Nội dung | Xong khi |
|---|---|---|
| **1. Sổ số dư** | Hai bảng, trigger, ghi sổ tự động, kiểm tra mỗi giờ, chuyển dữ liệu cũ, gộp hồ sơ | B1–B3 đúng sau mọi kịch bản học phí có sẵn; test nhiều người cùng thao tác không trừ hai lần; số nợ và số dư cũ **không đổi một đồng** |
| **2. Lịch sử hai bên** | API phân trang, màn hình trung tâm và học sinh, CSV | Hai bên khớp nhau; học sinh không đọc được của em khác |
| **3. Nạp trước** | Mã QR nạp, giới hạn mức, email trừ tiền | Nạp khi không nợ, khi đang nợ, chuyển sai số tiền, chuyển hai lần cùng mã |
| **4. Hoàn tiền** | Yêu cầu, giữ, duyệt, QR chuyển đi, xác nhận tay, chặn huỷ biên lai (S6), sửa phần chia thu nhập | Không hoàn quá số dư; kỳ mới bắt đầu không dùng được tiền đang giữ |
| **5. Đối soát tiền ra** | Đo sandbox, lưu tiền ra có mã HT, tự khớp, ba kiểm tra mới mỗi đêm | Khớp đúng, sai số tiền, đến trễ, đến hai lần, ngân hàng trả về |

**Thứ tự so với việc khác:** xong bản test 4 ngày trước rồi mới merge Đợt 1, để số trong bản test không lẫn với thay đổi mới. A6 (sao lưu) và A7 (khoá bí mật) vẫn phải xong **trước** khi có tiền thật.
