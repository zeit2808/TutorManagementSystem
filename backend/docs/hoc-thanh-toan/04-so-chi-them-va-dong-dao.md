# Bài 4. Sổ chỉ thêm và ghi dòng đảo

[Mục lục](README.md) · [← Bài 3](03-so-du-va-doi-soat.md) · [Bài 5 →](05-giu-tien-truoc-chot-sau.md) · khoảng 5 phút

## Vấn đề cần giải quyết

Bạn ghi nhầm vào sổ tay: thu của An 900.000đ, đúng ra là 800.000đ. Dùng bút xoá thì trang sổ đẹp, nhưng An đang cầm biên lai 900.000đ, và không ai giải thích được vì sao hai bên khác nhau.

Người làm kế toán gạch bằng một **dòng mới**. Dòng cũ vẫn còn.

## Ý chính

### 1. Phân biệt điều quan sát được và điều tính ra

Pat Helland tách dữ liệu thành hai loại:

- **Quan sát được** (observed): "09:15 ngân hàng báo có 800.000đ". Việc đã xảy ra thì không đổi.
- **Tính ra** (derived): "An còn dư 200.000đ". Số này tính lại được từ các việc ở trên.

Từ đó có một cách nghĩ hữu ích: nhật ký là sự thật, còn bảng số dư chỉ là bản lưu tạm cho dễ đọc. Mất số dư thì dựng lại được; mất nhật ký thì không.

Dữ liệu không bao giờ đổi còn có lợi về kỹ thuật: sao chép, lưu tạm và đọc song song đều an toàn.

### 2. Ba cách sửa sai

| Cách | Làm gì | Khi nào hợp |
|---|---|---|
| **Dòng đảo** (reversal) | Ghi một dòng ngược dấu đúng bằng dòng sai, rồi ghi dòng đúng | Mặc định cho tiền: dễ hiểu, dễ kiểm |
| **Dòng chênh lệch** (difference) | Ghi một dòng cho phần lệch | Ít dòng hơn, nhưng khó nhìn ra lý do |
| **Thay thế** (replacement) | Xoá dòng cũ, ghi lại | Chỉ khi sổ còn là bản nháp |

Dòng đảo cần **trỏ về** việc gốc và ghi lý do. Đổi lại, sổ dài hơn, nên màn hình thường gộp cặp "ghi rồi đảo" lại cho dễ đọc.

### 3. "Không sửa" phải được ép buộc

Quy ước "đừng ai sửa bảng này" sẽ vỡ vào một tối khuya có người chạy câu `UPDATE` cho nhanh. Nên để database từ chối.

## Ví dụ bằng số tiền

An đóng 900.000đ (ghi nhầm), sửa thành 800.000đ:

| Dòng | Thay đổi | Số dư sau |
|---|--:|--:|
| Nhận tiền PT-000010 | +900.000 | 900.000 |
| Huỷ PT-000010, lý do "nhập nhầm số tiền" | −900.000 | 0 |
| Nhận tiền PT-000011 | +800.000 | 800.000 |

Với cách chênh lệch, chỉ cần một dòng −100.000. Kết quả cũng là 800.000đ, nhưng người đọc phải hỏi "100.000 này là gì?".

## Trong app của bạn

- **Sổ bị khoá ở database.** [20261230082719_StudentBalances.cs](../../src/Modules/Finance/TutorManagement.Modules.Finance.Infrastructure/Persistence/Migrations/20261230082719_StudentBalances.cs) tạo trigger từ chối `UPDATE`, `DELETE`, `TRUNCATE` trên `balance_entries`.
- **Có một ngoại lệ có chủ ý.** Trong một transaction có bật `finance.purge_balances`, `DELETE` được phép, để dọn trung tâm thử. Ai có quyền chạy SQL trực tiếp cũng bật được nó, nên trigger chống *nhầm lẫn*, không chống được người quản trị cố ý.
- **Huỷ biên lai là ghi dòng đảo.** `Receipt.Void` trong [Receipt.cs](../../src/Modules/Finance/TutorManagement.Modules.Finance.Domain/Tuition/Receipt.cs) bắt buộc có lý do, giữ nguyên biên lai cũ, ghi `ChargeBack` (trả lại phần đã trừ học phí) rồi `DepositVoid` (tiền ra khỏi số dư).
- **Mỗi dòng có dấu vết:** loại, biên lai, khoản thu hoặc yêu cầu hoàn liên quan, lý do, người làm, thời điểm.
- **Giao dịch ngân hàng giữ bản gốc.** Nếu SePay báo lại dữ liệu khác, [PaymentPullStore.cs](../../src/Modules/Finance/TutorManagement.Modules.Finance.Infrastructure/Persistence/Repositories/PaymentPullStore.cs) giữ bản đã lưu và ghi một sự kiện để cảnh báo.
- **Có test chứng minh:** [RealPostgresStudentBalanceTests.cs](../../tests/IntegrationTests/RealPostgresStudentBalanceTests.cs), hàm `The_database_refuses_to_rewrite_history_and_a_failed_save_leaves_nothing`.

Khi huỷ một biên lai 1.000.000đ đã trừ 800.000đ học phí, sổ ghi +800.000 rồi −1.000.000. Số dư đang 200.000 → 1.000.000 → 0, không lúc nào âm.

**Còn thiếu hoặc nên biết:**

- Chỉ **sổ số dư** là chỉ-thêm. Bảng phân bổ `receipt_allocations` vẫn được sửa và xoá dòng. Lịch sử nằm ở `balance_entries`.
- Dòng sổ đảo không trỏ thẳng tới *dòng sổ gốc*; nó nối qua biên lai và khoản thu.
- Tiền cũ trước ngày nâng cấp chỉ có một dòng "Số dư chuyển sang", không có chi tiết.
- Sổ không sửa được không thay cho sao lưu: mất ổ đĩa là mất cả sổ. Dự án đã ghi việc sao lưu là phải xong trước khi có dữ liệu thật.

## Tự kiểm tra

1. "Số dư 200.000đ" là dữ liệu quan sát được hay tính ra?
2. Vì sao không sửa thẳng 900.000 thành 800.000?
3. Biên lai 500.000đ, đã trừ học phí 500.000đ, bị huỷ. Sổ số dư thêm những dòng nào?
4. Trigger có chặn được mọi người sửa sổ không?

<details><summary>Đáp án</summary>

1. Tính ra. Các dòng nhận và trừ tiền mới là quan sát được.
2. Vì biên lai đã phát ra, email đã gửi, và về sau không ai biết từng có con số 900.000.
3. `ChargeBack` +500.000, rồi `DepositVoid` −500.000.
4. Không. Người có quyền quản trị database có thể bật ngoại lệ hoặc gỡ trigger. Nó chặn code sai và thao tác nhầm.

</details>

## Nguồn gốc

- Martin Fowler: [Reversal Adjustment](https://martinfowler.com/eaaDev/ReversalAdjustment.html), [Accounting Entry](https://martinfowler.com/eaaDev/AccountingEntry.html). Tác giả ghi rõ các trang này là bản nháp.
- Pat Helland, *Immutability Changes Everything*. **Không mở được** [bản trên CACM](https://cacm.acm.org/practice/immutability-changes-everything) (lỗi 403). Bài này dựa vào [bản CIDR 2015](https://www.cidrdb.org/cidr2015/Papers/CIDR15_Paper16.pdf) cùng tác giả, cùng tên, và mới đọc phần đầu của bản đó. Hai bản có thể khác nhau.
