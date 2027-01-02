# Bản test luồng thanh toán trước khi nối SePay thật

Dùng trung tâm **Ánh Trăng** trên máy của bạn, với dữ liệu mới hoàn toàn. Tiền là tiền giả: một trang **SePay giả lập** đóng vai ngân hàng và SePay, nên thử được cả những tình huống xấu.

| Phần | Làm gì | Khoảng |
|---|---|--:|
| 1 | Chuẩn bị | 15 phút |
| 2 | Đặt học phí | 5 phút |
| 3 | Tiền mặt, huỷ biên lai, hoàn tiền | 25 phút |
| 4 | Nối SePay, chế độ **Chạy thử** | 15 phút |
| 5 | Chế độ **Tự động** | 30 phút |
| 6 | Khoản không rõ của ai, gán nhầm | 20 phút |
| 7 | Sự cố và kẻ xấu | 20 phút |
| 8 | Nạp trước, số dư tự trừ kỳ mới | 10 phút |
| 9 | Kiểm tổng, dọn dẹp | 10 phút |

- Làm **đúng thứ tự**: phần sau dùng số liệu của phần trước.
- Các số tiền đúng đến hết **11/01/2027**. Từ 12/01 lớp Văn quá hạn, từ 14/01 lớp Toán sang kỳ 2.
- Các số ở cột "Mong đợi" đã được chạy thử ngày 02/01 trên bản sao dữ liệu, theo đúng thứ tự này.
- Dòng **Cải tiến** dưới mỗi bảng cho biết bước đó đang kiểm tra điều gì đã được làm tốt hơn.
- Kết quả khác "Mong đợi": đừng sửa cho khớp. Ghi lại theo mẫu ở mục 11.

## 1. Chuẩn bị

### 1.1. Khởi động

1. PostgreSQL phải đang chạy. Nếu chưa, mở PowerShell quyền Administrator:

```powershell
Start-Service postgresql-x64-18
```

2. Cho Worker lấy giao dịch từ SePay giả lập:

```powershell
dotnet user-secrets set "Sepay:ApiBaseUrl" "http://localhost:5301/v2/" --project D:\Project\QuanLyDayThem\backend\src\Hosts\TutorManagement.Worker
```

3. Mở SePay giả lập. Giữ cửa sổ này mở suốt buổi test:

```powershell
node D:\Project\QuanLyDayThem\backend\tools\sepay-gia-lap\sepay-gia-lap.mjs
```

4. Visual Studio: **Build → Rebuild Solution**, rồi chạy **API** và **Worker**.
5. Web: nếu chưa chạy thì chạy lệnh dưới.

```powershell
npm --prefix D:\Project\QuanLyDayThemFE run dev
```

6. Mở hai trang: app ở `http://localhost:3000`, SePay giả lập ở `http://localhost:5301`.

### 1.2. Tài khoản

**Người của trung tâm**

| Tên đăng nhập | Vai trò | Dùng để |
|---|---|---|
| `moonlit` | Chủ trung tâm (mật khẩu riêng của bạn) | Nối SePay, duyệt hoàn tiền |
| `atquanly` | Quản lý | Đặt học phí, huỷ biên lai |
| `atnhanvien` | Nhân viên | Thu tiền, gán chuyển khoản |

**Học sinh** (đăng nhập để xem nợ, lấy mã QR)

| Học sinh | Tên đăng nhập | Lớp | Dùng ở bước |
|---|---|---|---|
| **An** (Nguyễn Văn An) | `athocsinh1` | Toán, Anh | 8.1, 8.5 |
| **Bình** (Trần Thị Bình) | `athocsinh2` | Toán, Anh | 3.9, 3.10 |
| **Châu** (Lê Minh Châu) | `athocsinh3` | Toán, vào giữa kỳ (28/12) | 5.3 |
| **Hạ** (Lâm Tri Hạ) | `athocsinh4` | Văn | 4.5 |
| **T** (Nguyễn Thị T) | `athocsinh5` | Văn | 5.4 |
| **Dũng** (Đỗ Văn Dũng) | không có tài khoản | Văn | Nhân viên lấy mã giúp ở 5.6 |

Không cần nhớ số: từ đây về sau, bước nào cũng ghi tên học sinh kèm tên đăng nhập trong ngoặc.

