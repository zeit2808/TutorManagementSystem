# Tự học hệ thống thanh toán

Chín bài ngắn bằng tiếng Việt, giải thích các ý mà ngân hàng và công ty thanh toán dùng để không làm sai tiền, rồi đối chiếu từng ý với app này.

Đây là **bài giảng lại**, không phải bản dịch. Mỗi bài có link bản gốc ở cuối nếu bạn muốn đọc sâu hơn. Phần "Trong app của bạn" được kiểm tra với code ngày 31/12/2026 (commit `e9b8577`); code đổi thì phần này có thể cũ.

## Đọc theo thứ tự nào

| Bài | Trả lời câu hỏi | Thời gian |
|---|---|--:|
| [1. Kế toán kép và sổ cái](01-ke-toan-kep-va-so-cai.md) | Ghi tiền thế nào để luôn giải thích được? | 7 phút |
| [2. Chống ghi trùng (idempotency)](02-chong-ghi-trung.md) | Bấm hai lần có bị ghi hai lần không? | 6 phút |
| [3. Số dư và đối soát ở ngân hàng thật](03-so-du-va-doi-soat.md) | Làm sao biết số mình đang có là đúng? | 6 phút |
| [4. Sổ chỉ thêm và ghi dòng đảo](04-so-chi-them-va-dong-dao.md) | Ghi sai thì sửa thế nào? | 5 phút |
| [5. Giữ tiền trước, chốt sau](05-giu-tien-truoc-chot-sau.md) | Làm sao để tiền chờ hoàn không bị tiêu mất? | 5 phút |
| [6. Khoá và giao dịch trong PostgreSQL](06-khoa-va-giao-dich-postgresql.md) | Hai người cùng trừ một số dư thì sao? | 6 phút |
| [7. Outbox và Saga](07-outbox-va-saga.md) | Ghi tiền xong mà chưa kịp gửi email thì sao? | 5 phút |
| [8. Bảo mật webhook và xác nhận giao dịch](08-bao-mat-webhook-va-xac-nhan-giao-dich.md) | Tin nhắn này có thật không, người bấm có hiểu mình đồng ý gì không? | 6 phút |
| [9. Chuẩn và quy định nên biết](09-chuan-va-quy-dinh-nen-biet.md) | VietQR, ISO 20022, PCI DSS, Thông tư 50 là gì? | 8 phút |

Tổng cộng khoảng **54 phút**, chưa tính lúc làm câu hỏi. Nên đọc mỗi ngày một, hai bài.

- **Chỉ có 30 phút?** Đọc bài 1, 2 và 4. Các bài sau đều dựa vào ba ý này.
- **Đang sửa code ghi tiền?** Đọc bài 2 và 6.
- **Chuẩn bị nối SePay thật?** Đọc bài 3 và 8.

```mermaid
flowchart LR
    B1["1. Sổ cái"] --> B4["4. Sổ chỉ thêm"]
    B4 --> B5["5. Giữ rồi chốt"]
    B2["2. Chống trùng"] --> B7["7. Outbox, Saga"]
    B1 --> B3["3. Đối soát"]
    B2 --> B6["6. Khoá"]
    B5 --> B7
    B2 --> B8["8. Webhook, xác nhận"]
    B8 --> B9["9. Chuẩn, quy định"]
```

## App đang ở đâu

| Chủ đề | Đã có | Còn thiếu |
|---|---|---|
| Kế toán kép | Sổ một phía cho số dư học sinh | Sổ hai phía đầy đủ |
| Chống ghi trùng | Khoá và unique ở nhiều lớp | `RequestId` khi thu tiền chưa bắt buộc |
| Đối soát | Tiền vào mỗi đêm, số dư mỗi giờ | Tiền ra, số dư cuối của ngân hàng |
| Sổ chỉ thêm | Trigger chặn sửa và xoá | Phân bổ biên lai vẫn sửa được |
| Giữ rồi chốt | Hoàn tiền có giữ, duyệt, xác nhận | Chốt chưa đối chiếu ngân hàng |
| Khoá | Khoá theo trung tâm và học sinh, lease | Giới hạn thời gian chờ khoá |
| Outbox | Email cùng transaction với tiền | Có thể gửi trùng (chấp nhận được) |
| Webhook, xác nhận | HMAC, chỉ là chuông; nhập lại mật khẩu | OTP gắn với từng giao dịch |
| Chạy thật | Đã thử trên sandbox | Chưa thử SePay với tài khoản thật |

"Còn thiếu" không có nghĩa là phải làm ngay. Mỗi bài nói rõ khi nào thì đáng làm.

