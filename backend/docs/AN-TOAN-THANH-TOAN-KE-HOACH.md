# An toàn thanh toán: kế hoạch theo đợt

Trạng thái: **đề xuất 31/12/2026, chờ chốt mục 2; sửa cùng ngày: bỏ Đợt 1 vì đã có sẵn**. Module `Finance`. Liên quan: `THANH-TOAN-QR-KE-HOACH.md`, `SO-DU-HOC-SINH-KE-HOACH.md`, `KE-HOACH-KIEN-TRUC-VA-VAN-HANH.md` (A6, A7, T-1 đến T-11).

Mục tiêu: mỗi đồng thật chỉ được ghi **một lần**, đúng người, và khi có gì lệch thì có người biết. Giữ nguyên cách đang chạy: webhook chỉ là chuông, chỉ dữ liệu từ API SePay mới tự ghi tiền.

## 1. Các vấn đề và đợt xử lý

| # | Vấn đề | Mức | Đợt |
|---|---|---|---|
| V1 | ~~Ghi tay "Chuyển khoản" rồi SePay ghi thêm lần nữa~~ **Đã chặn sẵn từ 10/11/2026**, xem Đợt 1 | Không còn | 1 |
| V1b | ✓ Chế độ Tự động: SePay không báo một khoản có thật thì không có cách ghi, trong khi cảnh báo lại bảo "ghi tay biên lai". Màn hình vẫn cho chọn Chuyển khoản, bấm Ghi mới báo lỗi | Nhỏ | 2 |
| V2 | ✓ Hoàn tiền đã duyệt mà quên chuyển thì không ai được nhắc, tiền bị giữ mãi | Gấp | 2 |
| V3 | ✓ Huỷ biên lai và duyệt hoàn tiền không hỏi lại mật khẩu; Chủ không được báo khi có biên lai bị huỷ | Nên làm | 2 |
| V4 | ✓ Khoản chuyển khoản bấm nhầm "Bỏ qua" thì không mở lại được | Nên làm | 2 |
| V5 | ✓ API thu tiền không bắt buộc mã chống trùng (màn hình web thì luôn gửi) | Nên làm | 2 |
| V6 | Có nhiều webhook đúng chữ ký mà không có giao dịch thật (dấu hiệu lộ khoá): chỉ thấy ở đối soát đêm | Nên làm | 3 |
| V7 | Webhook không đọc được mã: chỉ giữ nội dung bản đầu tiên; chưa giới hạn theo IP | Nhỏ | 3 |
| V8 | Chưa đặt riêng thời gian chờ khoá database; hiện chỉ có mức mặc định 30 giây của thư viện | Nên làm | 3 |
| V9 | Tiền mặt không có bước chốt quỹ | Nên làm | 4 |
| V10 | Chưa sao lưu database (A6), chưa cất khoá bí mật an toàn (A7), chưa có hướng dẫn xử lý sự cố (T-10) | Gấp trước khi chạy thật | 5 |
| V11 | Chưa thử với ngân hàng thật (T-1, T-2), chưa có điều kiện chuyển sang Tự động (T-3) | Gấp trước khi chạy thật | 6 |
| V12 | Hoàn tiền không đối chiếu được với giao dịch tiền ra | Nên làm | 6 |

## 2. Quyết định cần chốt

Nếu không có ý kiến khác thì làm theo cột "Đề xuất".

| # | Câu hỏi | Đề xuất |
|---|---|---|
| Q1, Q2 | Ghi tay khoản chuyển khoản khi SePay đang Tự động | **Bỏ**: hệ thống đã từ chối sẵn, giữ nguyên |
| Q3 | Huỷ biên lai | Vẫn cho Quản lý và Chủ, thêm **nhập lại mật khẩu**, email báo Chủ |
| Q4 | Nhắc hoàn tiền đã duyệt mà chưa chuyển | Sau 2 ngày, rồi mỗi 3 ngày, tới khi xong |
| Q5 | Chốt quỹ tiền mặt | Theo **từng người thu, mỗi ngày**. Người thu nhập số đếm được, Quản lý hoặc Chủ nhận tiền và xác nhận |
| Q6 | Quỹ lệch | Ghi lại số lệch và lý do. **Không tự sửa** biên lai |

