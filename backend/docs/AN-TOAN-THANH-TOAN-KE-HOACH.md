# An toàn thanh toán: kế hoạch theo đợt

Trạng thái: **đề xuất 31/12/2026, chờ chốt mục 2**. Module `Finance`. Liên quan: `THANH-TOAN-QR-KE-HOACH.md`, `SO-DU-HOC-SINH-KE-HOACH.md`, `KE-HOACH-KIEN-TRUC-VA-VAN-HANH.md` (A6, A7, T-1 đến T-11).

Mục tiêu: mỗi đồng thật chỉ được ghi **một lần**, đúng người, và khi có gì lệch thì có người biết. Giữ nguyên cách đang chạy: webhook chỉ là chuông, chỉ dữ liệu từ API SePay mới tự ghi tiền.

## 1. Các vấn đề và đợt xử lý

| # | Vấn đề | Mức | Đợt |
|---|---|---|---|
| V1 | Nhân viên ghi tay "Chuyển khoản", SePay lại ghi thêm một biên lai cho cùng số tiền | Gấp | 1 |
| V2 | Hoàn tiền đã duyệt mà quên chuyển thì không ai được nhắc, tiền bị giữ mãi | Gấp | 2 |
| V3 | Huỷ biên lai và duyệt hoàn tiền không hỏi lại mật khẩu; Chủ không được báo khi có biên lai bị huỷ | Nên làm | 2 |
| V4 | Khoản chuyển khoản bấm nhầm "Bỏ qua" thì không mở lại được | Nên làm | 2 |
| V5 | API thu tiền không bắt buộc mã chống trùng (màn hình web thì luôn gửi) | Nên làm | 2 |
| V6 | Có nhiều webhook đúng chữ ký mà không có giao dịch thật (dấu hiệu lộ khoá): chỉ thấy ở đối soát đêm | Nên làm | 3 |
| V7 | Webhook không đọc được mã: chỉ giữ nội dung bản đầu tiên; chưa giới hạn theo IP | Nhỏ | 3 |
| V8 | Chưa có thời gian chờ tối đa cho khoá và câu lệnh database | Nên làm | 3 |
| V9 | Tiền mặt không có bước chốt quỹ | Nên làm | 4 |
| V10 | Chưa sao lưu database (A6), chưa cất khoá bí mật an toàn (A7), chưa có hướng dẫn xử lý sự cố (T-10) | Gấp trước khi chạy thật | 5 |
| V11 | Chưa thử với ngân hàng thật (T-1, T-2), chưa có điều kiện chuyển sang Tự động (T-3) | Gấp trước khi chạy thật | 6 |
| V12 | Hoàn tiền không đối chiếu được với giao dịch tiền ra | Nên làm | 6 |

## 2. Quyết định cần chốt

Nếu không có ý kiến khác thì làm theo cột "Đề xuất".

| # | Câu hỏi | Đề xuất |
|---|---|---|
| Q1 | SePay đang Tự động mà nhân viên muốn ghi tay một khoản chuyển khoản | Chọn đúng giao dịch trong danh sách. Chưa thấy giao dịch thì chỉ **Quản lý hoặc Chủ** được ghi, kèm lý do |
| Q2 | Tiền về sau, trùng học sinh và số tiền với một biên lai ghi tay chưa ghép | **Không tự ghép, không tự ghi.** Vào hàng chờ "Có thể đã ghi tay" để người xem quyết định |
| Q3 | Huỷ biên lai | Vẫn cho Quản lý và Chủ, thêm **nhập lại mật khẩu**, email báo Chủ |
| Q4 | Nhắc hoàn tiền đã duyệt mà chưa chuyển | Sau 2 ngày, rồi mỗi 3 ngày, tới khi xong |
| Q5 | Chốt quỹ tiền mặt | Theo **từng người thu, mỗi ngày**. Người thu nhập số đếm được, Quản lý hoặc Chủ nhận tiền và xác nhận |
| Q6 | Quỹ lệch | Ghi lại số lệch và lý do. **Không tự sửa** biên lai |

## 3. Các đợt