Mật khẩu chung của các tài khoản `at…` nằm ở mục 5.3 của file `HUONG-DAN-TEST-THANH-TOAN.md`. File đó chỉ có trên máy bạn, không đưa lên GitHub. Mỗi vai trò nên mở một cửa sổ ẩn danh riêng.

### 1.3. Dữ liệu lúc bắt đầu

Mã học sinh từ HS-000001 đến HS-000006, theo đúng thứ tự trong bảng trên.

- **Toán** mở 14/12, **Văn** mở 28/12, đều học T2 và T5. **Anh** chưa có buổi nào.
- Chưa lớp nào có học phí, chưa có biên lai, chưa nối SePay.
- Tài khoản nhận tiền là tài khoản giả: Vietcombank `0000000002`, tên ANH TRANG TEST. Hạn đóng 14 ngày.

---

## 2. Đặt học phí · **Quản lý** (`atquanly`) · Học phí → Học phí lớp

| # | Làm | Mong đợi |
|---|---|---|
| 2.1 | Toán → **Đặt học phí** → 1 tháng, `800000` → **Xem trước** | Châu **400.000đ** (4/8 buổi); An, Bình 800.000đ và **đã quá hạn**. Tổng 2.000.000đ. Chưa lưu gì |
| 2.2 | **Xác nhận** | An, Bình, Châu có khoản thu |
| 2.3 | Văn → 1 tháng, `800000` → Xem trước → Xác nhận | Hạ, T, Dũng mỗi em 800.000đ |
| 2.4 | Anh → 1 tháng, `400000` → Xem trước → Xác nhận | Chưa có khoản thu, vì lớp chưa có buổi học |

**Kiểm:** còn phải thu **4.400.000đ**, quá hạn **1.600.000đ** của 2 học sinh.

> **Cải tiến:** xem trước từng học sinh phải đóng bao nhiêu rồi mới lưu, nên gõ nhầm số 0 là thấy ngay.

---

## 3. Tiền mặt, huỷ biên lai, hoàn tiền

### 3A. Thu tiền mặt · **Nhân viên** (`atnhanvien`) · Học phí → Công nợ → Thu tiền

| # | Làm | Mong đợi |
|---|---|---|
| 3.1 | An: `500000`, Tiền mặt, bấm **Ghi biên lai** hai lần thật nhanh | Chỉ **một** biên lai PT-000001. An còn nợ **300.000đ** |
| 3.2 | Bình: `1000000`, Tiền mặt | PT-000002. Hết nợ, số dư **200.000đ** |
| 3.3 | Xem bảng **Số dư học phí** của Bình | Hai dòng: nộp +1.000.000đ, trừ học phí −800.000đ, có tên người làm |

> **Cải tiến:** mỗi lần bấm thu có một mã riêng, nên bấm đúp hay mạng chập chờn cũng không ra hai biên lai. Mỗi em có số dư riêng, mọi lần cộng trừ đều có dòng lịch sử.

### 3B. Huỷ biên lai

| # | Ai | Làm | Mong đợi |
|---|---|---|---|
| 3.4 | **Nhân viên** (`atnhanvien`) | Tab **Biên lai**, tìm nút Huỷ | Không có |
| 3.5 | **Quản lý** (`atquanly`) | Huỷ PT-000002, lý do `Thu nhầm người`, **gõ sai mật khẩu** | Bị từ chối, biên lai còn nguyên |
| 3.6 | **Quản lý** (`atquanly`) | Làm lại, gõ đúng mật khẩu | Ghi "Đã huỷ" kèm lý do, **không biến mất**. Bình nợ lại 800.000đ, số dư 0đ |
| 3.7 | — | Mở hộp thư của chủ | "Biên lai PT-000002 đã bị huỷ: 1.000.000đ", có tên người huỷ |
| 3.8 | **Nhân viên** (`atnhanvien`) | Thu lại Bình `1000000`, Tiền mặt | PT-000003, số dư 200.000đ |

> **Cải tiến:** huỷ tiền phải nhập lại mật khẩu, nên người mượn máy đang mở sẵn không huỷ được. Chủ luôn nhận email, và biên lai chỉ bị đánh dấu huỷ chứ không bị xoá.

### 3C. Hoàn tiền

