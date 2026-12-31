# Bài 8. Bảo mật webhook và xác nhận giao dịch

[Mục lục](README.md) · [← Bài 7](07-outbox-va-saga.md) · [Bài 9 →](09-chuan-va-quy-dinh-nen-biet.md) · khoảng 6 phút

## Vấn đề cần giải quyết

Hai câu hỏi khác nhau, dễ bị trộn làm một:

1. Có tin nhắn gửi tới: "An vừa chuyển 800.000đ". **Tin này có thật từ SePay không?**
2. Có người đang đăng nhập bấm "Đã hoàn 300.000đ". **Có đúng là Chủ, và Chủ có biết mình đang đồng ý điều gì không?**

## Ý chính

### Phần A. Webhook

**Webhook** là việc hệ thống khác tự gọi vào địa chỉ của mình khi có sự kiện. Địa chỉ đó công khai, nên ai cũng gọi được.

1. **Chữ ký HMAC.** Hai bên giữ chung một khoá bí mật. SePay tính một mã từ khoá và nội dung, mình tính lại và so. Không có khoá thì không tạo được mã đúng; sửa một ký tự thì mã đổi.
2. **Ký trên đúng từng byte nhận được.** Đọc JSON rồi viết lại có thể đổi dấu cách, làm chữ ký sai.
3. **Chống phát lại** (replay). Kẻ xấu chép nguyên một tin thật và gửi lại. SePay ký cả thời điểm gửi, và khuyên từ chối tin lệch quá 5 phút. Trong 5 phút đó, chống trùng lo phần còn lại.
4. **So sánh trong thời gian cố định.** So từng ký tự rồi dừng ở chỗ sai đầu tiên sẽ để lộ qua thời gian là đúng được mấy ký tự.
5. **Tin nhắn có thể mất.** Máy mình tắt lâu thì webhook không gửi lại mãi. Phải có đường chủ động đi hỏi.

### Phần B. Xác nhận giao dịch

**Đăng nhập** trả lời "bạn là ai". **Xác nhận giao dịch** (transaction authorization) trả lời "bạn có đồng ý với *đúng việc này* không". Phiên đăng nhập bị đánh cắp vẫn vượt qua câu thứ nhất.

OWASP gọi nguyên tắc trung tâm là **What You See Is What You Sign**: người dùng phải nhìn thấy số tiền và tài khoản nhận ngay tại bước xác nhận. Vài luật kéo theo:

- Mã xác nhận (ví dụ **OTP**) chỉ dùng một lần, sống ngắn, gắn với *một* giao dịch, giới hạn số lần thử.
- Đổi số tiền hoặc người nhận thì mã cũ hết giá trị.
- Kiểm tra ở máy chủ, và kiểm tra lại ngay trước khi thực hiện.
- Muốn đổi cách xác nhận thì phải xác nhận bằng cách hiện tại.

## Ví dụ bằng số tiền

**Webhook giả.** Kẻ xấu gửi "An chuyển 5.000.000đ" tới địa chỉ webhook.

| Lớp | Kết quả |
|---|---|
| Không có khoá bí mật | Sai chữ ký, trả 401, không lưu nội dung |
| Giả sử khoá bị lộ, chữ ký đúng | App chỉ đi hỏi API SePay. SePay không có giao dịch nào, nên **0đ** được ghi |

**OTP không gắn với giao dịch.** Màn hình hiện "chuyển 300.000đ cho ****1234", mã độc đổi yêu cầu thành 30.000.000đ cho tài khoản khác. Tin nhắn chỉ ghi "Mã của bạn là 482913" thì người dùng nhập ngay. Tin nhắn ghi rõ "chuyển 30.000.000đ tới ****9999" thì họ có cơ hội dừng lại.

## Trong app của bạn

```mermaid
sequenceDiagram
    participant S as SePay
    participant A as API
    participant W as Worker
    participant D as Database
    S->>A: Chuông, kèm chữ ký và thời điểm
    A->>A: Kiểm tra lệch giờ và chữ ký
    A->>D: Lưu chuông, đặt lịch hỏi ngay
    A-->>S: 200
    W->>S: Hỏi API: có giao dịch gì mới?
    S-->>W: Danh sách giao dịch
    W->>D: Chỉ dữ liệu này được dùng để ghi tiền
```

**Webhook: làm kỹ.**

