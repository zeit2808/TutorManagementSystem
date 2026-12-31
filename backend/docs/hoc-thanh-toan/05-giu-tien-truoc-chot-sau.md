# Bài 5. Giữ tiền trước, chốt sau

[Mục lục](README.md) · [← Bài 4](04-so-chi-them-va-dong-dao.md) · [Bài 6 →](06-khoa-va-giao-dich-postgresql.md) · khoảng 5 phút

## Vấn đề cần giải quyết

Bạn đặt phòng khách sạn 1.000.000đ. Khách sạn chưa lấy tiền, nhưng ngân hàng "treo" 1.000.000đ trong thẻ. Nếu không treo, bạn có thể tiêu hết trước khi trả phòng.

Hoàn học phí cũng vậy: từ lúc phụ huynh xin hoàn tới lúc Chủ chuyển tiền có thể mất vài ngày. Trong lúc đó, tiền không được bị trừ vào kỳ học mới.

## Ý chính

### 1. Tách một việc thành hai chặng

**Chuyển tiền hai chặng** (two-phase transfer):

1. **Giữ** (pending): kiểm tra đủ tiền và để riêng ra. Không đủ thì từ chối ngay.
2. **Kết thúc**, theo đúng một trong các cách:
   - **Chốt** (post): tiền đi thật. Có thể chốt ít hơn số đã giữ, phần còn lại trả về.
   - **Huỷ** (void): trả lại toàn bộ.
   - **Hết hạn** (expire): quá giờ thì tự trả lại.

### 2. Vì sao phần khó nằm ở chặng một

Mọi kiểm tra "có đủ tiền không" làm ở chặng giữ. Nhờ vậy chặng chốt không thể thất bại vì thiếu tiền. Đây là điều bạn cần, vì lúc chốt thì việc ngoài đời (chuyển khoản) thường đã xảy ra rồi.

### 3. Kết thúc đúng một lần

Một khoản giữ đã chốt thì không huỷ được, và ngược lại. Việc chốt được ghi thành một bản ghi **mới**, không sửa bản ghi giữ ban đầu. Đây là nguyên tắc của [bài 4](04-so-chi-them-va-dong-dao.md).

### 4. Hai số dư

- **Dùng được** (available): còn tiêu được.
- **Đang giữ** (held): vẫn là tiền của khách, nhưng đã có chỗ dùng.

## Ví dụ bằng số tiền

Chi có 500.000đ, xin hoàn 300.000đ:

| Bước | Dùng được | Đang giữ | Tổng |
|---|--:|--:|--:|
| Ban đầu | 500.000 | 0 | 500.000 |
| Xin hoàn, giữ 300.000 | 200.000 | 300.000 | 500.000 |
| Học phí mới 400.000 tới hạn, trừ được 200.000 | 0 | 300.000 | 300.000 |
| **Nhánh 1:** Chủ đã chuyển | 0 | 0 | 0 |
| **Nhánh 2:** Chủ từ chối, nhả tiền | 300.000 | 0 | 300.000 |
| Nhánh 2, trừ nốt 200.000 học phí | 100.000 | 0 | 100.000 |

Không có chặng giữ thì học phí đã trừ đủ 400.000đ, và lúc Chủ chuyển 300.000đ thì chỉ còn 100.000đ.

## Trong app của bạn

```mermaid
stateDiagram-v2
    [*] --> Requested: Xin hoàn, giữ tiền
    Requested --> Approved: Chủ duyệt
    Requested --> Rejected: Chủ từ chối, nhả tiền
    Requested --> Withdrawn: Rút lại, nhả tiền
    Approved --> Paid: Chủ xác nhận đã chuyển
    Approved --> Withdrawn: Chủ rút và cam kết chưa chuyển
    Paid --> [*]
    Rejected --> [*]
    Withdrawn --> [*]
```

- [RefundRequest.cs](../../src/Modules/Finance/TutorManagement.Modules.Finance.Domain/Tuition/RefundRequest.cs): các bước và luật chuyển trạng thái. Dòng sổ tương ứng là `RefundHold`, `RefundRelease`, `RefundPaid`.
- [Refunds.cs](../../src/Modules/Finance/TutorManagement.Modules.Finance.Application/Tuition/Refunds.cs): kiểm tra số dư trong khoá; chỉ Chủ được duyệt và xác nhận; xác nhận đã chuyển phải nhập lại mật khẩu.
- Tiền giữ được gắn với từng biên lai, cũ nhất trước (`refund_sources`). Biên lai có tiền đang giữ hoặc đã hoàn thì không huỷ được.
- Nhả tiền xong, app trừ ngay vào học phí còn nợ, giống nhánh 2 ở trên.
- [RealPostgresRefundTests.cs](../../tests/IntegrationTests/RealPostgresRefundTests.cs) thử 6 yêu cầu hoàn 150.000đ cùng lúc trên số dư 200.000đ: đúng một cái thành công.

**Khác với mô hình trong nguồn:**

- **Không tự hết hạn.** Yêu cầu chờ quá 3 ngày thì app nhắc Chủ một lần, tiền vẫn giữ. Đây là lựa chọn đã chốt (M5): tự nhả có thể gây trả hai lần nếu Chủ đang chuyển.
- **Không chốt một phần.** Xin 300.000đ thì hoàn đúng 300.000đ. Muốn ít hơn thì rút lại và xin mới.

**Còn thiếu:** bước chốt dựa vào lời của Chủ, chưa so với giao dịch tiền ra (Đợt 5). Yêu cầu đã duyệt mà bị quên cũng không được nhắc: lời nhắc chỉ tìm trạng thái `Requested`.

## Tự kiểm tra

1. Số dư 500.000đ, đang giữ 300.000đ trong đó. Xin hoàn thêm 250.000đ được không?
2. Vì sao kiểm tra đủ tiền ở lúc giữ, không để tới lúc chốt?
3. Nêu một lợi ích và một rủi ro của việc tự hết hạn.
4. Vì sao rút lại yêu cầu *đã duyệt* cần thêm lời xác nhận "chưa chuyển"?

<details><summary>Đáp án</summary>

1. Không. Dùng được chỉ còn 200.000đ.
2. Vì lúc chốt tiền ngoài đời có thể đã chuyển đi. Khi đó phát hiện thiếu thì quá muộn.
3. Lợi: tiền không bị treo mãi khi bị quên. Rủi ro: tiền được nhả đúng lúc người ta đang chuyển, dẫn tới trả hai lần.
4. Vì hệ thống không nhìn thấy lệnh chuyển mà Chủ có thể đang làm trong app ngân hàng.

</details>

## Nguồn gốc

- TigerBeetle: [Two-Phase Transfers](https://docs.tigerbeetle.com/coding/two-phase-transfers/)