| # | Ai | Làm | Mong đợi |
|---|---|---|---|
| 3.9 | **Bình** (`athocsinh2`) | Học phí → **Xin hoàn** `300000` | Bị chặn: vượt số dư |
| 3.10 | **Bình** (`athocsinh2`) | Xin hoàn `150000`, chuyển khoản, số tài khoản bất kỳ, lý do `Gia đình cần dùng` | HT-000001. Số dư dùng được còn **50.000đ**, đang giữ 150.000đ |
| 3.11 | **Quản lý** (`atquanly`) | Tab **Hoàn tiền** | Thấy yêu cầu nhưng không có nút Duyệt |
| 3.12 | **Chủ** (`moonlit`) | **Duyệt**, gõ sai mật khẩu, rồi gõ đúng | Sai: từ chối. Đúng: đã duyệt |
| 3.13 | **Chủ** (`moonlit`) | **Trả tiền** → nhập mật khẩu → **Tôi đã trả tiền** | Xong. Không cần chuyển tiền thật |

**Kiểm:** còn phải thu **3.100.000đ**, đã thu **1.500.000đ**, đã hoàn 150.000đ, số dư đang giữ hộ **50.000đ**.

> **Cải tiến:** tiền xin hoàn bị giữ lại ngay, nên không thể vừa xin hoàn vừa dùng đóng học phí. Chỉ chủ mới duyệt và trả, cả hai lần đều cần mật khẩu. Yêu cầu để lâu chưa trả sẽ được nhắc qua email.

---

## 4. Nối SePay, chế độ Chạy thử

### 4A. Kết nối · **Chủ** (`moonlit`) · Học phí → Thanh toán tự động

| # | Làm | Mong đợi |
|---|---|---|
| 4.1 | Xem ô **Chế độ** | "Tự động (cần chạy thử trước)" bị khoá |
| 4.2 | Chọn **Chạy thử**. Chép **API token** và **Secret Key** từ trang SePay giả lập. Gõ **sai mật khẩu** | Bị từ chối, chưa nối |
| 4.3 | Gõ đúng mật khẩu → **Kết nối** | Chế độ hiện tại: Chạy thử. Chủ nhận email "Cấu hình thanh toán SePay vừa thay đổi" |
| 4.4 | Bấm **Chép** địa chỉ webhook → dán vào SePay giả lập → **Lưu địa chỉ** | Nhật ký: "Đã lưu địa chỉ webhook" |

> **Cải tiến:** không thể bật Tự động ngay khi chưa thử. Token và Secret Key được mã hoá, lưu rồi không ai xem lại được. Mọi thay đổi đều báo cho chủ.

### 4B. Máy ghi nháp, người vẫn ghi tay

| # | Ai | Làm | Mong đợi |
|---|---|---|---|
| 4.5 | **Hạ** (`athocsinh4`) | Học phí, chép dòng **Nội dung** dưới mã QR | Dạng `HPxxxxxxxxx HOC PHI`, 800.000đ |
| 4.6 | SePay giả lập | Chuyển `800000`, dán nội dung vừa chép | Nhật ký: "API trả 200" |
| 4.7 | **Quản lý** (`atquanly`) | Tab **Chuyển khoản → Tất cả** | Có khoản 800.000đ. Hạ **vẫn nợ** |
| 4.8 | **Nhân viên** (`atnhanvien`) | Thu Hạ `800000`, **Chuyển khoản** | PT-000004, Hạ hết nợ |
| 4.9 | SePay giả lập | Chuyển `250000`, nội dung `mua sach` | API trả 200 |
| 4.10 | **Chủ** (`moonlit`) | Thanh toán tự động → **So sánh chạy thử** → Xem | 800.000đ: **Khớp**. 250.000đ: **Cả hai không ghi**. Kết luận "Máy và người ghi khớp nhau" |

> **Cải tiến:** trước khi giao tiền cho máy, bạn so được máy định ghi cho ai với người đã ghi cho ai. Với SePay thật, chỉ bật Tự động khi bảng này khớp nhiều ngày liền.

---

## 5. Chế độ Tự động

**Chủ** (`moonlit`) → Thanh toán tự động → chọn **Tự động** → nhập mật khẩu → **Lưu**. Tiền thường được ghi trong khoảng **10 giây** sau khi chuyển; bấm **Làm mới** để xem.

