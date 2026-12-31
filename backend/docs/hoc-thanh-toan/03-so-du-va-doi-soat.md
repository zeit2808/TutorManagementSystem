# Bài 3. Số dư và đối soát ở ngân hàng thật

[Mục lục](README.md) · [← Bài 2](02-chong-ghi-trung.md) · [Bài 4 →](04-so-chi-them-va-dong-dao.md) · khoảng 6 phút

## Vấn đề cần giải quyết

Cuối ngày bạn đếm két được 4.900.000đ, sổ ghi 5.000.000đ. Có ba khả năng: ghi sai, thu thiếu, hoặc có người lấy. Nếu tháng sau mới đếm thì gần như không tìm ra nữa.

Phần mềm cũng vậy. Lỗi về tiền nguy hiểm nhất là lỗi **im lặng**: không báo đỏ, chỉ lệch vài đồng mỗi ngày.

## Ý chính

### 1. "Số dư" phải nói rõ là số dư nào

Monzo, một ngân hàng ở Anh, lấy sổ cái làm gốc và tính ra nhiều số dư khác nhau: số khách nhìn thấy khác với số dùng để tính lãi. Trước đây mỗi nhóm tự định nghĩa nên các con số không khớp nhau. Cách họ sửa: đặt **tên** cho từng định nghĩa và để ở **một chỗ**.

Thời gian cũng có hai loại: lúc *sự việc xảy ra* và lúc *hệ thống ghi nhận*. Tiền vào lúc 23:59, ghi lúc 00:01 thì thuộc ngày nào? Cần chốt một quy ước.

### 2. Hai loại kiểm tra khác nhau

| | Kiểm tra tính hợp lý (coherence check) | Đối soát (reconciliation) |
|---|---|---|
| So cái gì | Các phần **trong hệ thống mình** với nhau | Hệ thống mình với **bên ngoài** |
| Bắt được | Trạng thái vô lý, bug âm thầm | Thiếu, thừa hoặc sai so với thực tế |
| Nhịp | Nhanh, thường xuyên | Chậm hơn, thường theo ngày |

Phải có cả hai. Sổ tự khớp với chính nó vẫn có thể cùng sai so với ngân hàng.

Mỗi chỗ lệch (**break**) cần có người nhận xử lý và ghi lại bằng chứng. Hệ thống tự sửa cho khớp là che mất lỗi.

### 3. Ba câu hỏi của Stripe

Stripe theo dõi dòng tiền bằng ba góc nhìn, có thể hiểu thành ba câu hỏi:

- **Clearing:** các ngăn trung gian đã về 0 chưa? Hãy hình dung nước chảy qua ống: vào bao nhiêu phải ra bấy nhiêu, còn đọng nghĩa là có khúc bị kẹt.
- **Timeliness:** dữ liệu có đến đúng hạn không?
- **Completeness:** đã nhận đủ từ mọi nguồn chưa?

## Ví dụ bằng số tiền

Trong đêm, SePay báo 3 giao dịch tiền vào, tổng 2.400.000đ:

| Giao dịch | Số tiền | Trong app |
|---|--:|---|
| A | 800.000 | Đã ghi, biên lai 800.000 |
| B | 1.000.000 | Đã ghi, biên lai 1.000.000 |
| C | 600.000 | "Chưa rõ của ai" |

- Mọi đồng đều có chỗ: 2.400.000 = đã ghi 1.800.000 + đang chờ 600.000 + lỗi 0 + bỏ qua 0. ✔
- Đã ghi khớp biên lai: 1.800.000 = 1.800.000. ✔

Khoản C **không phải lỗi đối soát**: nó đang chờ người và ai cũng thấy. Nếu app chỉ biết A và B thì mới là lệch: SePay có mà mình không có.

## Trong app của bạn

```mermaid
flowchart TD
    S["API SePay"] -->|"chuông, và 5 phút một lần"| T["bank_transactions"]
    T --> R["Biên lai"]
    R --> L["Sổ số dư"]
    N["02:00 hằng đêm"] -.->|"quét lại 3 ngày, so SePay với app"| T
    N -.->|"so giao dịch với biên lai"| R
    H["Mỗi giờ"] -.->|"so số dư, lịch sử, biên lai"| L
    N --> C["Cảnh báo Chủ, không tự sửa"]
    H --> C
```

