# Lớp học của học sinh: kế hoạch

Trạng thái: **nghiệp vụ chốt ngày 02/01/2027, chưa viết code**. Còn 3 câu phụ ở mục 6, chỉ cần trả lời trước Đợt 2. Module `Academics` và `Finance`. Liên quan: `HOC-PHI.md` (H6, H7, H18–H21), `SO-DU-HOC-SINH-KE-HOACH.md`, `STUDENT-GOOGLE-CLASS-REGISTRATION.md`.

Mục tiêu: học sinh có menu **Lớp học**, gộp mọi trung tâm, gồm 3 tab **Đang học · Sắp học · Đã học**, bấm vào từng lớp để xem chi tiết.

## 1. Quyết định đã chốt

| # | Câu hỏi | Chốt |
|---|---|---|
| L1 | Tab Sắp học | Đơn **chờ duyệt**, lớp **đã nhận nhưng chưa khai giảng**, đơn **bị từ chối** kèm lý do |
| L2 | Đổi ý trước khai giảng | Đơn chờ duyệt: học sinh **tự rút**. Đã được nhận: phải **gửi xin rút**. Rút trước buổi đầu thì không nợ gì |
| L3 | Xem giá trước khi nộp đơn | **Có**, kèm số phải đóng nếu vào giữa kỳ. Trung tâm **tắt được** |
| L4 | Ngày nghỉ | **Ngay lúc trung tâm duyệt** (giữ như hiện nay) |
| L5 | Rút khi chưa đóng kỳ này | **Thu đủ cả kỳ**, dù nghỉ giữa chừng. **Thay** phần "rời giữa kỳ" của H7 |
| L6 | Rút hoặc chuyển lớp khi đã đóng | Màn hình duyệt hiện tiền các buổi chưa học; **người duyệt chọn** chuyển về số dư hoặc giữ lại |
| L7 | Học xong | Nút **Kết thúc lớp**: cả lớp thành **Đã hoàn thành**, tách khỏi **Đã rút**. Nợ cũ giữ nguyên |
| L8 | Nút Xin học lại | **Không làm**. Học sinh vào mục Đăng ký học |
| L9 | Trang chi tiết | Lịch, giáo viên, phòng, số buổi đã học, **điểm danh của mình**, **học phí từng kỳ**. Không hiện tên bạn cùng lớp, không hiện số điện thoại giáo viên |

## 2. Hiện có gì, thiếu gì

| Đã có, dùng lại | Còn thiếu |
|---|---|
| Xin rút và chuyển lớp, trung tâm duyệt (`StudentRequest`) | Nút xin rút chỉ nằm trong **thông báo đổi lịch**. Lớp không đổi lịch thì không có nút |
| `GET centers/{c}/my/classes`: lớp đang học ở một trung tâm | Gộp mọi trung tâm, lớp đã rời, chi tiết lớp |
| `GET centers/{c}/my/class-applications`: đơn đã nộp | Rút đơn: đơn chỉ có Chờ duyệt, Đã nhận, Từ chối |
| Phiếu điểm danh theo từng em | Học sinh chưa xem được điểm danh của mình |
| `GET me/tuition`: khoản phải đóng, biên lai | Chưa xem được theo từng lớp |
| H20: chuyển tiền đã giữ về số dư, làm ở trang học phí | Người duyệt đơn rút không được nhắc về tiền |
| Lưu trữ lớp | Phải rút **từng em** trước, nên học xong và bỏ giữa chừng trông như nhau |

## 3. Trạng thái một lớp dưới mắt học sinh

| Trạng thái | Khi nào | Tab | Học sinh làm được |
|---|---|---|---|
| Chờ duyệt | Đơn chưa xử lý | Sắp học | **Rút đơn** |
| Bị từ chối | Trung tâm từ chối | Sắp học | Xem lý do. Nộp lại nếu lớp còn mở |
| Đã nhận, chưa khai giảng | Đã ghi danh, buổi đầu của em chưa bắt đầu | Sắp học | Xem chi tiết, **Xin rút** |
| Đang học | Buổi đầu của em đã bắt đầu | Đang học | Xem chi tiết, **Xin rút**, xin chuyển lớp |
| Đang chờ duyệt rút / chuyển | Có yêu cầu chưa xử lý | Giữ tab cũ, thêm nhãn | Rút lại yêu cầu |
| Đã rút | Rút hoặc chuyển lớp | Đã học | Chỉ xem |
| Đã hoàn thành | Trung tâm kết thúc lớp | Đã học | Chỉ xem |

Quy tắc đi kèm:

- Rút rồi vào lại cùng một lớp: **một thẻ** cho lớp đó, chi tiết ghi từng khoảng thời gian học.
- Đơn bị từ chối hiện **30 ngày**. Nộp lại cùng lớp thì chỉ hiện đơn mới. Lịch sử đầy đủ vẫn ở Đơn của tôi.
- Đơn đã rút không hiện ở Sắp học, chỉ còn trong lịch sử đơn.
- Lớp đã rời chỉ hiện các buổi và điểm danh **trong thời gian em học**.
- Điểm danh chỉ hiện khi phiếu **đã nộp**. Chưa nộp thì ghi "Chưa có điểm danh".
- Lý do rút do nhân viên tự ghi **không** hiện cho học sinh, vì có thể là ghi chú nội bộ.

## 4. Chia đợt

### Đợt 1: xem lớp, rút đơn, xin rút (không đổi cách tính tiền)

**Backend, `Academics`**

| API | Việc |
|---|---|
| `GET me/classes?tab=Current\|Upcoming\|Past&page` | Gộp mọi trung tâm: tên lớp, môn, trung tâm, giáo viên, lịch hằng tuần, buổi kế tiếp, số buổi đã học, trạng thái |
| `GET me/classes/{centerId}/{classId}` | Chi tiết và các khoảng thời gian học |
| `GET me/classes/{centerId}/{classId}/sessions?page` | Từng buổi kèm điểm danh của em |
| `POST centers/{c}/my/class-applications/{id}/cancel` | Rút đơn chờ duyệt |

- Thêm trạng thái `Cancelled` cho đơn. Chỉ số chống trùng chỉ xét đơn đang chờ, nên rút xong nộp lại được. Cần một migration.
- Rút đơn và duyệt đơn dùng **chung khoá**: bấm cùng lúc thì chỉ một bên thành công, bên kia được báo "đơn đã được xử lý".
- Xin rút dùng lại `POST centers/{c}/my/requests` với `kind = Withdrawal`.
- Lớp hoặc đơn không phải của mình trả 404, không lộ là lớp có tồn tại.

**Backend, `Finance`:** `GET me/tuition` đã có. Nếu chưa lọc được theo lớp thì thêm `classId`. `Academics` không đọc dữ liệu tiền; web gọi hai API rồi ghép.

**Web**

- Menu **Lớp học** cạnh Lịch học. Trang `/student/classes` và `/student/classes/{centerId}/{classId}`.
- Nút lùi theo `docs/BACK-NAVIGATION.md` trong repo web. Chi tiết là trang mới; đổi tab thì không thêm bước.
- Đơn ở Sắp học không có trang chi tiết riêng, chỉ có thẻ và nút Rút đơn.
- Hộp Xin rút nói rõ em sẽ nghỉ **ngay khi được duyệt**.

**Xong khi:** em học ở 2 trung tâm thấy đủ lớp; rút đơn đang chờ rồi nộp lại được; em khác không mở được chi tiết; xin rút từ trang lớp đi hết luồng duyệt.

### Đợt 2: tiền khi rút và chuyển lớp (L5, L6)

Chỉ làm **sau khi test xong luồng thanh toán**, vì đợt này đổi kết quả trong `HUONG-DAN-TEST-LUONG-THANH-TOAN.md`.

Ví dụ kỳ 800.000đ, 8 buổi, em học 3 buổi rồi rút:

| | Hiện nay | Sau Đợt 2 |
|---|---|---|
| Chưa đóng | Nợ 0đ | Nợ **800.000đ** |
| Đóng dở 300.000đ | Giữ 300.000đ, hết nợ | Nợ tiếp **500.000đ** |
| Đóng đủ, chọn giữ lại | Giữ 800.000đ | Giữ 800.000đ |
| Đóng đủ, chọn trả phần chưa học | Phải tự sang trang học phí | **500.000đ** về số dư ngay khi duyệt |
| Rút trước buổi đầu | Không nợ | Không nợ |

- `TuitionCharge.EndEarly` giữ nguyên số phải đóng khi em đã học ít nhất một buổi, thay vì hạ xuống bằng số đã đóng.
- Chỉ áp dụng cho lần rút **từ ngày cập nhật trở đi**. Các khoản đã đóng lại theo luật cũ không bị mở lại thành nợ.
- Rút rồi vào lại (H21): khoản cũ chưa đóng phải được đóng lại khi lập khoản mới, để không thu hai lần cho cùng một kỳ.
- Người duyệt thấy: đã học mấy buổi, đã đóng bao nhiêu, phần chưa học bao nhiêu tiền. Bắt buộc chọn **giữ lại** hoặc **chuyển về số dư**, không chọn sẵn.
- Lựa chọn lưu cùng lúc với việc duyệt (người chọn, lúc nào, lý do). `Finance` đọc lựa chọn đó khi đóng kỳ. Như vậy không có chuyện đã duyệt rút mà bước tiền bị hỏng giữa chừng.
- Số dư tự trả các khoản đang nợ trước. Muốn lấy tiền về thì tạo yêu cầu hoàn như hiện nay, chủ duyệt.
- Hộp Xin rút của học sinh báo trước: "Kỳ này còn nợ 800.000đ. Rút lớp vẫn phải đóng đủ kỳ này."
- Sửa H7, H20, H21 và ví dụ mục 2 trong `HOC-PHI.md`, sửa bản test thanh toán.

