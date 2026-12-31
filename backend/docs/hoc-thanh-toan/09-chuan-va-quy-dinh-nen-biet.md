# Bài 9. Chuẩn và quy định nên biết

[Mục lục](README.md) · [← Bài 8](08-bao-mat-webhook-va-xac-nhan-giao-dich.md) · khoảng 8 phút

> Bài này chỉ để biết tên và biết khi nào cần tìm hiểu tiếp. **Phần pháp lý không phải tư vấn luật.** Trước khi kinh doanh thật, hãy hỏi luật sư và đọc văn bản gốc.

## Vấn đề cần giải quyết

Bạn sẽ gặp các từ như "ISO 20022", "PCI DSS", "Thông tư 50" trong tài liệu ngân hàng. Câu hỏi thực tế cho mỗi từ: nó giải quyết việc gì, và **app của mình có phải làm gì không?**

| Tên | Một câu | App của bạn |
|---|---|---|
| VietQR | Mã QR chứa sẵn thông tin chuyển khoản | **Đang dùng** |
| ISO 20022 | Ngôn ngữ chung của tin nhắn giữa các ngân hàng | Chưa cần |
| PCI DSS | Luật chơi khi chạm vào dữ liệu thẻ | Tránh chạm vào thẻ |
| Thông tư 50/2024 | Yêu cầu an toàn cho dịch vụ ngân hàng trực tuyến | Có vẻ không nhắm tới app này, cần luật sư xác nhận |

## 1. VietQR

VietQR là tên thương hiệu mã QR chuyển khoản của NAPAS, dựa trên chuẩn quốc tế EMVCo. Bên trong mã QR chỉ là một chuỗi chữ, ghép từ nhiều ô, mỗi ô gồm **mã ô + độ dài + giá trị** (gọi là TLV).

Ví dụ: ô số tiền 800.000đ viết là `5406800000`. Đọc là: ô `54`, dài `06` ký tự, giá trị `800000`.

| Ô | Chứa gì |
|---|---|
| 01 | `11` mã tĩnh, `12` mã động (có sẵn số tiền) |
| 38 | Ngân hàng và số tài khoản nhận |
| 53, 54, 58 | Loại tiền (`704` là VND), số tiền, nước |
| 62 | Nội dung chuyển khoản |
| 63 | Mã kiểm tra CRC |

**CRC chỉ bắt lỗi đọc nhầm, không chống giả mạo.** Ai cũng tính được CRC cho một mã QR trỏ tới tài khoản khác. Người trả tiền vẫn phải nhìn tên người nhận.

**Trong app:** [VietQr.cs](../../src/Modules/Finance/TutorManagement.Modules.Finance.Domain/Tuition/VietQr.cs) tự ghép chuỗi này, luôn dùng mã động. [PaymentCode.cs](../../src/Modules/Finance/TutorManagement.Modules.Finance.Domain/Tuition/PaymentCode.cs) tạo mã nội dung bắt đầu bằng `HP`, có ký tự kiểm tra ở cuối: phụ huynh gõ sai một ký tự thì mã thành không hợp lệ, thay vì trúng mã của em khác. Còn thiếu: chưa quét thử bằng app ngân hàng với tài khoản thật, theo mục "Còn mở" của [kế hoạch QR](../THANH-TOAN-QR-KE-HOACH.md).

## 2. ISO 20022

Trước đây tin nhắn giữa các ngân hàng có nhiều ô chữ tự do, máy khó hiểu. **ISO 20022** quy định cấu trúc rõ ràng: người gửi, người nhận, mục đích, địa chỉ đều có ô riêng. Hệ thống thanh toán giá trị lớn CHAPS của Anh chuyển sang chuẩn này từ tháng 6/2023.

Vài tên thường gặp:

| Mã | Dùng để |
|---|---|
| `pacs.008` | Chuyển tiền của khách hàng |
| `pacs.004` | Trả lại tiền |
| `camt.053` | Sao kê tài khoản |
| `camt.054` | Báo có / báo nợ |

**Trong app:** không dùng, và SePay đã che phần này. Bài học vẫn mượn được: **dữ liệu có cấu trúc tốt hơn chữ tự do**. Mã `HP…` trong nội dung chuyển khoản là cách nhét một ô có cấu trúc vào chỗ chỉ cho phép chữ tự do.

## 3. PCI DSS

**PCI DSS** là bộ yêu cầu bảo mật cho nơi lưu, xử lý hoặc truyền dữ liệu thẻ thanh toán. Phiên bản 4.0 ra tháng 3/2022, bản 3.2.1 ngừng từ 31/3/2024, bản hiện hành trong tài liệu đã đọc là 4.0.1.

**Trong app:** tiền đi bằng chuyển khoản QR hoặc tiền mặt. Tìm trong `backend/src` không thấy chỗ nào nhận số thẻ. Nếu sau này muốn nhận thẻ, cách nhẹ nhất là để khách nhập thẻ trên trang của cổng thanh toán, rồi hỏi họ phần nghĩa vụ còn lại. Đừng bao giờ tự làm ô nhập số thẻ.

## 4. Thông tư 50/2024/TT-NHNN

**Văn bản nào đang nói tới:**