- [SepayWebhooks.cs](../../src/Modules/Finance/TutorManagement.Modules.Finance.Application/Payments/SepayWebhooks.cs): kiểm tra lệch 300 giây, HMAC-SHA256 trên byte gốc, so bằng `FixedTimeEquals`.
- [SepayWebhookController.cs](../../src/Modules/Finance/TutorManagement.Modules.Finance.Api/Payments/SepayWebhookController.cs): giới hạn 64 KB. `Program.cs` của API giới hạn 120 lần mỗi phút cho mỗi địa chỉ webhook.
- Nội dung webhook **không bao giờ** được dùng để ghi tiền. [PaymentFetcher.cs](../../src/Modules/Finance/TutorManagement.Modules.Finance.Application/Payments/PaymentFetcher.cs) hỏi API khi có chuông, và 5 phút một lần dù không có chuông.
- Nhiều chữ ký sai trong một giờ thì cảnh báo Chủ. Đối soát đêm cũng báo nếu có chuông ký đúng mà API không có giao dịch.
- Khoá webhook và API token được mã hoá khi lưu, bằng [AesGcmSecretProtector.cs](../../src/Modules/Finance/TutorManagement.Modules.Finance.Infrastructure/Security/AesGcmSecretProtector.cs).

**Xác nhận thao tác tiền: mới ở mức nhập lại mật khẩu.** App hỏi lại mật khẩu khi:

- xác nhận đã hoàn tiền: [Refunds.cs](../../src/Modules/Finance/TutorManagement.Modules.Finance.Application/Tuition/Refunds.cs),
- đổi tài khoản nhận học phí: [FinanceSettingsWorkflow.cs](../../src/Modules/Finance/TutorManagement.Modules.Finance.Application/Tuition/FinanceSettingsWorkflow.cs),
- lưu cấu hình SePay: [PaymentProviders.cs](../../src/Modules/Finance/TutorManagement.Modules.Finance.Application/Payments/PaymentProviders.cs).

Đổi tài khoản nhận tiền còn gửi email cho mọi Chủ ([OwnerAlerts.cs](../../src/Modules/Finance/TutorManagement.Modules.Finance.Application/Payments/OwnerAlerts.cs)), để một phiên bị đánh cắp không đổi được trong im lặng. Phần kiểm tra mật khẩu ([PasswordReauthenticator.cs](../../src/Modules/IdentityAccess/TutorManagement.Modules.IdentityAccess.Application/Authentication/Reauthentication/PasswordReauthenticator.cs)) có ghi nhận lần sai và nhật ký.

**Còn thiếu:**

- **Chưa có OTP cho giao dịch.** Mã OTP trong app hiện phục vụ tài khoản (như đặt lại mật khẩu), không phải thao tác tiền. Mật khẩu chứng minh "đúng là tôi", nhưng không gắn với số tiền, và kẻ đã biết mật khẩu thì qua được.
- **Duyệt hoàn tiền** và **huỷ biên lai** không hỏi lại mật khẩu.
- Không thấy danh sách IP của SePay được phép gọi webhook trong API hay [Caddyfile](../../deploy/Caddyfile). Rủi ro thấp vì webhook không ghi tiền.
- Khoá bí mật của máy chủ còn nằm trong biến môi trường; dự án đã có kế hoạch chuyển sang Docker secrets trước khi chạy thật.

Cần nhớ: app **không tự chuyển tiền**. Lệnh chuyển thật do Chủ làm trong app ngân hàng, nên lớp xác nhận mạnh nhất hiện nằm ở ngân hàng.

## Tự kiểm tra

1. Chữ ký đúng có đủ để tin số tiền trong webhook không? App này chọn thế nào?
2. Vì sao có chữ ký rồi vẫn cần chống trùng?
3. Nhập lại mật khẩu khác OTP gắn với giao dịch ở điểm nào?
4. Máy chủ tắt từ tối tới sáng. Có mất khoản tiền nào không?

<details><summary>Đáp án</summary>

1. Nhiều hệ thống chấp nhận như vậy. App này chặt hơn: webhook chỉ là chuông, số tiền phải lấy từ API.
2. Chữ ký chứng minh tin là thật, không chứng minh tin mới. Tin thật gửi hai lần vẫn đúng chữ ký.
3. Mật khẩu dùng lại nhiều lần và không nói gì về giao dịch. OTP đúng cách dùng một lần và chỉ đúng cho một số tiền, một người nhận.
4. Theo thiết kế thì không. Worker chạy lại sẽ hỏi API từ chỗ đã đọc, và đối soát đêm quét lại 3 ngày. Điều này chưa được thử với tài khoản SePay thật.

</details>

## Nguồn gốc

- SePay: [Xác thực webhook](https://developer.sepay.vn/en/sepay-webhooks/xac-thuc), [Bảo mật webhook](https://developer.sepay.vn/en/sepay-webhooks/bao-mat)
- OWASP: [Transaction Authorization Cheat Sheet](https://cheatsheetseries.owasp.org/cheatsheets/Transaction_Authorization_Cheat_Sheet.html)