| # | Làm | Mong đợi |
|---|---|---|
| 5.1 | Tab Chuyển khoản → **Bỏ qua** | Hai khoản ở phần 4 nằm đây, lý do "Trước khi bật Tự động" |
| 5.2 | **Nhân viên** (`atnhanvien`) mở Thu tiền của An, chọn **Chuyển khoản** | Chỉ hiện mã QR, **không còn** ô ghi tay |
| 5.3 | **Đúng tiền.** Đăng nhập **Châu** (`athocsinh3`), lấy mã QR, chuyển `400000` | PT-000005 tự có, người thu "Tự động (SePay)". Châu hết nợ và nhận email |
| 5.4 | **Mất webhook.** Đăng nhập **T** (`athocsinh5`), lấy mã QR, **bỏ tick** "Gửi webhook", chuyển `800000` | T chưa được ghi |
| 5.5 | **Quản lý** (`atquanly`) → Thanh toán tự động → **Lấy giao dịch ngay** (hoặc chờ tối đa 5 phút) | PT-000006, T hết nợ |
| 5.6 | **Đóng thiếu.** **Nhân viên** (`atnhanvien`) mở Thu tiền của Dũng → Chuyển khoản, chép nội dung, chuyển `500000` | PT-000007. Dũng còn nợ **300.000đ** |
| 5.7 | **Đóng thừa.** Dùng lại **đúng nội dung đó**, chuyển thêm `500000` | PT-000008: 300.000đ trả nợ, **200.000đ** vào số dư |
| 5.8 | **Webhook lặp.** SePay giả lập → mục Giao dịch → khoản 500.000đ vừa rồi → **Gửi lại webhook** 3 lần | Không thêm biên lai, số dư Dũng vẫn 200.000đ |

**Kiểm:** còn phải thu **300.000đ** (của An), đã thu **4.500.000đ**, số dư đang giữ hộ **250.000đ**.

> **Cải tiến:**
> - 5.1: khoản đã ghi tay không bị máy ghi lần hai khi đổi chế độ.
> - 5.2: không thể vừa để máy ghi vừa ghi tay cùng một khoản.
> - 5.3: webhook chỉ là "chuông cửa". Nghe chuông, hệ thống tự hỏi SePay xem có tiền thật không rồi mới ghi.
> - 5.5: chuông không kêu thì tiền vẫn không mất.
> - 5.6, 5.7: ghi đúng số tiền thật nhận, không phải số trên mã.
> - 5.8: SePay gửi lại bao nhiêu lần cũng chỉ ghi một lần.

---

## 6. Khoản không rõ của ai, gán nhầm

Xem ở Học phí → **Chuyển khoản → Cần xử lý**.

| # | Làm | Mong đợi |
|---|---|---|
| 6.1 | **Không có mã.** Chuyển `300000`, nội dung `Nguyen Van An dong tien hoc` | "Chưa rõ của ai · Không có mã". **Không** tự ghi dù có tên An |
| 6.2 | **Nhân viên** (`atnhanvien`) → **Gán** → chọn An → Gán và tạo biên lai | PT-000009. An hết nợ, còn phải thu **0đ** |
| 6.3 | **Hai mã.** Chuyển `100000`, nội dung gồm mã của Châu (5.3) và mã của Dũng (5.6) cách nhau dấu cách | "Nhiều mã / nhiều học sinh" |
| 6.4 | **Nhân viên** (`atnhanvien`) xem khoản đó | Có nút Gán, không có nút Bỏ qua |
| 6.5 | **Quản lý** (`atquanly`) → **Bỏ qua**, lý do `Hoàn lại cho phụ huynh` → tab Bỏ qua → **Mở lại**, lý do `Bấm nhầm` → Bỏ qua lần nữa | Khoản về lại hàng chờ rồi lại Bỏ qua |
| 6.6 | **Gõ sai mã.** Chuyển `120000`, nội dung là mã của Châu nhưng **đổi ký tự cuối** | "Mã sai hoặc không có". Sau đó Bỏ qua khoản này |
| 6.7 | **Nghi trùng.** SePay giả lập → khoản 400.000đ của Châu → **Tạo bản trùng** | "Nghi trùng", không tự ghi |
| 6.8 | **Quản lý** (`atquanly`) xem khoản đó, rồi **Chủ** (`moonlit`) bấm **Là bản trùng**, lý do `Đã xem sao kê` | Chỉ chủ có nút. Châu không đổi |
| 6.9 | **Gán nhầm.** **Quản lý** (`atquanly`) huỷ PT-000005, lý do `Gán nhầm` | Châu nợ lại 400.000đ. Khoản chuyển khoản tự về "Cần xử lý", ghi "Biên lai đã huỷ" |
| 6.10 | **Nhân viên** (`atnhanvien`) → Gán lại cho Châu | PT-000010, Châu hết nợ |

