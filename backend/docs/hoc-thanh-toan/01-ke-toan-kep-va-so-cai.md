# Bài 1. Kế toán kép và sổ cái

[Mục lục](README.md) · [Bài 2 →](02-chong-ghi-trung.md) · khoảng 7 phút

## Vấn đề cần giải quyết

Bạn giữ quỹ lớp và chỉ ghi một con số: "Quỹ còn 700.000đ". Có người hỏi "sao không phải 1.000.000đ?", bạn không trả lời được, vì con số đó không kể lại tiền đã đi đâu.

Phần mềm gặp đúng chuyện này khi chỉ có một cột `so_du` rồi cộng trừ thẳng vào đó. Một dòng code chạy hai lần, hoặc quên chạy, thì số sai mà không có dấu vết.

## Ý chính

### 1. Ghi việc đã xảy ra, đừng chỉ ghi kết quả

**Sổ cái** (ledger) là danh sách các lần tiền di chuyển, có thời điểm, chỉ ghi thêm. **Số dư** (balance) là kết quả cộng danh sách đó lại. Có thể lưu sẵn số dư để đọc cho nhanh, nhưng khi hai bên khác nhau thì danh sách mới là bên đáng tin.

### 2. Tiền luôn đi từ đâu đó tới đâu đó

**Kế toán kép** (double-entry) bắt mỗi giao dịch phải ghi ít nhất hai dòng: một dòng bên **Nợ** (debit) và một dòng bên **Có** (credit), tổng hai bên bằng nhau. Nếu code chỉ ghi được một nửa, tổng lệch và bạn biết ngay.

Hai chữ này dễ gây hiểu lầm: "Nợ" ở đây **không** có nghĩa là đang thiếu tiền ai. Cứ coi đó là tên của cột trái và cột phải.

### 3. Năm loại tài khoản

**Tài khoản** (account) trong sổ cái là một "ngăn" để theo dõi giá trị, không nhất thiết là tài khoản ngân hàng.

| Loại | Trả lời câu hỏi | Ví dụ ở trung tâm | Tăng ở cột |
|---|---|---|---|
| Tài sản (asset) | Mình đang có gì? | Tiền ngân hàng, tiền mặt, học phí phải thu | Nợ |
| Chi phí (expense) | Mình tiêu vào đâu? | Lương giáo viên | Nợ |
| Nợ phải trả (liability) | Mình đang cầm của ai? | **Số dư học phí của học sinh** | Có |
| Vốn (equity) | Phần của chủ | Vốn góp | Có |
| Doanh thu (revenue) | Mình kiếm từ đâu? | Học phí | Có |

Điểm nên nhớ nhất: phụ huynh đóng trước 1 triệu thì tài khoản ngân hàng của trung tâm tăng 1 triệu, nhưng trung tâm **chưa giàu thêm**. Trung tâm vừa có thêm tiền, vừa có thêm nghĩa vụ dạy học hoặc trả lại. Vì vậy hai con số cùng tăng.

### 4. Đẩy luật xuống tận database

TigerBeetle, một database chuyên cho kế toán, đi theo hướng chặt: mỗi lần chuyển có đúng một tài khoản bên Nợ và một bên Có, ghi xong không sửa được, và chính database từ chối nếu vượt giới hạn. Bài học dùng được cho cả PostgreSQL: luật nào quan trọng thì đừng chỉ để trong code ứng dụng.

## Ví dụ bằng số tiền

Bình đóng 1.000.000đ. Kỳ này học phí 800.000đ, sau đó được giảm 100.000đ, rồi xin hoàn 300.000đ còn dư. Ví dụ đơn giản hoá: coi học phí đã trừ là doanh thu ngay.

| # | Việc | Bên Nợ | Bên Có | Số tiền |
|---|---|---|---|--:|
| 1 | Nhận tiền | Tiền ngân hàng | Số dư của Bình | 1.000.000 |
| 2 | Trừ học phí | Số dư của Bình | Doanh thu | 800.000 |
| 3 | Giảm học phí | Doanh thu | Số dư của Bình | 100.000 |
| 4 | Trả lại tiền | Số dư của Bình | Tiền ngân hàng | 300.000 |

Cộng lại:

- Tiền ngân hàng: 1.000.000 − 300.000 = **700.000**
- Số dư của Bình: 1.000.000 − 800.000 + 100.000 − 300.000 = **0**
- Doanh thu: 800.000 − 100.000 = **700.000**

