# Bài 7. Outbox và Saga

[Mục lục](README.md) · [← Bài 6](06-khoa-va-giao-dich-postgresql.md) · [Bài 8 →](08-bao-mat-webhook-va-xac-nhan-giao-dich.md) · khoảng 5 phút

## Vấn đề cần giải quyết

Ghi biên lai xong thì phải gửi email cho phụ huynh. Đặt việc nào trước cũng có lúc sai:

- **Gửi email trước, ghi sau:** ghi lỗi thì phụ huynh nhận "đã đóng tiền" trong khi sổ không có gì.
- **Ghi trước, gửi sau:** máy chết ở giữa thì sổ có, email không bao giờ đi.

Database và máy chủ email là hai hệ thống. Không có transaction nào bao được cả hai.

## Ý chính

### 1. Outbox: viết thư bỏ vào ngăn kéo của mình

**Transactional outbox** (hộp thư đi trong database):

1. Trong **cùng transaction** với việc chính, ghi thêm một dòng "cần gửi email này" vào một bảng.
2. Một chương trình khác đọc bảng đó và gửi.

Biên lai và lời hứa gửi thư giờ cùng sống cùng chết. Việc thứ hai có thể làm bằng cách hỏi bảng định kỳ (polling), hoặc đọc nhật ký của database (log tailing).

### 2. Cái giá: có thể gửi hai lần

Gửi xong mà chết trước khi đánh dấu "đã gửi" thì lần sau gửi lại. Đây là kiểu **ít nhất một lần** (at-least-once). Vì vậy bên nhận phải chịu được việc nhận trùng: lại là [bài 2](02-chong-ghi-trung.md). Outbox cũng có một điểm yếu con người: lập trình viên quên ghi vào hộp thư.

### 3. Saga: khi một việc trải qua nhiều hệ thống

**Saga** là chuỗi các bước, mỗi bước là một transaction riêng. Bước sau hỏng thì chạy **bước bù** (compensating transaction) cho các bước trước. Bước bù không quay ngược thời gian; nó là một việc mới làm triệt tiêu việc cũ, giống dòng đảo ở [bài 4](04-so-chi-them-va-dong-dao.md).

Ba loại bước:

| Loại | Nghĩa | Ví dụ hoàn tiền |
|---|---|---|
| Bù được (compensable) | Còn quay lại được | Giữ tiền |
| Điểm không quay lại (pivot) | Qua đây là phải đi tiếp | Chuyển khoản cho phụ huynh |
| Thử lại được (retryable) | Chắc chắn làm xong, có thể phải thử nhiều lần | Ghi "đã hoàn", gửi email |

Mẹo thiết kế: xếp mọi thứ có thể thất bại **trước** điểm không quay lại.

Hai cách điều phối: **choreography** (mỗi bên tự nghe sự kiện rồi làm tiếp, đơn giản khi ít bước) và **orchestration** (một nơi giữ kịch bản và ra lệnh, dễ theo dõi khi nhiều bước).

Saga không có sự cách ly: giữa chừng, người khác nhìn thấy trạng thái dở. Cần dấu hiệu "đang xử lý" để họ không đụng vào, ví dụ ngăn "Đang giữ".

## Ví dụ bằng số tiền

Hoàn 300.000đ cho Chi, nhìn như một saga nhỏ:

```mermaid
flowchart LR
    A["Giữ 300.000"] --> B["Chủ duyệt"]
    B --> C["Chủ chuyển khoản: không quay lại"]
    C --> D["Ghi đã hoàn"]
    D --> E["Email phụ huynh"]
    A -. "từ chối hoặc rút" .-> X["Bước bù: nhả 300.000"]
    B -. "rút, chắc chắn chưa chuyển" .-> X
```

Dùng được / Đang giữ: 300.000/0 → 0/300.000 → 0/0. Nếu bị từ chối: 300.000/0 → 0/300.000 → 300.000/0.

## Trong app của bạn

**Outbox: có, dùng cho email.**

- Ghi: `QueueEmailsAsync` trong [TuitionStore.cs](../../src/Modules/Finance/TutorManagement.Modules.Finance.Infrastructure/Persistence/Repositories/TuitionStore.cs) chèn vào `iam.email_outbox_messages` trong cùng transaction với tiền.
- [PaymentBooker.cs](../../src/Modules/Finance/TutorManagement.Modules.Finance.Application/Payments/PaymentBooker.cs): biên lai, phân bổ, trạng thái giao dịch và email xác nhận cùng commit. [PaymentEmails.cs](../../src/Modules/Finance/TutorManagement.Modules.Finance.Application/Payments/PaymentEmails.cs) soạn nội dung.
- Gửi: [EmailOutboxProcessor.cs](../../src/Modules/IdentityAccess/TutorManagement.Modules.IdentityAccess.Infrastructure/Email/EmailOutboxProcessor.cs) nhận việc bằng `SKIP LOCKED`, commit, gửi SMTP bên ngoài transaction, rồi lưu kết quả. Hỏng thì thử lại sau 1, 5, 15 phút, rồi mỗi giờ, cho tới giới hạn.

**"Hộp thư đến" cho tiền.** Bảng `bank_transactions` lưu giao dịch trước, ghi biên lai sau. Trạng thái `Received` nghĩa là "đã nhận, chưa làm xong", nên Worker chết giữa chừng thì vẫn biết việc nào còn dở.

**Saga: không có khung saga, và hiện chưa cần.** Hầu hết việc nằm trong một database nên một transaction là đủ. Hoàn tiền là luồng duy nhất có hình dạng saga, và người điều phối là **Chủ trung tâm** cùng máy trạng thái trong [RefundRequest.cs](../../src/Modules/Finance/TutorManagement.Modules.Finance.Domain/Tuition/RefundRequest.cs).

**Còn thiếu hoặc nên biết:**

- Email có thể gửi trùng trong tình huống ở mục 2. Mã outbox được gắn vào thư ([SmtpEmailDeliveryClient.cs](../../src/Modules/IdentityAccess/TutorManagement.Modules.IdentityAccess.Infrastructure/Email/SmtpEmailDeliveryClient.cs)) để tra cứu, nhưng hộp thư của người nhận không tự lọc trùng theo mã này. Với thư thông báo thì chấp nhận được.
- Email hết số lần thử thì không gửi nữa. Đừng coi "đã xếp hàng" là "phụ huynh đã nhận".
- Bước "Chuyển khoản" nằm ngoài hệ thống và chưa có gì xác nhận nó (Đợt 5).

## Tự kiểm tra

1. Vì sao gửi email *bên trong* transaction ghi tiền không giải quyết được vấn đề?
2. Outbox đảm bảo "đúng một lần" không?
3. Trong luồng hoàn tiền, đâu là điểm không quay lại?
4. Bước bù của "đã chuyển nhầm 300.000đ cho phụ huynh" là gì?

<details><summary>Đáp án</summary>

1. Vì thư đã gửi thì không thu hồi được khi transaction bị huỷ. Ngoài ra còn giữ khoá trong lúc chờ máy chủ email.
2. Không. Ít nhất một lần, nên có thể trùng.
3. Lúc Chủ chuyển khoản thật.
4. Không có nút nào làm được. Phải xin phụ huynh chuyển lại, và đó là một khoản **tiền vào mới**. Vì vậy các kiểm tra phải nằm trước bước chuyển.

</details>

## Nguồn gốc

- Chris Richardson: [Transactional outbox](https://microservices.io/patterns/data/transactional-outbox.html)
- Microsoft: [Saga design pattern](https://learn.microsoft.com/en-us/azure/architecture/patterns/saga)
