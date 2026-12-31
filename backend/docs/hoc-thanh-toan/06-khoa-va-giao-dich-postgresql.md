# Bài 6. Khoá và giao dịch trong PostgreSQL

[Mục lục](README.md) · [← Bài 5](05-giu-tien-truoc-chot-sau.md) · [Bài 7 →](07-outbox-va-saga.md) · khoảng 6 phút

## Vấn đề cần giải quyết

Hai nhân viên cùng nhìn thấy "số dư 200.000đ" và cùng lúc trừ 150.000đ. Mỗi người tính riêng đều đúng, nhưng tổng cộng đã tiêu 300.000đ. Đây là kiểu lỗi chạy thử một mình không bao giờ thấy.

## Ý chính

### 1. Transaction: làm hết hoặc không làm gì

**Transaction** (giao dịch database) gói nhiều câu lệnh thành một khối. Hỏng ở câu thứ ba thì hai câu trước cũng biến mất. Nó chống *làm dở*, nhưng tự nó chưa đủ để chống *hai người cùng làm*.

### 2. Mức cách ly: mình thấy người khác tới đâu

| Mức (isolation level) | Hiểu đơn giản | Cái giá |
|---|---|---|
| Read Committed (mặc định) | Mỗi **câu lệnh** thấy ảnh chụp mới nhất. Hai câu `SELECT` liền nhau có thể ra số khác nhau | Phải tự khoá khi cần |
| Repeatable Read | Cả transaction nhìn **một** ảnh chụp | Ghi đè lên thay đổi mới hơn thì bị báo lỗi, phải làm lại |
| Serializable | Kết quả như thể các transaction chạy lần lượt | Có thể bị huỷ giữa chừng, code phải biết chạy lại |

Ở PostgreSQL, đọc thường không chặn ghi và ghi không chặn đọc. Đó là **MVCC**: mỗi bên đọc phiên bản dữ liệu của mình.

Muốn so hai con số tổng với nhau thì hai số phải thuộc cùng một ảnh chụp: dùng một câu lệnh, hoặc Repeatable Read.

### 3. Khoá dòng

`SELECT … FOR UPDATE` nghĩa là "tôi sắp sửa dòng này, ai định sửa hoặc khoá nó thì chờ". Người chỉ đọc bình thường không phải chờ. Khoá được giữ **tới hết transaction**.

`FOR UPDATE SKIP LOCKED` nghĩa là "dòng nào có người giữ rồi thì bỏ qua". Rất hợp cho hàng đợi nhiều người cùng lấy việc; không hợp để tính tổng, vì nó cố ý bỏ sót dòng.

### 4. Khoá tự đặt tên

**Advisory lock** là khoá mà ý nghĩa do ứng dụng quy ước, ví dụ "sổ của trung tâm X". PostgreSQL chỉ giữ hộ, không ép ai phải xin. Chỗ nào quên xin khoá thì vẫn ghi được bình thường.

Nên dùng loại gắn với transaction: hết transaction là tự nhả, kể cả khi lỗi.

### 5. Khoá chéo

**Deadlock:** tôi giữ A chờ B, bạn giữ B chờ A. PostgreSQL phát hiện và huỷ một bên. Cách phòng: mọi nơi đều xin khoá theo **cùng một thứ tự**. Và đừng giữ transaction mở trong lúc chờ mạng hoặc chờ người.

## Ví dụ bằng số tiền

Số dư 200.000đ, hai yêu cầu cùng muốn 150.000đ.

```mermaid
sequenceDiagram
    participant A as Yêu cầu A
    participant K as Khoá của trung tâm
    participant B as Yêu cầu B
    A->>K: Xin khoá, được
    B->>K: Xin khoá, phải chờ
    A->>A: Đọc 200.000, trừ 150.000, còn 50.000
    A->>K: Commit, nhả khoá
    K-->>B: Đến lượt
    B->>B: Đọc LẠI 50.000, không đủ, từ chối
```

Từ quan trọng là **đọc lại**. Nếu B dùng con số 200.000 đọc từ trước khi có khoá thì việc khoá thành vô ích.

## Trong app của bạn