## Bảng thuật ngữ Anh - Việt

| Tiếng Anh | Tiếng Việt | Hiểu nhanh | Bài |
|---|---|---|:-:|
| Ledger | Sổ cái | Danh sách các lần tiền di chuyển | 1 |
| Double-entry | Kế toán kép | Mỗi giao dịch ghi hai phía bằng nhau | 1 |
| Debit / Credit | Nợ / Có | Tên cột trái / cột phải, không phải "thiếu tiền" | 1 |
| Liability | Nợ phải trả | Tiền mình đang cầm của người khác | 1 |
| Idempotency | Làm lại không gây thêm tác động | Bấm hai lần vẫn ghi một lần | 2 |
| Idempotency key | Khoá chống trùng | Mã gắn với một lần bấm | 2 |
| Exponential backoff | Chờ lâu dần | Thử lại sau 1, 5, 15 phút… | 2 |
| Jitter | Độ lệch ngẫu nhiên | Để không cùng thử lại một lúc | 2 |
| Coherence check | Kiểm tra tính hợp lý | So các phần trong nhà với nhau | 3 |
| Reconciliation | Đối soát | So sổ của mình với bên ngoài | 3 |
| Break | Chỗ lệch | Kết quả đối soát không khớp | 3 |
| Append-only | Chỉ thêm | Không sửa, không xoá | 4 |
| Reversal | Dòng đảo | Dòng ngược dấu để triệt tiêu dòng sai | 4 |
| Observed / Derived | Quan sát được / Tính ra | Việc đã xảy ra / con số suy ra từ đó | 4 |
| Two-phase transfer | Chuyển tiền hai chặng | Giữ trước, chốt sau | 5 |
| Pending / Post / Void | Giữ / Chốt / Huỷ | Ba trạng thái của một khoản giữ | 5 |
| Available / Held | Dùng được / Đang giữ | Hai phần của số dư | 5 |
| Transaction (database) | Giao dịch database | Làm hết hoặc không làm gì | 6 |
| Isolation level | Mức cách ly | Mình thấy thay đổi của người khác tới đâu | 6 |
| Row lock | Khoá dòng | Người khác chờ khi muốn sửa dòng này | 6 |
| Advisory lock | Khoá tự đặt tên | Khoá mà ứng dụng tự quy ước ý nghĩa | 6 |
| Deadlock | Khoá chéo | Hai bên chờ nhau | 6 |
| Lease | Nhận việc có hạn | Hết hạn thì người khác được nhận lại | 6 |
| Outbox | Hộp thư đi | Ghi "cần gửi" cùng lúc với việc chính | 7 |
| At-least-once | Ít nhất một lần | Không mất, nhưng có thể trùng | 7 |
| Saga | Chuỗi bước có bước bù | Nhiều transaction nối nhau | 7 |
| Compensating transaction | Bước bù | Việc mới làm triệt tiêu việc cũ | 7 |
| Webhook | Webhook | Hệ thống khác tự gọi vào mình | 8 |
| HMAC | Chữ ký bằng khoá chung | Chứng minh tin là thật và không bị sửa | 8 |
| Replay | Phát lại | Gửi lại một tin thật đã cũ | 8 |
| OTP | Mã dùng một lần | Nên gắn với đúng một giao dịch | 8 |
| What You See Is What You Sign | Thấy gì ký nấy | Hiện số tiền và người nhận lúc xác nhận | 8 |
| ISO 20022 | ISO 20022 | Chuẩn tin nhắn giữa các ngân hàng | 9 |
| PCI DSS | PCI DSS | Yêu cầu bảo mật cho dữ liệu thẻ | 9 |

## Nguồn không đọc được

| Nguồn | Tình trạng | Đã dùng thay |
|---|---|---|
| *Immutability Changes Everything* trên CACM | Lỗi 403 | Bản CIDR 2015 cùng tác giả, đọc phần đầu (bài 4) |
| Cẩm nang ISO 20022 của Bank of England, link được giao | Lỗi 404 | Cùng cẩm nang ở địa chỉ mới, đọc phần đầu (bài 9) |
| Bản gốc riêng của Thông tư 50/2024 | Lỗi 403 / 404 | Bản hợp nhất trên LuatVietnam, đọc một phần (bài 9) |
| Đặc tả chính thức VietQR / EMVCo | Chưa tìm đọc | Bài trên Viblo, đối chiếu với code (bài 9) |

Phần pháp lý ở bài 9 chỉ để biết, **không phải tư vấn luật**.