## 3. Các đợt

### Đợt 1: Không cần làm (V1)

Bản đầu của kế hoạch ghi sai rằng nhân viên vẫn ghi tay được biên lai chuyển khoản khi SePay đang Tự động. Code đã chặn từ trước:

- `RecordPaymentAsync` từ chối với lỗi `tuition_bank_transfer_automatic`; tiền mặt vẫn ghi được. Có test trong `RealPostgresAutoBookingTests`.
- Khoản chuyển trước lúc bật Tự động (đã ghi tay lúc Chạy thử) bị bỏ qua, không ghi lại.
- Mỗi giao dịch ngân hàng chỉ có một biên lai còn hiệu lực, ép ở database.

Phần còn lại là lỗi con người: chọn "Tiền mặt" cho một khoản chuyển khoản. Hệ thống không phân biệt chắc chắn được; bước chốt quỹ (Đợt 4) sẽ làm lộ ra, vì quỹ thiếu đúng số tiền đó.

### Đợt 2: Siết các thao tác về tiền (V2–V5)

**Đã làm 31/12/2026.** Chi tiết đã chốt khi làm:

- Nhắc hoàn tiền: sau 2 ngày kể từ lúc duyệt, rồi mỗi 3 ngày. Lần nhắc trước khi duyệt không tính.
- Duyệt, xác nhận đã trả và huỷ biên lai dùng chung giới hạn 40 lần trong 15 phút mỗi người. Nhập sai nhiều lần thì bị khoá như đăng nhập sai.
- "Mở lại" chỉ cho khoản do người bấm Bỏ qua (Chủ, Quản lý). Khoản bị bỏ qua vì có trước lúc bật Tự động không mở được, vì có thể đã ghi tay.
- Backend và web phải lên **cùng lúc**: web cũ không gửi mật khẩu nên không duyệt và không huỷ được.


- Nhắc Chủ về yêu cầu hoàn đã duyệt mà chưa xác nhận chuyển.
- Hỏi lại mật khẩu khi duyệt hoàn tiền và huỷ biên lai, dùng bộ kiểm tra và giới hạn số lần thử đã có.
- Email báo Chủ khi biên lai bị huỷ: ai, số tiền, lý do.
- Nút "Đưa lại vào hàng chờ" cho khoản do người bấm Bỏ qua, có lý do và lưu lịch sử. Không áp dụng cho khoản hệ thống tự bỏ qua.
- API thu tiền bắt buộc `requestId`. Web đã gửi sẵn.
- Chế độ Tự động: form "Thu tiền" báo ngay là chuyển khoản do SePay ghi và dẫn sang tab Chuyển khoản. Sửa câu cảnh báo của đối soát cho khớp: bấm đối soát lại, liên hệ SePay, không bảo ghi tay (V1b).

### Đợt 3: Webhook và database chịu lỗi tốt hơn (V6–V8)

**Đã làm** (kèm phần bổ sung cho sổ webhook). Có migration `WebhookLedger`: phải chạy DbMigrator trước khi mở API và Worker mới.