**Kiểm:** còn phải thu **0đ**, đã thu **4.800.000đ**, số dư đang giữ hộ **250.000đ**.

> **Cải tiến:**
> - 6.1, 6.3: hệ thống không đoán theo tên hay số tiền. Không chắc thì để người quyết.
> - 6.5: bấm nhầm Bỏ qua thì mở lại được, không mất khoản tiền.
> - 6.6: mã có ký tự kiểm tra, nên gõ sai một ký tự không rơi vào học sinh khác.
> - 6.7: cùng một mã giao dịch ngân hàng xuất hiện hai lần thì giữ lại chờ chủ xem.
> - 6.9: huỷ biên lai không làm mất tiền đã vào tài khoản.

---

## 7. Sự cố và kẻ xấu · trang SePay giả lập, mục 3

| # | Làm | Mong đợi |
|---|---|---|
| 7.1 | **Gửi 6 webhook sai chữ ký** | 6 lần API trả **401**. Trang Thanh toán tự động đếm "sai chữ ký: 6 lần". Trong khoảng 2 phút chủ nhận email "Nhiều webhook sai chữ ký" |
| 7.2 | **Gửi webhook hỏng** | API vẫn trả lời, không bị sập |
| 7.3 | **Gửi 12 webhook giả ký đúng (lộ khoá)** | API trả 200 nhưng **không có đồng nào** được ghi. Sau 10 đến 15 phút chủ nhận email "Nhiều webhook báo tiền nhưng SePay không có giao dịch", khuyên đổi Secret Key. Làm tiếp, không cần ngồi chờ |
| 7.4 | **Bật/tắt SePay sập**, rồi lấy nội dung chuyển khoản cũ của T (5.4), chuyển `150000` | Trang Thanh toán tự động báo "Lần lấy giao dịch gần nhất bị lỗi". T chưa được ghi |
| 7.5 | **Bật/tắt SePay sập** lần nữa → **Quản lý** (`atquanly`) **Lấy giao dịch ngay** | Hết báo lỗi. T có PT-000011 và số dư **150.000đ** |
| 7.6 | Khoản 300.000đ của An → **Sửa trong sổ SePay** | Biên lai của An **không đổi**. Để máy chạy qua 2:00 sáng, đối chiếu đêm sẽ thấy và chủ nhận email "SePay đổi dữ liệu giao dịch đã ghi" |

**Kiểm:** đã thu **4.950.000đ**, số dư đang giữ hộ **400.000đ**, còn phải thu 0đ.

> **Cải tiến:**
> - 7.1, 7.3: chữ ký chặn người lạ. Ngay cả khi lộ khoá, kẻ xấu cũng chỉ bấm được chuông, không tạo được tiền. Chủ được báo để đổi khoá.
> - 7.2: trước đây một ký tự hỏng trong webhook làm hỏng cả lần đối chiếu. Lỗi này đã sửa.
> - 7.4, 7.5: SePay sập thì tiền đến muộn chứ không mất.
> - 7.6: mỗi đêm hệ thống so lại sổ của mình với sổ SePay.

Email cảnh báo có câu "Xem và đánh dấu đã xem ở Học phí → Thanh toán tự động", nhưng web **chưa có** màn hình cảnh báo. Đây là thiếu sót đã biết, không cần ghi lỗi.

**Sổ webhook không sửa được (không bắt buộc).** Trong pgAdmin, chạy hai câu sau ở database `tutor_management`. Cả hai phải báo lỗi **refused**:

```sql
UPDATE finance.payment_webhook_deliveries SET signature = 'x';
DELETE FROM finance.balance_entries;
```

> **Cải tiến:** mọi webhook được lưu nguyên văn kèm chữ ký. Sổ webhook và lịch sử số dư bị khoá ngay trong database, nên không sửa lén được.

---

## 8. Nạp trước, số dư tự trừ kỳ mới