- **Kiểm tra hợp lý, mỗi giờ.** `BalanceAudit` trong [PaymentOperations.cs](../../src/Modules/Finance/TutorManagement.Modules.Finance.Application/Payments/PaymentOperations.cs), đặt lịch ở [ScheduledJobs.cs](../../src/Hosts/TutorManagement.Worker/ScheduledJobs.cs) và `Program.cs` của Worker. Câu SQL `CheckBalancesAsync` trong [PaymentOpsStore.cs](../../src/Modules/Finance/TutorManagement.Modules.Finance.Infrastructure/Persistence/Repositories/PaymentOpsStore.cs) so ba nguồn: số dư lưu sẵn, tổng lịch sử, phần tiền chưa dùng trên biên lai. Nó nằm trong **một câu lệnh** để cả ba được nhìn ở cùng một thời điểm.
- **Đối soát, 02:00 mỗi đêm.** `PaymentReconciler` trong [PaymentOperations.cs](../../src/Modules/Finance/TutorManagement.Modules.Finance.Application/Payments/PaymentOperations.cs) đọc lại 3 ngày từ SePay, rồi kiểm tra toàn bộ giao dịch và biên lai đã lưu. SePay không gọi được thì phần kiểm tra nội bộ vẫn chạy.
- **Đẳng thức tổng:** `TotalsAsync` cho đúng phép tính trong ví dụ trên.
- **Theo dõi đúng hạn:** `PaymentMonitor` báo khi mất kết nối SePay quá 1 giờ, hoặc giao dịch chờ ghi quá 10 phút. Email tổng hợp gửi từ 07:00.
- **Hai số dư có tên rõ ràng:** "Dùng được" và "Đang giữ".

**Còn thiếu:**

- **Tiền ra chưa được đối soát.** App chỉ lưu giao dịch tiền vào. Hoàn tiền dựa vào lời xác nhận của Chủ, nên bấm "đã hoàn" mà chưa chuyển thì máy không biết. Đây là Đợt 5 trong [kế hoạch số dư](../SO-DU-HOC-SINH-KE-HOACH.md), đang dừng chờ đo trên sandbox.
- **Chưa so với số dư cuối của ngân hàng.** Nếu chính SePay báo thiếu một giao dịch, app và SePay vẫn "khớp" nhau. Kiểm tra số dư liền mạch cũng nằm ở Đợt 5.
- **Tiền mặt** không có bên thứ ba xác nhận; phải đếm két.
- Chưa chạy với tài khoản SePay thật.

## Tự kiểm tra

1. Số dư lưu sẵn khớp với lịch sử. Vậy đã chắc đúng với ngân hàng chưa?
2. Vì sao app chỉ cảnh báo mà không tự sửa số dư lệch?
3. SePay báo 5.000.000đ, app có: đã ghi 4.200.000đ, chờ 500.000đ, bỏ qua 200.000đ, lỗi 0. Có lệch không?
4. Chủ bấm "Đã hoàn 300.000đ" nhưng quên chuyển. Kiểm tra nào hiện tại phát hiện ra?

<details><summary>Đáp án</summary>

1. Chưa. Đó mới là kiểm tra trong nhà. Cần đối soát với bên ngoài.
2. Vì lệch nghĩa là có bug hoặc có ai sửa ngoài app. Tự sửa thì mất dấu nguyên nhân và có thể sửa sai hướng.
3. Có. 4.200.000 + 500.000 + 200.000 = 4.900.000, thiếu 100.000đ.
4. Không có kiểm tra nào. Phụ huynh nhận được email "đã hoàn" và có thể báo lại. Đợt 5 sẽ lấp chỗ này.

</details>

## Nguồn gốc

- Monzo: [How we calculate balances](https://monzo.com/blog/2022/02/18/how-we-calculate-balances), [Processing payments safely at scale](https://monzo.com/blog/2022/02/08/processing-payments-safely-at-scale)
- Stripe: [Ledger: Stripe's system for tracking and validating money movement](https://stripe.dev/blog/ledger-stripe-system-for-tracking-and-validating-money-movement)
