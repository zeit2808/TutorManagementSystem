# Đánh giá hệ thống và kế hoạch làm tiếp

Ngày đọc: 29/11/2026, trên nhánh `main` (commit `b7affff`).
Phạm vi: toàn bộ thư mục `backend/` (khoảng 31.000 dòng code C#, 12.000 dòng test) và phần thanh toán của frontend `QuanLyDayThemFE`.
Trạng thái: **đề xuất, chờ bạn trả lời các câu hỏi ở mục 8**.

Mức ưu tiên dùng trong tài liệu:

- **Gấp**: phải có trước khi cho trung tâm thật dùng.
- **Nên làm**: làm trong một hai đợt tới.
- **Để sau**: chỉ làm khi có nhiều khách hoặc khi cần.

---

## 1. Tóm tắt nhanh

| Mảng | Hiện tại thế nào | Việc lớn nhất cần làm |
|---|---|---|
| Cách tổ chức code | Tốt, gọn, chia phần rõ ràng | Giữ nguyên. Không cần tách thành nhiều dịch vụ nhỏ |
| Thanh toán | Phần backend đã làm xong theo kế hoạch, frontend đã có màn hình | Chưa từng thử với **tài khoản ngân hàng thật**, còn vài tính năng chưa làm (mục 4) |
| Vận hành (chạy, theo dõi, sao lưu) | Yếu nhất | Chưa có kiểm tra tự động khi sửa code, chưa có sao lưu dữ liệu, chưa có công cụ theo dõi lỗi |
| Tốc độ | Hiện ổn | Phần học phí đọc **toàn bộ lịch sử** của trung tâm mỗi lần mở màn hình, sẽ chậm dần theo năm |
| Chủ trung tâm mới xin dùng | Chưa có | Thiết kế ở mục 5 |
| Học sinh đăng nhập | Chỉ đăng nhập được bằng Google | Đề xuất ở mục 6 |

---

## 2. Cách tổ chức code và độ dễ bảo trì

### Những điểm đang làm tốt, nên giữ

- Code chia thành 4 khối lớn: **Tài khoản & đăng nhập**, **Trung tâm**, **Học vụ** (lớp, buổi học, học sinh, điểm danh), **Tài chính** (học phí, thanh toán, lương). Mỗi khối có thư mục riêng và bảng riêng trong database. Kiểu này gọi là *modular monolith* (một ứng dụng duy nhất nhưng bên trong chia thành các khối tách bạch, khối này không được tự ý dùng ruột của khối kia). Có sẵn test tự kiểm tra việc các khối không dùng lẫn của nhau.
- Nhiều quy tắc quan trọng được khoá ngay trong database (ví dụ "một giao dịch ngân hàng chỉ có một biên lai"). Nên dù code có lỗi thì database vẫn chặn được dữ liệu sai.
- Chống hai người sửa cùng lúc: mỗi bản ghi có số phiên bản. Ai sửa trên bản cũ sẽ bị báo lỗi, không ghi đè được.
- Chống bấm hai lần: các thao tác tạo mới đều có mã chống trùng. Gửi lại cùng một yêu cầu thì nhận lại kết quả cũ, không tạo thêm bản ghi.
- Email không gửi thẳng mà ghi vào một hàng chờ trong database trước (gọi là *outbox*, tức "hộp thư đi"). Một chương trình chạy nền (*Worker*) lấy ra gửi sau. Vì vậy dữ liệu đã lưu thì chắc chắn có email, lưu thất bại thì không có email.
- Chương trình chạy nền chia thành 3 phần riêng: email và nhắc nợ, lấy và ghi giao dịch ngân hàng, đối soát. Phần này chậm không làm phần kia chậm theo. Chạy nhiều bản cùng lúc vẫn không xử lý trùng một việc.
- Tài liệu thiết kế viết rất kỹ, có ghi lý do cho từng quyết định.

### Những điểm cần sửa

| # | Mức | Vấn đề | Cách sửa |
|---|---|---|---|
| A1 | Gấp | Chưa có **CI** (máy chủ tự chạy toàn bộ test mỗi khi có code mới). Hiện bộ test chỉ chạy tay, rất dễ quên | Dùng GitHub Actions: mỗi lần mở PR thì tự build, tự chạy test với một database Postgres tạm. Test đỏ thì không cho gộp code. Thêm Dependabot (công cụ tự báo khi thư viện có bản mới hoặc có lỗ hổng) |
| A2 | Gấp | Mã theo dõi yêu cầu (*correlation id*, là mã gắn vào mỗi yêu cầu để lần lại trong log) đang lấy nguyên từ phía người dùng gửi lên, không giới hạn độ dài hay ký tự. Người xấu có thể chèn nội dung rác vào log | Chỉ nhận mã ngắn (tối đa 64 ký tự, chỉ chữ, số, dấu gạch). Không hợp lệ thì hệ thống tự sinh mã mới |
| A3 | Gấp | Log (nhật ký chương trình in ra) chỉ là chữ thường, khó tìm kiếm. Không đo được số liệu (bao nhiêu yêu cầu, mất bao lâu). Không biết chương trình chạy nền còn sống hay đã treo | Log theo dạng JSON (dạng có cấu trúc, máy đọc và lọc được). Dùng **OpenTelemetry** (bộ công cụ chuẩn để thu log, số liệu và đường đi của từng yêu cầu). Chương trình chạy nền định kỳ báo "tôi còn sống" để Docker biết khi nó treo |
| A4 | Gấp | File đóng gói Docker (*Dockerfile*, công thức để đóng ứng dụng vào một "hộp" chạy được ở mọi máy) chạy bằng quyền quản trị cao nhất, build lại lần nào cũng tải lại thư viện từ đầu, không tự kiểm tra sức khoẻ | Chạy bằng tài khoản thường. Sắp xếp lại để lần build sau dùng lại phần đã tải. Thêm bước tự kiểm tra sức khoẻ |
| A5 | Gấp | File `docker-compose.yml` (file khai báo bật cùng lúc nhiều "hộp": database, API, Worker) đang để chế độ phát triển, nên trang thử API (Swagger) và trang thử đăng nhập Google lộ ra ngoài. Cổng database cũng mở ra ngoài. Chưa có HTTPS, mà SePay bắt buộc phải gửi thông báo tới một địa chỉ HTTPS công khai | Tách thành bản cho máy lập trình và bản cho máy chủ thật. Bản thật có **Caddy** đứng trước (một "cổng vào" tự xin chứng chỉ HTTPS miễn phí), database không mở ra ngoài, mật khẩu không nằm trong file |
| A6 | Gấp | **Chưa có sao lưu database**. Mà dữ liệu tiền theo thiết kế là phải "giữ mãi" | Dùng WAL-G hoặc pgBackRest (công cụ sao lưu Postgres liên tục lên kho lưu trữ đám mây). Khôi phục được về đúng một thời điểm bất kỳ, ví dụ "lúc 9:15 sáng qua". Định kỳ **thử khôi phục thật** để chắc bản sao lưu dùng được |
| A7 | Nên làm | Các khoá bí mật (khoá ký phiên đăng nhập, khoá mã hoá thông tin SePay, mật khẩu email) đang để trong cấu hình máy hoặc biến môi trường. Chưa có quy trình thay khoá mã hoá | Máy chủ thật dùng Docker secrets hoặc Infisical (nơi cất mật khẩu, khoá bí mật có phân quyền). Viết hướng dẫn thay khoá từng bước: thêm khoá mới, chuyển sang dùng khoá mới, mã hoá lại dữ liệu cũ, rồi mới bỏ khoá cũ |
| A8 | Nên làm | Bộ đếm chống spam đăng nhập (giới hạn số lần thử mỗi phút) nằm trong bộ nhớ của từng máy | Chạy một máy thì đủ. Khi chạy nhiều máy thì đặt giới hạn ở cổng vào (Caddy hoặc Cloudflare). Phần khoá theo từng tài khoản đã lưu trong database rồi nên không bị ảnh hưởng |
| A9 | Nên làm | Việc nhắc nợ hằng giờ chạy chung vòng lặp với gửi email. Hệ thống nhớ "giờ chạy lần tới" trong bộ nhớ, nên chạy 3 chương trình nền thì nhắc nợ chạy 3 lần (không gửi trùng nhờ cơ chế chống trùng, nhưng tốn tài nguyên) | Thêm một bảng "lịch việc" trong database để chỉ một chương trình nhận việc mỗi lần. Không cần cài thêm công cụ lập lịch như Hangfire hay Quartz |
| A10 | Để sau | Khối Tài chính đọc thẳng bảng của khối Học vụ | Chấp nhận được. Nên thêm test để khi bảng Học vụ đổi cấu trúc thì test báo lỗi ngay |

---

## 3. Tốc độ

### H1 (Nên làm, quan trọng nhất): phần học phí đọc toàn bộ lịch sử

> **Đã đo (R1, 03/12/2026):** thực tế chậm hơn nhiều so với ước tính bên dưới. Trung tâm dùng 3 năm: màn tổng quan học phí 45 s đến hơn 4 phút, ghi một lần thu tiền giữ khoá sổ ~8 s. Nguyên nhân chính là phép tính "đã trả bao nhiêu" trong bộ nhớ, không phải database. Số đo và thứ tự sửa: [DO-TOC-DO-HOC-PHI.md](DO-TOC-DO-HOC-PHI.md).

Mỗi lần mở bất kỳ màn hình học phí nào, hoặc mỗi lần ghi thu tiền, hệ thống đọc **tất cả** lớp, buổi học, ghi danh, khoản thu, biên lai… từ ngày trung tâm bắt đầu dùng. Sau đó mới lọc và chia trang ngay trong bộ nhớ.

Khi ghi tiền, việc đọc này diễn ra trong lúc đang **khoá sổ** của trung tâm (khoá sổ: trong lúc một người đang ghi thì người khác phải đợi, để số liệu không bị lệch). Phần tự ghi tiền từ ngân hàng cũng làm y như vậy.

Hậu quả: trung tâm càng dùng lâu thì càng chậm, không phụ thuộc vào số học sinh hiện tại. Ví dụ ước tính: trung tâm 50 lớp, 500 học sinh, sau 3 năm có khoảng 20.000 buổi học, 18.000 biên lai, 18.000 khoản thu. Mỗi lần đọc có thể mất từ vài trăm mili-giây tới vài giây. Trong thời gian đó nhân viên thu tiền và máy tự ghi tiền phải xếp hàng chờ nhau.

Cách sửa, làm lần lượt và **đo trước rồi mới sửa**:

1. Viết script tạo dữ liệu giả cho một trung tâm đã dùng 3 năm, đo thời gian thật của từng màn hình học phí.
2. Đưa việc "lập khoản thu cho tháng mới" ra chương trình chạy nền, không làm lúc người dùng mở màn hình nữa. Khi đó màn hình chỉ cần đọc đúng trang đang xem.
3. Khi ghi tiền, chỉ đọc những gì còn liên quan: khoản còn nợ, biên lai còn tiền dư. Khoản đã trả đủ thì bỏ qua.
4. Lưu sẵn các con số tổng (đã trả bao nhiêu, còn dư bao nhiêu) và cập nhật cùng lúc khi ghi tiền. Đối soát hằng đêm sẽ kiểm tra lại các con số này.

### Các điểm khác

| # | Mức | Đề xuất |
|---|---|---|
| H2 | Nên làm | Bật công cụ thống kê truy vấn chậm của Postgres (`pg_stat_statements`: ghi lại câu lệnh nào chạy nhiều và chạy lâu) |
| H3 | Nên làm | Nén dữ liệu trả về (giống nén file zip) cho các danh sách dài, trang tải nhanh hơn trên mạng yếu |
| H4 | Để sau | Khi chạy nhiều máy API thì thêm **PgBouncer** (một "bộ chia" kết nối, giúp nhiều máy dùng chung một số ít kết nối tới database thay vì mỗi máy mở riêng) |
| H5 | Để sau | Lưu tạm (*cache*) kết quả các trang công khai như danh sách lớp đang mở đăng ký |
| H6 | — | **Chưa cần**: Redis (bộ nhớ đệm dùng chung), RabbitMQ/Kafka (hệ thống hàng đợi tin nhắn riêng), database phụ chỉ để đọc, chia nhỏ bảng. Postgres hiện tại làm được hết các việc này ở quy mô của mình |

---

## 4. Luồng thanh toán: đã xong gì, còn thiếu gì

### Nhắc lại luồng đang chạy

1. Học sinh hoặc nhân viên tạo **mã QR** có sẵn số tiền và nội dung chuyển khoản (mỗi lần đóng có một mã riêng).
2. Phụ huynh quét QR bằng app ngân hàng và chuyển tiền thẳng vào tài khoản của trung tâm.
3. **SePay** (dịch vụ theo dõi biến động số dư tài khoản ngân hàng) gửi một thông báo về hệ thống. Thông báo này gọi là *webhook*. Hệ thống chỉ coi nó như **tiếng chuông** "có giao dịch mới", không dùng nội dung của nó để ghi tiền.
4. Khi nghe chuông, và cứ 5 phút một lần dù không có chuông, hệ thống **tự hỏi lại SePay** để lấy danh sách giao dịch. Chỉ dữ liệu lấy về theo cách này mới được dùng để ghi tiền. Nhờ vậy dù có kẻ gửi thông báo giả thì cũng không tạo ra được đồng nào.
5. Hệ thống đọc mã trong nội dung chuyển khoản, tìm ra học sinh và tự tạo biên lai. Không tìm ra thì giao dịch vào màn hình **"Tiền chưa rõ của ai"** để nhân viên chọn học sinh.
6. 2 giờ sáng mỗi đêm hệ thống **đối soát** (so số liệu của SePay với sổ của mình xem có khớp không). Chỗ nào lệch thì email cho Chủ trung tâm.

Có 3 chế độ:

- **Tắt**: không làm gì.
- **Chạy thử (Shadow)**: hệ thống chỉ ghi lại "nếu tự động thì sẽ ghi cho ai", không tạo biên lai. Nhân viên vẫn ghi tay như cũ, sau đó so hai bên.
- **Tự động (Auto)**: hệ thống tự tạo biên lai.

### Đã có code và có test

Toàn bộ 6 bước trên, cả 3 chế độ, màn hình "Tiền chưa rõ của ai" (gán học sinh, bỏ qua, thử lại), email báo đã nhận tiền, đối soát hằng đêm, cảnh báo cho Chủ, bảng số liệu vận hành. Frontend đã có đủ các màn hình gọi tới các chức năng này.

Thiết kế này chắc chắn. Phần còn lại chủ yếu là **thử với tiền thật** và **vài tính năng chưa làm**.

### Còn thiếu

| # | Mức | Còn thiếu | Việc cần làm |
|---|---|---|---|
| T-1 | Gấp | **Chưa từng thử với tài khoản ngân hàng thật**. Mọi phép đo đến giờ đều làm trên *sandbox* (môi trường thử của SePay, tiền ảo) | Chọn một trung tâm thử có tài khoản thật. Kiểm tra: ngân hàng có trả "mã tham chiếu giao dịch" không (lớp chống trùng thứ hai cần mã này); mã giao dịch của SePay có giữ nguyên sau nhiều ngày không; thu thập nội dung chuyển khoản thật từ các ngân hàng phụ huynh hay dùng (VCB, MB, Techcombank, ACB, BIDV, Agribank) để thử bộ đọc mã |
| T-2 | Gấp | Chưa đo thời gian từ lúc chuyển tiền tới lúc SePay cho hỏi được giao dịch. Lần đo duy nhất ra 84 giây, lúc đó chương trình chạy nền được bật tay | Đo khi chương trình chạy liên tục, chỉnh lại nhịp hỏi lại theo số đo |
| T-3 | Gấp | Chưa có quy định khi nào được chuyển từ Chạy thử sang Tự động | Chốt: chạy thử tối thiểu bao nhiêu ngày, bao nhiêu giao dịch, kết quả phải khớp hoàn toàn, Chủ xác nhận. Viết danh sách kiểm tra trước khi bật và cách quay lại Chạy thử nếu có sự cố |
| T-4 | Nên làm | Thiết kế có cảnh báo "có quá nhiều tiếng chuông mà không có giao dịch thật" (dấu hiệu khoá bí mật của webhook bị lộ), nhưng **code chưa có** | Đếm số lần nghe chuông mà hỏi SePay không thấy gì mới, vượt ngưỡng thì email Chủ |
| T-5 | Nên làm | Không ghi được tiền **chi ra**: hoàn tiền, trả lại tiền thừa khi học sinh nghỉ. Hiện tiền thừa chỉ nằm im thành số dư | Thêm chứng từ "Phiếu chi / Hoàn tiền" ghi tay, có lý do, có lưu ai làm. Đối soát cũng tính cả loại này |
| T-6 | Nên làm | Chưa đóng trước được. QR chỉ tạo được cho khoản đang nợ | Cho tạo QR với số tiền tự nhập (có giới hạn), tiền vào thành số dư |
| T-7 | Nên làm | Phụ huynh chuyển gộp tiền cho nhiều con trong một lần | Chốt: tự chia nếu số tiền đúng bằng tổng các mã QR, hay luôn để nhân viên chia |
| T-8 | Nên làm | Email báo đã nhận tiền đang gửi tới **email tài khoản của học sinh**. Phụ huynh chỉ có tên và số điện thoại trong hồ sơ. Học sinh do trung tâm tự nhập (chưa có tài khoản) thì không ai nhận được | Thêm email phụ huynh vào hồ sơ học sinh. Thêm kênh **Zalo ZNS** (dịch vụ gửi tin nhắn thông báo qua Zalo, có tính phí từng tin), vì phụ huynh Việt Nam dùng Zalo nhiều hơn email |
| T-9 | Để sau | Chưa có biên lai PDF hoặc hoá đơn điện tử | Biên lai PDF là đủ với phần lớn trung tâm. Hoá đơn điện tử chỉ làm khi trung tâm cần |
| T-10 | Nên làm | Có hướng dẫn kết nối SePay cho trung tâm, nhưng chưa có hướng dẫn xử lý sự cố cho người vận hành hệ thống | Viết hướng dẫn: giao dịch bị lỗi, giao dịch nghi trùng, SePay ngừng hoạt động, thay khoá mã hoá, trung tâm đổi tài khoản nhận tiền, khôi phục database mà không ghi trùng tiền |
| T-11 | Nên làm | Tài liệu cũ có ghi "nên hỏi luật sư trước khi bán" | Hỏi luật sư về mô hình "tiền về thẳng tài khoản trung tâm, nền tảng không giữ hộ" |
| T-12 | — | Chưa có cách để **nền tảng thu phí** các trung tâm dùng phần mềm | Xem mục 5 và câu hỏi 3. Trường hợp này nền tảng là bên nhận tiền nên khác hẳn SePay. Nên dùng **PayOS** (cổng thanh toán có mã đơn hàng và báo kết quả tự động) |

---

## 5. Luồng chủ trung tâm mới xin dùng hệ thống

### Hiện tại

Chỉ quản trị viên nền tảng tạo được trung tâm. Các bước: quản trị viên tự nhập hồ sơ trung tâm, duyệt, rồi gửi email mời chủ trung tâm. Chủ trung tâm bấm link trong email để tạo tài khoản. Người ngoài **không có chỗ nào** để tự gửi yêu cầu.

Những phần có thể dùng lại: trung tâm đã có các trạng thái (Chờ duyệt → Đã duyệt / Bị từ chối → Tạm khoá), có gửi lại hồ sơ sau khi bị từ chối, có lời mời cho người đã có tài khoản.

### Đề xuất (phương án A: gửi yêu cầu, chờ duyệt)

Không tạo trung tâm ngay từ form công khai, vì thông tin chưa được kiểm tra không nên lẫn vào danh sách trung tâm thật. Thay vào đó, thêm một danh sách riêng là **"Đơn xin sử dụng"**:

```
Người ngoài điền form trên website (có chống bot)
        │
        ▼
   Đã gửi ── bấm link xác nhận trong email ──▶ Đã xác nhận email ──▶ hiện trong danh sách chờ của quản trị viên
                                                                                │
                         ┌──────────────────────────────────────────────────────┼──────────────────────┐
                         ▼                                                      ▼                      ▼
                     Duyệt                                          Cần bổ sung thông tin       Từ chối (ghi lý do) / Spam
   → hệ thống tự tạo trung tâm + gửi email mời chủ           → người gửi bổ sung qua link
     (dùng lại luồng mời đã có)                                rồi quay lại danh sách chờ

   Sau 7 ngày không xác nhận email → Hết hạn
```

| Phần | Nội dung |
|---|---|
| Thông tin trong form | Tên trung tâm; loại hình (công ty / hộ kinh doanh / gia sư cá nhân); người liên hệ, email, số điện thoại; tỉnh/thành; quy mô (số học sinh, giáo viên); nhu cầu; mã số thuế hoặc số đăng ký kinh doanh (tuỳ loại hình); ảnh giấy phép (tuỳ chọn); biết tới qua đâu; đồng ý điều khoản (lưu lại bản điều khoản và thời điểm đồng ý) |
| Chống spam | **Cloudflare Turnstile** (ô "tôi không phải robot" miễn phí, không bắt người dùng chọn hình), giới hạn số lần gửi theo IP và theo email, phải xác nhận email thì đơn mới tới quản trị viên, mỗi email chỉ có một đơn đang mở |
| Thông báo | Người gửi nhận email mỗi khi đơn đổi trạng thái. Quản trị viên nhận email khi có đơn mới |
| Theo dõi đơn | Người gửi xem trạng thái qua một link riêng gửi trong email, không cần tạo tài khoản |
| Khi duyệt | Ghi lại ai duyệt, lúc nào, lý do. Chặn đơn trùng mã số thuế hoặc email với trung tâm đã có |
| Ảnh giấy phép | Cần chỗ lưu file như **MinIO** (kho lưu file tự cài, dùng khi lập trình) hoặc Cloudflare R2 / Amazon S3 (kho lưu file trên đám mây, dùng khi chạy thật). Giới hạn loại file và dung lượng. Nếu cho người ngoài tải file lên thì nên quét virus bằng **ClamAV** (phần mềm diệt virus miễn phí) |

### Đã làm: phương án A (05/12/2026)

Đã chốt: chỉ hỏi thông tin để liên lạc, **không** nhận giấy tờ trên form. Nhân viên tự gọi điện kiểm tra giấy tờ, rồi nhập thông tin pháp lý khi duyệt. Chỉ quản trị viên nền tảng duyệt hoặc từ chối (ghi lý do). Không có trạng thái "Cần bổ sung thông tin" hay "Spam" (spam thì từ chối kèm lý do).

```
Form công khai (Turnstile) ──▶ Chờ xác nhận email ── bấm link ──▶ Chờ duyệt ──▶ Đã duyệt: tạo trung tâm (đã duyệt) + email mời chủ trung tâm
                                       │                                └──▶ Từ chối (ghi lý do)
                                       └── quá 7 ngày ──▶ Hết hạn
```

- **Form**: tên trung tâm, tỉnh/thành, người liên hệ, email, số điện thoại, quy mô (dưới 30 / 30–100 / 100–300 / trên 300 học sinh), nhu cầu (không bắt buộc).
- **Bảng** `organization.center_applications`, tách khỏi `centers`. Mỗi email chỉ có **một đơn đang mở** (chỉ mục duy nhất có điều kiện). Chỉ lưu mã băm của link xác nhận và link xem trạng thái.
- **Chống spam**:
  - Cloudflare Turnstile. Thiếu khoá bí mật thì: Development/Testing cho qua, còn lại từ chối hết.
  - Giới hạn 5 lần gửi mỗi giờ cho mỗi IP.
  - Mỗi đơn gửi tối đa 5 email, cách nhau ít nhất 2 phút.
  - API luôn trả 202 giống nhau, để form không lộ email nào đã gửi đơn.
- **Gửi lại form bằng cùng email**:
  - Nếu đơn chưa xác nhận: lưu câu trả lời mới và gửi link mới.
  - Nếu đơn đang chờ duyệt: gửi email báo "đã có đơn" kèm link xem trạng thái mới.
  - Nếu đơn đã hết hạn: tạo đơn mới.
- **Email**:
  - Người gửi nhận: link xác nhận, "đã nhận đơn" (kèm link xem trạng thái riêng), "đã duyệt", "chưa được chấp nhận" kèm lý do.
  - Quản trị viên nhận email khi đơn đã xác nhận.
  - Các email này được xếp vào hàng đợi cùng giao dịch với đơn.
- **Duyệt** (`POST /platform/center-applications/{id}/approve`):
  - Quản trị viên nhập tên pháp lý, mã số thuế, địa chỉ (và số đăng ký kinh doanh nếu có).
  - Mã số thuế nhận 10 số (có thể kèm `-XXX` của chi nhánh) cho trung tâm là công ty, hoặc **12 số** cho trung tâm đăng ký **hộ kinh doanh** (từ 01/7/2025 dùng số CCCD của người đứng tên). Hệ thống vẫn chỉ tạo trung tâm. Quy tắc này dùng chung cho tạo trung tâm, yêu cầu thay đổi hồ sơ và duyệt đơn.
  - Hệ thống tạo trung tâm ở trạng thái **Đã duyệt**, ghi ai duyệt và lúc nào, rồi gửi lời mời chủ trung tâm qua luồng mời có sẵn (hạn 48 giờ).
  - Bị chặn khi: trùng mã số thuế, email là tài khoản học sinh, hoặc email đã làm chủ một trung tâm.
  - Nếu lời mời không gửi được, trung tâm vẫn được tạo và kết quả trả về ghi rõ lý do, để mời lại từ trang trung tâm.
- **Test**: `RealPostgresCenterApplicationTests` chạy trọn luồng gửi → xác nhận → duyệt / từ chối → hết hạn.

**Phương án B (cho dùng ngay):** tạo trung tâm ngay ở trạng thái **Dùng thử** (giới hạn số học sinh, chưa bật tự ghi tiền), quản trị viên duyệt sau để thành chính thức. Người dùng đỡ phải chờ, nhưng phải làm thêm trạng thái Dùng thử, giới hạn theo gói, và dọn các trung tâm rác. Nếu chưa có gói dịch vụ trả phí thì nên làm phương án A trước.

---

## 6. Học sinh đăng nhập thế nào khi Google bị lỗi

### Hiện tại (đã kiểm tra trong code)

- Học sinh mới chỉ tạo được tài khoản bằng Google. Tài khoản tạo ra **không có tên đăng nhập, không có mật khẩu**.
- Đăng nhập bằng mật khẩu chỉ tìm theo **tên đăng nhập**, nên tài khoản Google không có đường nào khác để vào.
- Chức năng "Quên mật khẩu" bỏ qua các tài khoản không có mật khẩu, nên học sinh Google cũng không tự tạo được mật khẩu.
- Chiều ngược lại thì làm được: ai đã có tài khoản mật khẩu có thể liên kết thêm Google.
- Học sinh do trung tâm tự nhập thì chưa có tài khoản. Link kích hoạt trung tâm gửi chỉ dùng để gắn một tài khoản (vẫn là Google) vào hồ sơ đó.

**Kết luận:** nếu không vào được bằng Google thì học sinh hoàn toàn không vào được hệ thống.

### Rủi ro thực tế

Google ngừng hoạt động trên toàn cầu là rất hiếm. Những trường hợp hay gặp hơn nhiều:

1. **Lỗi cấu hình phía mình**: nhập sai mã ứng dụng Google, hoặc ứng dụng trên Google Cloud vẫn để ở chế độ "Thử nghiệm" (chế độ này chỉ cho những tài khoản có trong danh sách thử đăng nhập).
2. **Học sinh dưới 13 tuổi** không tự tạo được tài khoản Google (phải qua Family Link, tức là bố mẹ tạo và quản lý hộ). Học sinh tiểu học, THCS cũng hay dùng máy của bố mẹ.
3. **Tài khoản Google do trường cấp** có thể bị trường chặn đăng nhập vào ứng dụng bên ngoài.
4. **Mất tài khoản Google**: quên mật khẩu, mất số điện thoại khôi phục.

Nên có phương án dự phòng. Nhưng **không nên mở cho tự đăng ký tự do bằng email và mật khẩu**, vì:

- dễ bị tạo hàng loạt tài khoản rác;
- phải thêm bước xác nhận email;
- dễ lẫn với tài khoản Google có cùng email (hệ thống hiện bắt phải liên kết hai tài khoản trong trường hợp này).

### Các phương án

| Phương án | Giúp được trường hợp nào | Công sức | Ghi chú |
|---|---|---|---|
| **(a) Cho đặt mật khẩu**: học sinh đang đăng nhập bằng Google thì vào cài đặt đặt thêm mật khẩu. Sau đó đăng nhập được bằng **email hoặc tên đăng nhập** kèm mật khẩu | Google lỗi, lỗi cấu hình phía mình | Ít | Phải sửa đăng nhập để tìm được theo email. Chỉ giúp những em đã từng vào được bằng Google |
| **(b) Đăng nhập bằng mã gửi qua email**: nhập email, nhận mã 6–8 số, nhập mã là vào, không cần mật khẩu | Google lỗi, quên mật khẩu, mất tài khoản Google nhưng email vẫn đọc được | Vừa | Dùng lại phần gửi mã của "Quên mật khẩu". Email phải tới nhanh, nên cần dịch vụ gửi email tốt |
| **(c) Trung tâm cấp tài khoản**: nhân viên tạo tên đăng nhập và mật khẩu tạm cho học sinh, lần đầu vào bắt đổi mật khẩu | Học sinh nhỏ chưa có Gmail, dùng máy chung | Vừa | Hợp nhất với trẻ nhỏ. Mật khẩu tạm in ra giấy hoặc gửi cho phụ huynh. Sau này vẫn liên kết Google được |
| (d) Tự đăng ký bằng email và mật khẩu | Mọi trường hợp | Vừa | Không khuyến nghị làm riêng, vì các lý do ở trên |

**Khuyến nghị:** làm (a) và (c) trong đợt tới, làm (b) khi đã có dịch vụ gửi email ổn định. Thêm hai việc nhỏ:

- Theo dõi số lần đăng nhập Google thất bại, tăng bất thường thì cảnh báo.
- Trang đăng nhập hiện sẵn cách đăng nhập khác khi nút Google không tải được.

### Đã làm: phương án (a) (04/12/2026)

Chốt với người dùng: chỉ làm (a), đăng nhập bằng **email hoặc tên đăng nhập**, chưa làm tài khoản phụ huynh.

- **Một tài khoản, nhiều cách đăng nhập.** Đặt mật khẩu không tạo tài khoản hay hồ sơ học sinh mới, chỉ thêm cách vào cho đúng tài khoản đang có. Vào bằng Google hay bằng mật khẩu đều ra cùng các hồ sơ ở các trung tâm.
- `POST /api/v1/auth/password/set` (`SetPasswordCommand`):
  - Chỉ cho tài khoản **chưa có mật khẩu**, đang hoạt động và email đã xác minh (Gmail và Google Workspace tự được xác minh).
  - Phải kèm một lần đăng nhập Google **mới trong 10 phút** của **đúng tài khoản Google đã gắn**, để người mượn máy đang mở sẵn không tự đặt được mật khẩu.
  - Tuỳ chọn đặt tên đăng nhập khi tài khoản chưa có.
  - Gửi email báo cho chủ tài khoản và ghi nhật ký bảo mật `password_set`.
- `POST /api/v1/auth/login`: ô `username` nhận cả email (tối đa 254 ký tự). Có `@` thì tìm theo email trước, không thấy mới tìm theo tên đăng nhập.
- "Quên mật khẩu" không cần sửa: tài khoản đã đặt mật khẩu dự phòng dùng được ngay.
- Bộ đếm `tm.google_login.failures` (meter `TutorManagement.Identity`, nhãn `reason`: `invalid_token`, `inactive`, `link_required`, `conflict`). Trên máy chủ, đặt cảnh báo trong Seq khi `invalid_token` tăng bất thường.
- Test `RealPostgresBackupPasswordTests`.
- Giao diện ở repo frontend: mục đặt mật khẩu dự phòng trong trang tài khoản, nhắc sau khi đăng nhập Google, ô đăng nhập ghi "Email hoặc tên đăng nhập", và form mật khẩu luôn hiện khi nút Google không tải được.

**Giới hạn:** chỉ cứu được học sinh đã từng vào bằng Google **và** đã đặt mật khẩu trước khi có sự cố. Học sinh chưa có Gmail cần phương án (c) ở một đợt sau.

---

## 7. Dịch vụ bên ngoài và các "hộp" Docker nên thêm

"Khi lập trình" là chạy trên máy của bạn. "Khi chạy thật" là chạy trên máy chủ cho khách dùng.

| Nhóm | Dịch vụ (giải thích) | Khi lập trình | Khi chạy thật | Mức |
|---|---|---|---|---|
| Cổng vào | **Caddy** (đứng trước ứng dụng, tự lấy chứng chỉ HTTPS miễn phí, nén dữ liệu, chặn spam ở vòng ngoài) | Không bắt buộc | Có | Gấp |
| Email | **Mailpit** (hộp thư giả: bắt mọi email hệ thống gửi đi và cho xem trên trình duyệt, không gửi thật tới ai) | Có | Không | Gấp |
| Email | **Amazon SES / Brevo / Postmark** (dịch vụ gửi email số lượng lớn, ít bị vào thư rác hơn Gmail). Cần cấu hình SPF, DKIM, DMARC (các bản ghi trên tên miền để chứng minh email đúng là của mình) | Không | Có | Gấp |
| Sao lưu | **WAL-G** hoặc **pgBackRest** + kho lưu trữ đám mây (sao lưu liên tục, khôi phục về đúng thời điểm muốn) | Không | Có | Gấp |
| Theo dõi hệ thống | **OpenTelemetry Collector** (gom log và số liệu) + **Prometheus** (lưu số liệu theo thời gian) + **Grafana** (vẽ biểu đồ, bảng theo dõi) + **Loki** (lưu và tìm log). Muốn gọn hơn thì dùng **Seq** (một hộp duy nhất để xem và tìm log) hoặc Grafana Cloud bản miễn phí | Không bắt buộc | Có | Gấp |
| Bắt lỗi | **Sentry** (dịch vụ gom lỗi của ứng dụng, báo ngay khi có lỗi kèm chi tiết) hoặc **GlitchTip** (bản tự cài, nhẹ hơn) | Không | Có | Nên làm |
| Kiểm tra còn sống | **Uptime Kuma** (cứ vài phút kiểm tra web còn chạy không, sập thì báo qua email hoặc Telegram) | Không | Có | Nên làm |
| Database | `postgres-exporter` (đưa số liệu của Postgres sang Prometheus) và `pg_stat_statements` (thống kê truy vấn chậm) | Có | Có | Nên làm |
| Database | **PgBouncer** (bộ chia kết nối, xem H4) | Không | Khi có nhiều máy | Để sau |
| Lưu file | **MinIO** / **Cloudflare R2** (kho lưu file: giấy phép, ảnh đại diện, biên lai PDF, file xuất Excel) | Có | Có | Nên làm |
| Lưu file | **ClamAV** (quét virus file người ngoài tải lên) | Không | Nếu cho tải file lên | Để sau |
| Chống bot | **Cloudflare Turnstile** (ô xác minh "không phải robot" miễn phí) | Có (khoá thử) | Có | Nên làm |
| Khoá bí mật | **Docker secrets** / **Infisical** (nơi cất mật khẩu, khoá bí mật an toàn) | Không | Có | Nên làm |
| Thông báo | **Zalo ZNS** (tin thông báo qua Zalo Official Account); **SMS** qua eSMS, SpeedSMS | Không | Khi cần | Để sau |
| Thu phí nền tảng | **PayOS** (cổng thanh toán có mã đơn, tự báo khi khách trả tiền) | Bản thử | Khi bắt đầu bán | Để sau |
| Biên lai PDF | **QuestPDF** (thư viện tạo file PDF, cài vào code chứ không phải một hộp Docker). Cần xem điều kiện giấy phép miễn phí | — | — | Để sau |
| Hoá đơn điện tử | MISA meInvoice / VNPT / Viettel S-Invoice | — | Khi có trung tâm cần | Để sau |
| Kiểm tra code tự động | **GitHub Actions** (CI, xem A1), **Testcontainers** (tự bật database tạm cho test), **Dependabot** (báo thư viện cũ), **CodeQL** (quét lỗ hổng bảo mật trong code) | — | — | Gấp |
| **Chưa cần** | Redis, RabbitMQ/Kafka, Kubernetes (hệ thống điều phối hàng trăm hộp Docker trên nhiều máy), Keycloak (máy chủ đăng nhập riêng) | | | Postgres hiện tại đã làm được hàng đợi, khoá và chống trùng. Một máy chủ thuê (VPS) chạy Docker Compose đủ cho vài trăm trung tâm. Khi đo thấy thiếu mới thêm |

---

## 8. Câu hỏi cần bạn chốt

### Chủ trung tâm mới xin dùng

1. Chọn **A** (gửi đơn → quản trị viên duyệt → gửi lời mời) hay **B** (cho dùng thử ngay, duyệt sau)?
2. Có nhận **gia sư cá nhân hoặc hộ kinh doanh** không có mã số thuế không? Mã số thuế, số đăng ký kinh doanh, ảnh giấy phép là bắt buộc, không bắt buộc, hay bỏ hẳn?
3. Nền tảng có **thu phí** các trung tâm không (miễn phí / dùng thử vài ngày rồi trả phí / gói theo số học sinh)? Nếu có thì thu qua PayOS hay chuyển khoản rồi xác nhận tay? Câu trả lời quyết định có cần thêm trạng thái "Dùng thử", "Quá hạn thanh toán" cho trung tâm hay không.
4. Ai duyệt đơn, hứa trả lời trong bao lâu, có gọi điện xác minh không? Có cần trạng thái "Cần bổ sung thông tin" không?

### Học sinh đăng nhập

5. Học sinh nhỏ nhất học lớp mấy? Có nhiều em dưới 13 tuổi hoặc chưa có Gmail không?
6. Chọn những phương án nào: (a) cho đặt mật khẩu, (b) mã qua email, (c) trung tâm cấp tài khoản, (d) tự đăng ký?
7. Đăng nhập bằng mật khẩu thì dùng **email**, **tên đăng nhập**, hay cả hai? (Tài khoản Google hiện chưa có tên đăng nhập.)
8. Có cần **tài khoản riêng cho phụ huynh** không (một phụ huynh xem được nhiều con, nhận thông báo học phí, xem điểm danh)? Hay phụ huynh dùng chung tài khoản với con?

### Thanh toán

9. Đã có **trung tâm thật và tài khoản ngân hàng thật** để chạy thử chưa? Chạy thử tối thiểu bao nhiêu ngày và bao nhiêu giao dịch thì cho bật Tự động?
10. Có cần ghi **hoàn tiền / trả lại tiền thừa** khi học sinh nghỉ không?
11. Phụ huynh chuyển gộp cho nhiều con: tự chia khi số tiền đúng bằng tổng, hay luôn để nhân viên chia?
12. Có cho **đóng trước** bằng QR khi chưa có khoản nợ không?
13. Báo cho phụ huynh: email là đủ, hay cần thêm Zalo hoặc SMS (tốn phí mỗi tin)?
14. Trung tâm có cần **biên lai PDF** hoặc **hoá đơn điện tử** không?

### Máy chủ và hạ tầng

15. Chạy ở đâu: một máy chủ thuê (VPS) với Docker Compose, hay dịch vụ đám mây có sẵn database được quản lý hộ? Ngân sách mỗi tháng khoảng bao nhiêu?
16. Năm đầu dự kiến bao nhiêu trung tâm? Trung tâm lớn nhất khoảng bao nhiêu học sinh? (Câu này quyết định phải sửa phần tốc độ học phí H1 trước hay sau khi bật thanh toán thật.)
17. Công cụ theo dõi: tự cài (Grafana hoặc Seq, GlitchTip) hay dùng bản miễn phí của dịch vụ có sẵn (Grafana Cloud, Sentry)?

---

## 9. Kế hoạch theo từng đợt

Thứ tự có thể đổi sau khi bạn trả lời mục 8. Mỗi đợt chia thành một hoặc vài PR nhỏ, giống các đợt thanh toán trước.

| Đợt | Làm gì | Coi là xong khi |
|---|---|---|
| **R0: Sẵn sàng chạy thật** (Gấp) | Kiểm tra code tự động (A1); sửa mã theo dõi yêu cầu (A2); log có cấu trúc, công cụ theo dõi, báo "còn sống" cho chương trình nền (A3); sửa file Docker, tách bản lập trình và bản chạy thật, thêm Caddy và Mailpit (A4, A5); sao lưu và thử khôi phục (A6); cất khoá bí mật an toàn (A7) | Mọi PR đều tự chạy đủ test; dựng được máy chủ thật chỉ bằng một lệnh; khôi phục được database về một thời điểm bất kỳ |
| **R1: Đo tốc độ học phí** | Tạo dữ liệu giả 3 năm, đo các màn hình học phí và thời gian khoá sổ (H1 bước 1); bật thống kê truy vấn chậm (H2) | Có số đo cụ thể; quyết định sửa H1 trước hay sau R2 |
| **R2: Thanh toán chạy thật** | Thử với tài khoản thật và đo độ trễ (T-1, T-2); danh sách kiểm tra trước khi bật Tự động và cách quay lại (T-3); cảnh báo chuông giả (T-4); hướng dẫn xử lý sự cố (T-10); hỏi luật sư (T-11) | Một trung tâm thật chạy Tự động đủ thời gian đã chốt, đối soát mỗi đêm đều khớp, không ghi sai lần nào |
| **R3: Chủ trung tâm xin dùng** | Danh sách "Đơn xin sử dụng", form công khai có chống bot, xác nhận email, màn duyệt cho quản trị viên, tự tạo trung tâm và gửi lời mời, chỗ lưu file nếu cho tải giấy phép | Người ngoài gửi được đơn; quản trị viên duyệt xong thì chủ trung tâm nhận email mời và vào được hệ thống |
| **R4: Đăng nhập dự phòng cho học sinh** | Theo câu trả lời 5–8: đặt mật khẩu và đăng nhập bằng email (a), trung tâm cấp tài khoản (c), mã qua email (b); cảnh báo khi đăng nhập Google lỗi nhiều | Tắt hẳn đăng nhập Google trên môi trường thử mà học sinh vẫn vào được |
| **R5: Sửa tốc độ học phí** (nếu R1 cho thấy cần) | H1 bước 2–4 | Màn hình học phí không chậm dần theo số năm trung tâm đã dùng |
| **R6: Hoàn thiện phần tiền** | Hoàn tiền (T-5), đóng trước (T-6), chuyển gộp (T-7), email phụ huynh và Zalo (T-8), biên lai PDF (T-9) | Theo từng mục |
| **R7: Thu phí nền tảng** (nếu chốt là có) | Các gói dịch vụ, giới hạn theo gói, thanh toán qua PayOS, trạng thái Dùng thử / Quá hạn | Trung tâm tự gia hạn được; hết hạn thì bị giới hạn đúng quy định |