- **Thông tư 50/2024/TT-NHNN**, ngày 31/10/2024, hiệu lực từ 01/01/2025: an toàn, bảo mật cho dịch vụ trực tuyến ngành ngân hàng.
- **Thông tư 77/2025/TT-NHNN**, ngày 31/12/2025, sửa đổi, hiệu lực từ 01/03/2026. Một số quy định có mốc áp dụng riêng, muộn hơn.
- **Văn bản hợp nhất 25/VBHN-NHNN** năm 2026: ghép hai thông tư trên cho dễ đọc.

**Áp dụng cho ai?** Tổ chức tín dụng, chi nhánh ngân hàng nước ngoài, tổ chức trung gian thanh toán, tổ chức cung cấp Tiền di động, công ty thông tin tín dụng. Một trung tâm dạy thêm chỉ ghi sổ học phí **có vẻ không thuộc** nhóm này. Đây là cách hiểu của người học, không phải kết luận pháp lý.

**Vài ý đáng học theo dù không bị bắt buộc:**

- Giao dịch được chia nhóm theo rủi ro (A, B, C, D); rủi ro cao thì cách xác nhận phải mạnh hơn.
- OTP qua SMS hoặc email sống tối đa 5 phút, qua cuộc gọi 3 phút, và phải cho người nhận biết mã dùng để làm gì. Đúng tinh thần [bài 8](08-bao-mat-webhook-va-xac-nhan-giao-dich.md).
- Giao dịch nhiều bước thì phải xác nhận ở bước duyệt cuối cùng.

**Khi nào phải dừng lại và hỏi luật sư?** Khi app bắt đầu có hình dáng của ví điện tử hay trung gian thanh toán. Ví dụ: nền tảng của bạn giữ tiền hộ nhiều trung tâm, cho chuyển số dư giữa người dùng, dùng số dư ở nơi khác. [Kế hoạch số dư](../SO-DU-HOC-SINH-KE-HOACH.md) mục 8 đã cố ý tránh ba điều này, và cũng ghi cần hỏi luật sư về phần nạp trước và hoàn tiền.

## Ví dụ bằng số tiền

Phụ huynh nạp trước 2.000.000đ:

- **Cách của app:** tiền vào thẳng tài khoản của trung tâm. App chỉ ghi "An còn 2.000.000đ học phí đóng trước".
- **Cách nên tránh:** tiền vào tài khoản của người làm app, rồi chia lại cho các trung tâm. Khi đó bạn đang cầm tiền của người khác, và câu hỏi giấy phép trở nên nghiêm túc.

## Tự kiểm tra

1. CRC trong mã QR đúng. Có chắc tài khoản nhận là của trung tâm không?
2. Viết ô số tiền cho 1.250.000đ.
3. Vì sao "không chạm vào số thẻ" là một quyết định kiến trúc tốt?
4. Thay đổi nào khiến bạn nên gặp luật sư trước khi code: thêm màu cho biên lai, hay cho phép chuyển số dư giữa hai học sinh khác nhau?

<details><summary>Đáp án</summary>

1. Không. CRC chỉ cho biết chuỗi không bị đọc sai.
2. `54071250000`: ô `54`, dài `07`, giá trị `1250000`.
3. Vì phần dữ liệu nguy hiểm không bao giờ nằm ở chỗ mình: không có thì không lộ được, và nghĩa vụ tuân thủ nhẹ hơn nhiều.
4. Chuyển số dư giữa hai học sinh.

</details>

## Nguồn gốc

- **VietQR:** [trang của NAPAS](https://en.napas.com.vn/napas-fastfund-247-with-vietqr-code-service) (đọc phần đầu) và [bài giải phẫu mã VietQR trên Viblo](https://viblo.asia/p/scan-to-paid-01-ben-trong-ma-qr-payment-co-gi-giai-phau-chuan-emvco-vietqr-lZL9Xr3ZJQK) (đọc phần đầu). **Chưa đọc** đặc tả chính thức của NAPAS và EMVCo; bảng ô ở trên lấy từ bài Viblo và đối chiếu với code.
- **ISO 20022:** link được giao [không còn mở được (404)](https://www.bankofengland.co.uk/payment-and-settlement/rtgs-renewal-programme/iso-20022-handbook). Đã đọc phần đầu của cùng cuốn cẩm nang ở [địa chỉ mới](https://www.bankofengland.co.uk/payments/rtgs-renewal-programme/iso-20022-handbook).
- **PCI DSS:** [PCI DSS v4.0 Resource Hub](https://blog.pcisecuritystandards.org/pci-dss-v4-0-resource-hub). Chưa đọc bản tiêu chuẩn đầy đủ.
- **Thông tư 50:** đọc một phần nội dung qua [bản hợp nhất 25/VBHN-NHNN trên LuatVietnam](https://luatvietnam.vn/tai-chinh/van-ban-hop-nhat-25-vbhn-nhnn-2026-quy-dinh-an-toan-bao-mat-dich-vu-truc-tuyen-nganh-ngan-hang-431744-d5.html), là trang của bên thứ ba. **Không mở được** bản gốc riêng của Thông tư 50. Khi cần dùng thật, hãy tìm bản có chữ ký trên trang của Ngân hàng Nhà nước hoặc Chính phủ.