### Đợt 1: Chặn ghi trùng chuyển khoản (V1)

- **Khi ghi tay, chế độ Tự động:** form "Thu tiền" chọn Chuyển khoản sẽ hiện các giao dịch đang chờ. Chọn một giao dịch thì dùng luồng gán đã có, nên mỗi giao dịch chỉ có một biên lai.
- **Chưa thấy giao dịch:** ghi biên lai có đánh dấu "chờ đối chiếu ngân hàng" và lý do. Máy chủ kiểm tra quyền, không chỉ ẩn nút.
- **Khi SePay báo tiền về:** trước khi tự ghi, tìm biên lai Chuyển khoản ghi tay còn hiệu lực, chưa ghép, cùng học sinh, cùng số tiền, ngày nhận lệch tối đa 3 ngày. Nếu có thì chuyển vào hàng chờ với lý do mới. Áp dụng cho cả biên lai ghi lúc còn Chạy thử.
- **Khi gán tay từ hàng chờ:** kiểm tra giống vậy và hỏi người dùng.
- **Hai lựa chọn cho người xem:** "Ghép vào biên lai PT-…" (không đổi số dư) hoặc "Là khoản khác" (ghi biên lai mới, bắt buộc lý do).
- **Đối soát đêm:** biên lai "chờ đối chiếu" quá 3 ngày không thấy tiền thì báo Chủ.
- **Database:** thêm cột đánh dấu và lý do ở `receipts`, thêm lý do xem lại mới. Việc kiểm tra nằm trong khoá sổ của trung tâm để hai bên không chạy lọt qua nhau.
- **Test bắt buộc:** ghi tay trước rồi tiền về; tiền về trước rồi ghi tay; hai việc cùng lúc; hai lần chuyển thật cùng số tiền; ghép rồi huỷ biên lai; hồ sơ học sinh đã gộp.

### Đợt 2: Siết các thao tác về tiền (V2–V5)

- Nhắc Chủ về yêu cầu hoàn đã duyệt mà chưa xác nhận chuyển.
- Hỏi lại mật khẩu khi duyệt hoàn tiền và huỷ biên lai, dùng bộ kiểm tra và giới hạn số lần thử đã có.
- Email báo Chủ khi biên lai bị huỷ: ai, số tiền, lý do.
- Nút "Đưa lại vào hàng chờ" cho khoản do người bấm Bỏ qua, có lý do và lưu lịch sử. Không áp dụng cho khoản hệ thống tự bỏ qua.
- API thu tiền bắt buộc `requestId`. Web đã gửi sẵn.

### Đợt 3: Webhook và database chịu lỗi tốt hơn (V6–V8)

- Đếm số lần chuông reo mà SePay không có gì mới. Vượt ngưỡng trong 1 giờ thì báo Chủ và gợi ý đổi khoá (T-4).
- Lưu riêng từng webhook không đọc được mã, có giới hạn số lượng và thời gian giữ.
- Giới hạn thêm theo IP. **Không chặn theo danh sách IP của SePay** ở đợt này: SePay đổi IP thì chuông mất, tiền ghi chậm.
- Đặt thời gian chờ khoá và câu lệnh. Quá giờ thì trả lỗi "đang bận, thử lại", không ghi dở. Đo trên bản sao database trước khi chọn số.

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

- Đợt 1 đến 4 làm được ngay, không cần tài khoản ngoài. Mỗi đợt là một cặp PR backend và frontend, có thể merge riêng.
- Đợt 5 cần máy chủ và tài khoản Backblaze B2. Đợt 6 cần tài khoản ngân hàng thật nối SePay và phải sau Đợt 1 và 5.
- Nếu muốn chạy thật sớm: 1 → 2 → 5 → 6, còn 3 và 4 làm sau.

## 5. Mỗi đợt coi là xong khi

1. Test trên PostgreSQL thật đạt, gồm trường hợp hai người thao tác cùng lúc.
2. Migration chạy thử trên bản sao database, tổng tiền trước và sau khớp nhau.
3. Đối soát và kiểm tra số dư không báo lệch.
4. Hướng dẫn test tay được cập nhật.