**Xong khi:** mọi dòng trong bảng trên có bài test tự động; thêm test chuyển lớp, vào lại trong kỳ, rút và thu tiền cùng lúc.

### Đợt 3: kết thúc lớp và xem giá (L7, L3)

**Kết thúc lớp** (chủ, quản lý):

- Còn buổi chưa diễn ra thì từ chối và chỉ rõ các buổi đó.
- Cho xem trước: bao nhiêu em hoàn thành, còn nợ bao nhiêu, còn bao nhiêu đơn đang chờ. Xác nhận rồi mới làm.
- Ghi danh có thêm kiểu kết thúc: **Hoàn thành**, **Rút**, **Chuyển lớp**. Dữ liệu cũ xếp vào Rút, vì không đủ căn cứ để đoán.
- Nợ cũ giữ nguyên, không lập kỳ mới. Lớp được lưu trữ luôn.
- Đơn xin vào và yêu cầu đang chờ của lớp tự đóng, lý do "Lớp đã kết thúc".
- Bấm nhầm thì mở lại được trong 7 ngày, các em trở lại trạng thái cũ.

**Xem giá:** lớp đang tuyển hiện học phí một kỳ và số phải đóng nếu vào hôm nay. Trung tâm có công tắc "Hiện học phí khi đăng ký", **mặc định tắt**, để bản cập nhật không tự công khai giá. Lớp chưa đặt giá ghi "Liên hệ trung tâm". Số tiền lúc đăng ký là tạm tính; số chính thức tính vào ngày được nhận.

## 5. Mặc định đề xuất, báo lại nếu muốn đổi

| # | Nội dung | Mặc định |
|---|---|---|
| M1 | Đơn bị từ chối hiện bao lâu | 30 ngày |
| M2 | Công tắc hiện giá | Tắt |
| M3 | Mở lại lớp đã kết thúc | Trong 7 ngày |
| M4 | Lớp đầy khi đơn đang chờ | Giữ đơn chờ như hiện nay. Chưa làm danh sách chờ |
| M5 | Phần "yêu cầu đã gửi" | Không có trong chi tiết lớp (L9). Chỉ hiện nhãn "Đang chờ duyệt rút" để em không gửi hai lần; danh sách đầy đủ vẫn ở trang Lịch học |

## 6. Còn phải chốt trước Đợt 2

Ba câu này phát sinh từ L5. Đợt 1 không phụ thuộc vào chúng.

| # | Tình huống | Đề xuất |
|---|---|---|
| K1 | **Chuyển lớp khi chưa đóng.** Thu đủ kỳ ở lớp cũ rồi tính thêm lớp mới thì em trả gần hai lần trong một tháng | Chuyển lớp: lớp cũ chỉ thu các buổi đã học. Rút hẳn mới thu đủ kỳ |
| K2 | **Trung tâm chủ động rút em**, ví dụ xếp nhầm lớp hoặc giáo viên nghỉ | Người bấm rút chọn: thu đủ kỳ, hoặc chỉ thu các buổi đã học và ghi lý do |
| K3 | **Chưa đóng thì nợ cả kỳ, đã đóng lại có thể được trả phần chưa học.** Em đóng đúng hạn và em chưa đóng bị đối xử khác nhau | Người duyệt được trừ phần chưa học cho **cả hai**. Mặc định vẫn là thu đủ |

## 7. Rủi ro

| Rủi ro | Cách chặn |
|---|---|
| Phụ huynh bất ngờ vì rút rồi vẫn nợ cả kỳ | Báo số tiền trước khi gửi đơn và trong email duyệt |
| Đổi luật làm khoản cũ thành nợ | Chỉ áp dụng từ ngày cập nhật, có test riêng |
| Học sinh xem được lớp của em khác | Mọi API lọc theo tài khoản đang đăng nhập, có test |
| Duyệt rút nhưng bước tiền hỏng | Lưu lựa chọn cùng lúc với việc duyệt |