- Đếm số lần chuông reo mà SePay không có gì mới. Vượt ngưỡng trong 1 giờ thì báo Chủ và gợi ý đổi khoá (T-4). Ngưỡng: **10 lần trong 1 giờ**, xét sau khi chuông reo 10 phút và đã có một lần lấy giao dịch thành công. Một webhook lặp quá 10 lần cũng bị đếm. Tự đóng sau 24 giờ yên. Webhook ghi là tiền ra không được đếm, vì hệ thống không lưu tiền ra để so.
- Lưu riêng từng webhook không đọc được mã, có giới hạn số lượng và thời gian giữ: 50 nội dung mỗi ngày cho mỗi kết nối, giữ 90 ngày. Webhook đọc được mã vẫn giữ mãi.
- Sổ webhook giữ thêm: chữ ký và thời điểm ký (để kiểm chứng lại), chiều tiền, mã băm nội dung. Cùng mã mà khác nội dung thì lưu thành dòng riêng, tối đa 5 mỗi ngày cho một mã. Vượt giới hạn thì chỉ tăng số lần nhận.
- Database từ chối sửa hoặc xoá dòng trong sổ webhook, chỉ cho tăng số lần nhận.
- Đối soát không còn chuyển nội dung webhook sang JSON trong database, nên một nội dung hỏng không làm lỗi cả lượt đối soát.
- Giới hạn thêm theo IP: 600 webhook mỗi phút cho một địa chỉ (`RateLimit:WebhookPermitLimitPerIp`), và 120 mỗi phút cho một địa chỉ trên một kết nối. **Không chặn theo danh sách IP của SePay** ở đợt này: SePay đổi IP thì chuông mất, tiền ghi chậm.
- Đặt thời gian chờ khoá và câu lệnh. Quá giờ thì trả lỗi "đang bận, thử lại", không ghi dở. Đo trên bản sao database trước khi chọn số. Đã chọn: API chờ khoá 10 giây, câu lệnh 25 giây, giao dịch bỏ không 60 giây; Worker 25, 28 và 300 giây (`DatabaseTimeouts`). Khi chạy toàn bộ test tích hợp trên bản sao, lần chờ lâu nhất là 0,7 giây.

### Đợt 4: Chốt quỹ tiền mặt (V9)

- Mỗi người thu có bảng trong ngày: tổng biên lai tiền mặt, số đếm được, số lệch, lý do.
- Quản lý hoặc Chủ xác nhận đã nhận tiền. Không được tự xác nhận phần mình thu, trừ khi Chủ là người thu.
- Chốt xong thì không ghi thêm hay huỷ biên lai tiền mặt của ngày đó, trừ khi mở lại có lý do.
- Chưa chốt sau 1 ngày thì nhắc.
- Giới hạn: hệ thống không biết được khoản thu mà nhân viên cố tình không ghi. Email biên lai cho phụ huynh giúp phát hiện.

### Đợt 5: Chuẩn bị vận hành (V10)

- **A6:** WAL-G sao lưu lên Backblaze B2, khôi phục về đúng thời điểm, định kỳ thử khôi phục thật.
- **A7:** file và Docker secrets, hướng dẫn thay khoá theo đúng thứ tự.
- **T-10:** hướng dẫn xử lý sự cố. Mục quan trọng nhất: khôi phục database cũ xong thì kéo lại giao dịch SePay thế nào để không thiếu, không trùng.
- Phải xong **trước khi có dữ liệu thật** trên máy chủ.

### Đợt 6: Thử tiền thật và đối chiếu hoàn tiền (V11, V12)

- Một trung tâm thử, tài khoản thật, chế độ **Chạy thử**. Kiểm tra mã tham chiếu, nội dung chuyển khoản của từng ngân hàng, thời gian từ lúc chuyển tới lúc SePay báo.
- **Điều kiện đề xuất để bật Tự động:** chạy thử ít nhất 14 ngày và 30 giao dịch, không có khoản nào hệ thống định ghi sai người, đối soát đêm không lệch, Chủ xác nhận. Có cách quay lại Chạy thử.
- Đo xem API có trả giao dịch tiền ra và giữ nội dung `HT…` không. Có thì làm đối chiếu hoàn tiền (Đợt 5 của `SO-DU-HOC-SINH-KE-HOACH.md`). Không thì giữ xác nhận tay.

## 4. Thứ tự và phụ thuộc

- Đợt 2 đến 4 làm được ngay, không cần tài khoản ngoài. Mỗi đợt là một cặp PR backend và frontend, có thể merge riêng.
- Đợt 5 cần máy chủ và tài khoản Backblaze B2. Đợt 6 cần tài khoản ngân hàng thật nối SePay và phải sau Đợt 2 và 5.
- Nếu muốn chạy thật sớm: 2 → 5 → 6, còn 3 và 4 làm sau.

## 5. Mỗi đợt coi là xong khi

1. Test trên PostgreSQL thật đạt, gồm trường hợp hai người thao tác cùng lúc.
2. Migration chạy thử trên bản sao database, tổng tiền trước và sau khớp nhau.
3. Đối soát và kiểm tra số dư không báo lệch.
4. Hướng dẫn test tay được cập nhật.
