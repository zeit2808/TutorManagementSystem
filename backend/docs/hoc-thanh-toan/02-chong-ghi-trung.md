# Bài 2. Chống ghi trùng (idempotency)

[Mục lục](README.md) · [← Bài 1](01-ke-toan-kep-va-so-cai.md) · [Bài 3 →](03-so-du-va-doi-soat.md) · khoảng 6 phút

## Vấn đề cần giải quyết

Bạn bấm "Thu 800.000đ", màn hình quay mãi rồi báo lỗi mạng. Tiền đã được ghi chưa? Bấm lại thì sợ ghi hai lần, không bấm thì sợ mất khoản thu.

Mạng có thể hỏng ở ba chỗ, và phía người bấm **không phân biệt được**:

1. Yêu cầu chưa tới máy chủ.
2. Máy chủ đang làm dở thì hỏng.
3. Máy chủ làm xong rồi, nhưng câu trả lời bị rơi trên đường về.

## Ý chính

### 1. Cùng một ý định thì gửi cùng một mã

Một thao tác là **idempotent** (làm lại nhiều lần vẫn cho kết quả như làm một lần) nếu gửi lại không gây thêm tác động. "Đặt hạn đóng là ngày 10" vốn đã như vậy. "Thu thêm 800.000đ" thì không.

Cách chữa: phía gửi tạo một **khoá chống trùng** (idempotency key), là một mã ngẫu nhiên gắn với *lần bấm đó*, và gửi lại thì dùng đúng mã cũ. Máy chủ thấy mã đã xử lý thì trả lại kết quả cũ.

Cùng mã nhưng khác nội dung (lần đầu 800.000đ, lần sau 900.000đ) là dấu hiệu lỗi ở phía gửi. Khi đó phải từ chối, không được đoán.

### 2. Để database quyết định ai đến trước

"Kiểm tra xem mã có chưa, chưa có thì ghi" là chưa đủ: hai yêu cầu đến cùng lúc đều thấy "chưa có". Phải có **ràng buộc duy nhất** (unique index) trong database, hoặc khoá, để chỉ một bên thắng.

### 3. Việc trong nhà thì dễ, việc ra ngoài mới khó

Nếu toàn bộ tác động nằm trong một database, gói tất cả vào **một transaction** là đủ. Hỏng giữa chừng thì không còn dấu vết, làm lại từ đầu.

Khi phải gọi ra ngoài (gửi email, gọi ngân hàng), database không thu hồi được việc đã làm bên ngoài. Lúc đó phải chia thành từng chặng, lưu lại đã tới chặng nào trước khi bước tiếp, để lần sau chạy tiếp từ đó. Nếu bên ngoài không hỗ trợ khoá chống trùng và ta không biết kết quả, hãy dừng lại cho người xem, đừng tự gửi lại lệnh chuyển tiền.

### 4. Thử lại cũng phải lịch sự

Thử lại liên tục khi máy chủ đang yếu sẽ đánh sập nó. Nên chờ lâu dần (**exponential backoff**) và cộng thêm một chút ngẫu nhiên (**jitter**), để một nghìn máy khách không cùng quay lại đúng một giây.

## Ví dụ bằng số tiền

An còn nợ 1.600.000đ. Nhân viên thu 800.000đ, mạng rớt lúc nhận trả lời, nên bấm lại.

| | Không có mã | Có mã `K1` |
|---|--:|--:|
| Lần 1 | ghi 800.000 | ghi 800.000, nhớ `K1` |
| Lần 2 | ghi thêm 800.000 | thấy `K1`, trả lại biên lai cũ |
| Sổ nói An đã đóng | **1.600.000** (sai) | **800.000** (đúng) |

```mermaid
sequenceDiagram
    participant N as Nhân viên
    participant A as API
    participant D as Database
    N->>A: Thu 800.000, mã K1
    A->>D: Ghi biên lai kèm K1
    D-->>A: Đã ghi
    A--xN: Trả lời bị rơi mất
    N->>A: Bấm lại, vẫn mã K1
    A->>D: K1 đã có chưa?
    D-->>A: Có, đây là biên lai cũ
    A-->>N: Trả lại biên lai cũ
```

## Trong app của bạn

App chống trùng ở nhiều lớp, mỗi lớp cho một loại lặp lại:

| Lặp lại do | Lớp chặn | Nơi xem |
|---|---|---|
| Bấm "Thu tiền" hai lần | `RequestId` do frontend tạo, unique `ux_receipts_request` | [TuitionWorkflow.cs](../../src/Modules/Finance/TutorManagement.Modules.Finance.Application/Tuition/TuitionWorkflow.cs) (`BookPaymentAsync`), [TuitionConfigurations.cs](../../src/Modules/Finance/TutorManagement.Modules.Finance.Infrastructure/Persistence/Configurations/TuitionConfigurations.cs) |
| Bấm "Xin hoàn" hai lần | `RequestId`, unique `ux_refund_requests_request` | [Refunds.cs](../../src/Modules/Finance/TutorManagement.Modules.Finance.Application/Tuition/Refunds.cs), [StudentBalanceConfigurations.cs](../../src/Modules/Finance/TutorManagement.Modules.Finance.Infrastructure/Persistence/Configurations/StudentBalanceConfigurations.cs) |
| SePay gửi lại webhook | unique `(config_id, webhook_id)`, gặp lại chỉ tăng bộ đếm | [PaymentWebhookStore.cs](../../src/Modules/Finance/TutorManagement.Modules.Finance.Infrastructure/Persistence/Repositories/PaymentWebhookStore.cs) |
| Kéo lại cùng giao dịch | mã giao dịch của SePay, cộng thêm mã tham chiếu của ngân hàng | [BankTransaction.cs](../../src/Modules/Finance/TutorManagement.Modules.Finance.Domain/Payments/BankTransaction.cs), [PaymentConfigurations.cs](../../src/Modules/Finance/TutorManagement.Modules.Finance.Infrastructure/Persistence/Configurations/PaymentConfigurations.cs) |
| Ghi biên lai lần hai cho một giao dịch | `ux_receipts_bank_transaction_live` và `ux_receipts_bank_transaction_auto` | [TuitionConfigurations.cs](../../src/Modules/Finance/TutorManagement.Modules.Finance.Infrastructure/Persistence/Configurations/TuitionConfigurations.cs) |
| Dòng sổ số dư bị ghi lại | khoá `{mã biên lai}:{phiên bản}:{loại}`, unique `ux_balance_entries_key` | [Receipt.cs](../../src/Modules/Finance/TutorManagement.Modules.Finance.Domain/Tuition/Receipt.cs) (`Move`) |

Hai điểm hay:

- Cùng `RequestId` nhưng khác học sinh hoặc khác số tiền thì app **từ chối**.
- Unique thứ hai trên biên lai tự động có nghĩa: máy chỉ được tự ghi một giao dịch **một lần duy nhất trong đời**. Người đã huỷ biên lai thì máy không tự ghi lại được.

**Còn thiếu hoặc nên biết:**

- `RequestId` khi thu tiền **không bắt buộc**. Phía gọi API mà không gửi thì mất lớp bảo vệ này.
- Khi gặp lại mã cũ, app chỉ so học sinh và số tiền, không so hình thức hay ngày nhận.
- Lịch thử lại 1/5/15/60 phút trong [PaymentBookingStore.cs](../../src/Modules/Finance/TutorManagement.Modules.Finance.Infrastructure/Persistence/Repositories/PaymentBookingStore.cs) không có phần ngẫu nhiên. Quy mô hiện tại chưa cần.
- Email có thể gửi hai lần nếu Worker chết đúng lúc đã gửi xong mà chưa kịp đánh dấu. Xem [bài 7](07-outbox-va-saga.md).

## Tự kiểm tra

1. Vì sao khoá phải do phía gửi tạo, không phải máy chủ?
2. Hai yêu cầu cùng mã đến đúng cùng lúc. Thứ gì đảm bảo chỉ một cái được ghi?
3. Hai phụ huynh cùng chuyển 800.000đ trong một phút. Dùng "số tiền + phút" làm khoá chống trùng được không?
4. Chuông SePay cùng `webhook_id` tới ba lần thì có mấy dòng trong bảng webhook?

<details><summary>Đáp án</summary>

1. Vì khi câu trả lời bị mất, chỉ phía gửi biết lần bấm sau là *cùng một ý định*. Máy chủ tự tạo mã thì mỗi lần một mã khác.
2. Ràng buộc unique trong database (hoặc khoá). Câu lệnh kiểm tra trước trong code là chưa đủ.
3. Không. Đó là hai khoản tiền thật. Khoá phải là mã định danh của giao dịch, không phải nội dung trông giống nhau.
4. Một dòng, `delivery_count` bằng 3.

</details>

## Nguồn gốc

- Stripe: [Designing robust and predictable APIs with idempotency](https://stripe.com/blog/idempotency)
- Brandur Leach: [Implementing Stripe-like Idempotency Keys in Postgres](https://brandur.org/idempotency-keys)