| Công cụ | Dùng để | Nơi xem |
|---|---|---|
| Advisory lock theo trung tâm | Mọi thao tác sửa sổ học phí xếp hàng | `BeginCenterGuardAsync` trong [TuitionStore.cs](../../src/Modules/Finance/TutorManagement.Modules.Finance.Infrastructure/Persistence/Repositories/TuitionStore.cs) |
| Khoá trung tâm **chung**, rồi khoá học sinh riêng | Thu tiền của hai em khác nhau chạy song song | `BeginStudentGuardAsync` trong [TuitionStore.cs](../../src/Modules/Finance/TutorManagement.Modules.Finance.Infrastructure/Persistence/Repositories/TuitionStore.cs) |
| Repeatable Read, chỉ đọc | Tính màn hình học phí trên một ảnh chụp, không chặn ai | `BeginSnapshotAsync` trong [TuitionStore.cs](../../src/Modules/Finance/TutorManagement.Modules.Finance.Infrastructure/Persistence/Repositories/TuitionStore.cs) |
| `FOR UPDATE SKIP LOCKED` và hợp đồng thuê (**lease**) | Nhiều Worker chia việc | [PaymentPullStore.cs](../../src/Modules/Finance/TutorManagement.Modules.Finance.Infrastructure/Persistence/Repositories/PaymentPullStore.cs), [PaymentBookingStore.cs](../../src/Modules/Finance/TutorManagement.Modules.Finance.Infrastructure/Persistence/Repositories/PaymentBookingStore.cs), [EmailOutboxProcessor.cs](../../src/Modules/IdentityAccess/TutorManagement.Modules.IdentityAccess.Infrastructure/Email/EmailOutboxProcessor.cs) |
| Số phiên bản (optimistic lock) | Bắt trường hợp ghi đè lên bản cũ | `Version`, `LastSeq` |
| `CHECK` và unique | Chốt cuối khi mọi thứ ở trên có lỗi | [StudentBalanceConfigurations.cs](../../src/Modules/Finance/TutorManagement.Modules.Finance.Infrastructure/Persistence/Configurations/StudentBalanceConfigurations.cs) |

Những chỗ làm đúng bài:

- **Thứ tự cố định:** luôn khoá trung tâm trước, học sinh sau. Hai người không thể chờ chéo nhau vì hai khoá này.
- **Không gọi SePay khi đang giữ khoá.** Worker nhận việc bằng lease, commit, rồi mới gọi mạng. Lease có hạn, nên Worker chết thì việc được nhận lại; khi ghi kết quả phải còn đúng mã lease.
- **Kiểm tra số dư bằng một câu SQL**, đúng với lời khuyên "cùng một ảnh chụp".

**Còn thiếu hoặc nên biết:**

- Advisory lock chỉ có tác dụng khi mọi đường ghi đều xin khoá. Code mới đụng vào tiền mà quên xin thì chỉ còn số phiên bản, `CHECK` và unique bảo vệ.
- Khi ghi thu tiền theo khoá trung tâm, app đọc sổ của cả trung tâm trong lúc giữ khoá. Trung tâm dùng lâu sẽ chậm; xem [DO-TOC-DO-HOC-PHI.md](../DO-TOC-DO-HOC-PHI.md).
- Không thấy cấu hình `lock_timeout` hay `statement_timeout` trong `backend/src`. Khi một transaction bị treo, các yêu cầu khác có thể phải chờ lâu.

## Tự kiểm tra

1. Đặt hai câu `SELECT` trong một transaction mặc định. Chúng có chắc thấy cùng dữ liệu không?
2. Vì sao phải đọc lại số dư sau khi có khoá?
3. Vì sao không dùng `SKIP LOCKED` để tính tổng doanh thu?
4. Một Worker nhận 10 giao dịch rồi mất điện. 10 giao dịch đó có bị kẹt mãi không?
5. Đã có khoá, vì sao vẫn cần `CHECK (available >= 0)`?

<details><summary>Đáp án</summary>

1. Không. Ở Read Committed mỗi câu có ảnh chụp riêng.
2. Vì trong lúc chờ khoá, người trước có thể đã đổi số đó.
3. Vì nó bỏ qua các dòng đang bị khoá, nên tổng bị thiếu.
4. Không. Hết hạn lease thì Worker khác nhận lại.
5. Vì có thể có đường code quên xin khoá, hoặc có bug. `CHECK` nằm trong database nên không đường nào qua được.

</details>

## Nguồn gốc

- PostgreSQL: [Explicit Locking](https://www.postgresql.org/docs/current/explicit-locking.html), [Concurrency Control](https://www.postgresql.org/docs/current/mvcc.html) (trang mục lục), và các trang con [Transaction Isolation](https://www.postgresql.org/docs/current/transaction-iso.html) (đọc phần đầu), [Data Consistency Checks](https://www.postgresql.org/docs/current/applevel-consistency.html)
- `SKIP LOCKED`: [SELECT](https://www.postgresql.org/docs/current/sql-select.html), phần nói về khoá dòng