| # | Ai | Làm | Mong đợi |
|---|---|---|---|
| 8.1 | **An** (`athocsinh1`) | Học phí → **Nạp trước** `200000` → Tạo mã QR, chép nội dung | Có mã QR riêng |
| 8.2 | SePay giả lập | Chuyển `200000` với nội dung đó | PT-000012, An có số dư **200.000đ** |
| 8.3 | **Quản lý** (`atquanly`) | Lịch dạy → **Thêm buổi lẻ** cho lớp **Anh**, hôm nay, giờ nào còn trống | Lớp Anh bắt đầu kỳ 1 |
| 8.4 | **Quản lý** (`atquanly`) | Học phí → Công nợ | An còn nợ **200.000đ** (400.000đ trừ số dư 200.000đ). Bình còn nợ **350.000đ** (trừ 50.000đ) |
| 8.5 | **An** (`athocsinh1`) | Xem bảng Số dư học phí | Có dòng "Trừ học phí Anh", email "Đã trừ số dư học phí" |

> **Cải tiến:** đóng thừa hay nạp trước đều tự trừ vào kỳ sau, học sinh tự xem được từng lần trừ.

---

## 9. Kiểm tổng, dọn dẹp

### 9.1. Cộng lại xem có khớp từng đồng

| | Số tiền |
|---|--:|
| Đã thu tháng này | **5.150.000đ** |
| Trừ đã hoàn | 150.000đ |
| Trừ số dư đang giữ hộ (Dũng 200.000đ, T 150.000đ) | 350.000đ |
| **Bằng: đã trừ vào học phí** | **4.650.000đ** |
| Cộng còn phải thu (An 200.000đ, Bình 350.000đ) | 550.000đ |
| **Bằng: tổng học phí các lớp** (2.000.000 + 2.400.000 + 800.000) | **5.200.000đ** |

### 9.2. Trả cấu hình về như cũ

Tắt Worker và SePay giả lập, rồi chạy:

```powershell
dotnet user-secrets set "Sepay:ApiBaseUrl" "https://userapi-sandbox.sepay.vn/v2/" --project D:\Project\QuanLyDayThem\backend\src\Hosts\TutorManagement.Worker
```

### 9.3. Muốn test lại từ đầu

Tắt API và Worker, chạy lệnh dưới, chọn bản có tên **san-sang-test-thanh-toan**, gõ `DONG Y`. Mọi dữ liệu sau bản đó sẽ mất. Trên SePay giả lập, bấm **Xoá mọi giao dịch giả**.

```powershell
powershell -ExecutionPolicy Bypass -File D:\Project\QuanLyDayThem\backend\scripts\khoi-phuc-db.ps1
```

### 9.4. Những cải tiến không thử bằng tay được

| Cải tiến | Đã kiểm bằng |
|---|---|
| Hai người cùng thu, cùng huỷ một lúc | Bài test tự động chạy song song |
| Database bận: báo "thử lại" sau 10 giây thay vì treo | Bài test tự động |
| Giới hạn số webhook mỗi phút từ một địa chỉ | Bài test tự động |

## 10. Trước khi nối SePay thật

- [ ] Phần 2 đến 9 đều đúng như mong đợi.
- [ ] **Sao lưu database tự động** (việc A6) đã chạy và đã thử khôi phục được.
- [ ] **Khoá bí mật** (việc A7) đã chuyển sang Docker secrets.
- [ ] Máy chủ có địa chỉ `https` mà SePay gọi tới được. `Sepay:ApiBaseUrl` để trống là dùng SePay thật.
- [ ] Làm theo `HUONG-DAN-KET-NOI-SEPAY.md`, bắt đầu bằng **Chạy thử** với tiền thật, số nhỏ.
- [ ] Bảng So sánh chạy thử khớp nhiều ngày liền rồi mới bật **Tự động**.

SePay giả lập không thay được lần thử với SePay thật: cần xác nhận lại webhook thật, ngân hàng thật và thời gian tiền đến.

## 11. Khi gặp vấn đề

| Hiện tượng | Xử lý |
|---|---|
| SePay giả lập báo "không gọi được API" | API chưa chạy, hoặc không ở cổng 5217 |
| API trả 401 với giao dịch thường | Secret Key đã dán khác với trang giả lập. Dán lại ở Thanh toán tự động |
| API trả 404 | Địa chỉ webhook cũ. Chép lại rồi **Lưu địa chỉ** |
| API trả 200 nhưng không có tiền | Worker chưa chạy, chưa làm bước 1.1.2, hoặc dán sai API token |
| Không có email | Worker chưa chạy, hoặc thư nằm trong Spam |

Mẫu ghi lỗi:

```
Bước:
Đăng nhập bằng:
Đã bấm gì:
Thấy gì (kèm ảnh, mã tra cứu nếu có):
Mong đợi gì:
```