Tiền đang có (700.000) = đang cầm của người khác (0) + kiếm được (700.000). Quên bất kỳ dòng nào thì đẳng thức này vỡ.

```mermaid
flowchart LR
    B["Tiền ngân hàng"] -- "1. Nhận 1.000.000" --> S["Số dư của Bình"]
    S -- "2. Trừ học phí 800.000" --> R["Doanh thu"]
    R -- "3. Giảm 100.000" --> S
    S -- "4. Hoàn 300.000" --> B
```

Mũi tên đi từ cột Nợ sang cột Có của từng dòng trong bảng.

## Trong app của bạn

**Đã có: sổ lịch sử số dư, một phía, cho từng học sinh.**

- [StudentBalance.cs](../../src/Modules/Finance/TutorManagement.Modules.Finance.Domain/Tuition/StudentBalance.cs): mỗi lần tiền đổi thì `Apply` tạo một dòng gồm phần thay đổi, số dư sau dòng đó và số thứ tự. Không đủ tiền thì báo lỗi.
- [FinanceDbContext.cs](../../src/Modules/Finance/TutorManagement.Modules.Finance.Infrastructure/Persistence/FinanceDbContext.cs): `SaveChangesAsync` viết dòng sổ và số dư cùng lúc với biên lai. Vì có một chỗ ghi duy nhất, không đường code nào đi qua đây mà quên ghi sổ được.
- [StudentBalanceConfigurations.cs](../../src/Modules/Finance/TutorManagement.Modules.Finance.Infrastructure/Persistence/Configurations/StudentBalanceConfigurations.cs): database chặn số dư âm bằng `CHECK (available >= 0 AND held >= 0)`.

**Chưa có: kế toán kép đầy đủ.** Bảng `balance_entries` chỉ ghi phía "số dư của học sinh". Phía bên kia (tiền ngân hàng, tiền mặt, doanh thu) không có tài khoản riêng trong sổ; chúng nằm rải ở biên lai, giao dịch ngân hàng và khoản thu.

App bù bằng cách so các bảng với nhau. Trong [SO-DU-HOC-SINH-KE-HOACH.md](../SO-DU-HOC-SINH-KE-HOACH.md), điều B3 có vai trò gần giống phép cân hai bên: tổng biên lai còn hiệu lực = đã trừ học phí + dùng được + đang giữ + đã hoàn.

**Có cần làm kế toán kép ngay không?** Chưa bắt buộc. Nó đáng làm khi bạn cần trả lời trong một câu truy vấn "tiền của trung tâm đang nằm ở đâu", hoặc khi app bắt đầu có phí, nhiều tài khoản ngân hàng, nhiều bên nhận tiền.

## Tự kiểm tra

1. Phụ huynh đóng trước 2.000.000đ. Đó là doanh thu hay nợ phải trả?
2. Vì sao một số dư lưu sẵn vẫn cần có danh sách dòng sổ đi kèm?
3. Trung tâm trả lại 300.000đ tiền dư. Ghi bên Nợ và bên Có thế nào?
4. `balance_entries` của app có phải kế toán kép không?

<details><summary>Đáp án</summary>

1. Nợ phải trả. Nó chỉ thành doanh thu khi được dùng để trả học phí.
2. Để giải thích số đó từ đâu ra, và để cộng lại kiểm tra khi nghi ngờ.
3. Nợ "Số dư của học sinh" 300.000, Có "Tiền ngân hàng" 300.000. Cả hai cùng giảm.
4. Không. Nó là sổ một phía, chỉ theo dõi số dư học sinh; app kiểm tra phía còn lại bằng cách so với biên lai và giao dịch ngân hàng.

</details>

## Nguồn gốc

- Modern Treasury, *Accounting for Developers*: [phần 1](https://www.moderntreasury.com/journal/accounting-for-developers-part-i), [phần 2](https://www.moderntreasury.com/journal/accounting-for-developers-part-ii), [phần 3](https://www.moderntreasury.com/journal/accounting-for-developers-part-iii)
- TigerBeetle: [Financial Accounting](https://docs.tigerbeetle.com/coding/financial-accounting/), [Debit/Credit](https://docs.tigerbeetle.com/concepts/debit-credit/)

Ví dụ về Bình và phần đối chiếu với app là của bài này, không lấy từ nguồn.
