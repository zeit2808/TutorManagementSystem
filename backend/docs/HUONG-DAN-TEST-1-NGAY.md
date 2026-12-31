# Bản test toàn bộ hệ thống trong 1 ngày (T5 31/12/2026)

Dùng trung tâm **Ánh Trăng** trên máy local. Làm hết trong **hôm nay**, không phải chờ sang ngày khác.

| Phần | Làm gì | Khoảng |
|---|---|--:|
| 1 | Chuẩn bị | 15 phút |
| 2 | Giáo viên điểm danh | 5 phút |
| 3 | Học phí, thu tiền, số dư | 60 phút |
| 4 | Chuyển lớp, học sinh mới, nghỉ học | 30 phút |
| 5 | Lịch dạy, đăng ký online, link mời | 45 phút |
| 6 | Lương giáo viên | 30 phút |
| 7 | Hoàn tiền | 20 phút |
| 8 | **Kỳ học phí mới bắt đầu ngay hôm nay** | 15 phút |
| 9 | Thành viên, tài khoản, trung tâm mới, điện thoại | 60 phút |

- Làm **đúng thứ tự**: phần sau dùng dữ liệu của phần trước.
- **Phần 2 đến 8 phải xong trước 0:00 tối nay.** Sang 01/01 lớp Toán vào kỳ 2, các số tiền sẽ khác. Phần 9 để hôm sau cũng được.
- Các con số học phí, số dư, hoàn tiền và lương đã được chạy thử sáng 31/12 trên bản sao dữ liệu của bạn, theo đúng thứ tự dưới đây.
- Kết quả khác "Mong đợi": đừng sửa bừa cho khớp. Ghi lại theo mẫu ở mục 12 rồi làm tiếp.

**Dữ liệu đã chỉnh sẵn cho hôm nay (không phải làm lại):**

- Buổi **Văn** tối 30/12 đã dời sang **07:00–08:30 sáng nay**, để giáo viên có buổi điểm danh thật trong ngày.
- Khoản quá hạn của **Châu** được đánh dấu "chưa nhắc", để hôm nay thấy được email nhắc nợ.

## 1. Chuẩn bị

### 1.1. Khởi động

Database đã nâng cấp, **không phải chạy DbMigrator**.

1. PostgreSQL phải đang chạy. Nếu chưa, mở PowerShell quyền Administrator: `Start-Service postgresql-x64-18`.
2. Sao lưu:

```powershell
powershell -ExecutionPolicy Bypass -File D:\Project\QuanLyDayThem\backend\scripts\sao-luu-db.ps1 -Ten bat-dau-test
```

3. Visual Studio: **Build → Rebuild Solution**, rồi chạy **API** và **Worker**. Thiếu Worker thì không có email và không có nhắc nợ.
4. FE: nếu chưa chạy thì chạy lệnh dưới, rồi mở `http://localhost:3000`.

```powershell
npm --prefix D:\Project\QuanLyDayThemFE run dev
```

5. *Kiểm tra đúng bản mới:* `moonlit` → **Học phí** phải có tab **Hoàn tiền**.
6. *Email nhắc nợ:* vài phút sau khi Worker chạy, Gmail của bạn nhận **một** thư "Nhắc học phí quá hạn" gửi cho Châu, ghi còn **400.000đ**, hạn 22/12. Tắt rồi mở lại Worker: **không** có thư thứ hai.

### 1.2. Tài khoản

| Đăng nhập | Vai trò |
|---|---|
| `admin` | Quản trị nền tảng (mật khẩu riêng của bạn) |
| `moonlit` | Chủ trung tâm Ánh Trăng (mật khẩu riêng của bạn) |
| `atquanly` | Quản lý |
| `atnhanvien` | Nhân viên |
| `atgiaovien` | Giáo viên "Phạm Giáo Viên" |
| `athocsinh1` … `athocsinh5` | An, Bình, Châu, Hạ, T (tên đầy đủ ở mục 1.3) |

- Mật khẩu chung của các tài khoản `at…` ở mục 5.3 của file `D:\Project\QuanLyDayThem\.claude\worktrees\system-architecture-review-1b0889\backend\docs\HUONG-DAN-TEST-THANH-TOAN.md`. File đó chỉ có trên máy bạn, không đưa lên GitHub.
- Email của các tài khoản này đều về Gmail của bạn, dạng `<gmail>+<tên đăng nhập>@gmail.com`.
- Mỗi vai trò mở một cửa sổ ẩn danh hoặc một trình duyệt riêng.

### 1.3. Trạng thái xuất phát

Mục **Học sinh** có đúng **5 em**. Trong bản này gọi tắt bằng tên:

| Gọi tắt | Tên trong app | Mã | Đăng nhập | Đang học lớp |
|---|---|---|---|---|
| An | Nguyễn Văn An | HS-000001 | `athocsinh1` | Toán |
| Bình | Trần Thị Bình | HS-000002 | `athocsinh2` | Toán |
| Châu | Lê Minh Châu | HS-000007 | `athocsinh3` | Toán |
| Hạ | Lâm Tri Hạ | HS-000008 | `athocsinh4` | Văn |
| T | Nguyễn Thị T | HS-000010 | `athocsinh5` | Lý |

- **Dũng (Đỗ Văn Dũng) chưa có lúc này.** Bạn tự tạo em ở bước **4B**, từ đó trung tâm có 6 em. Dũng không có tài khoản đăng nhập.
- **Hạ có hai tên.** Đăng nhập `athocsinh4` thì tên tài khoản hiện là **Phạm Thu Hà**, còn hồ sơ ở trung tâm (Học sinh, Công nợ, Điểm danh) là **Lâm Tri Hạ**. Cùng một em, bản này gọi là **Hạ**.
- Mã bị nhảy số vì các hồ sơ thử cũ đã lưu trữ. Bỏ qua.

Mở `atquanly` → **Học phí** → **Công nợ** → **Tất cả**, phải thấy đúng 5 dòng:

| Học sinh | Lớp · kỳ | Phải đóng | Hạn |
|---|---|---|---|
| An | Toán kỳ 1 | 800.000 | 08/12 |
| Bình | Toán kỳ 1 | 800.000 | 08/12 |
| Châu | Toán kỳ 1 (vào giữa kỳ 4/8) | 400.000 | 22/12 |
| Hạ | Văn kỳ 1 | 800.000 | 02/01 |
| T | Lý kỳ 2 | 800.000 | 17/12 |

Còn phải thu **3.600.000đ**, quá hạn **2.800.000đ**. Số khác thì những bước sau sẽ lệch: ghi lại số bạn thấy trước khi làm.

### 1.4. Lịch học

| Lớp | Giờ | Buổi vừa qua | Buổi sắp tới |
|---|---|---|---|
| Toán (mở 01/12) | T3, T6 · 18:00–19:30 | T3 29/12, chưa điểm danh | T3 05/01 |
| Lý (mở 10/11) | T3, T5 · 19:45–21:15 | T3 29/12, chưa điểm danh | T3 05/01 |
| Văn (mở 26/12) | T4, T7 · 18:00–19:30 | **Hôm nay 07:00** (dời từ 30/12) | T4 06/01 |

---

## 2. Giáo viên điểm danh

| # | Ai | Làm | Mong đợi |
|---|---|---|---|
| 1 | `atgiaovien` | Mở buổi Toán **05/01** | Chưa đến giờ, chưa điểm danh được |
| 2 | `atgiaovien` | Buổi **Văn hôm nay 07:00**: Hạ **Có mặt** → nộp | Nộp được |
| 3 | `atgiaovien` | Mở lại buổi đó | Xem được, **không** sửa được phiếu đã nộp |
| 4 | `atquanly` | Buổi đó → **Hiệu chỉnh phiếu**, đổi Hạ thành **Đi muộn** | Bắt buộc lý do, xem được lịch sử sửa |

---

## 3. Học phí, thu tiền, số dư

### 3A. Đặt giá và sửa giá nhập nhầm · `atquanly` · Học phí → Học phí lớp

| # | Làm | Mong đợi |
|---|---|---|
| 1 | Lý → **Đổi học phí** → `80000`, **Sửa cả kỳ đang chạy** → Xem trước → Xác nhận | Xem trước ghi 800.000đ → 80.000đ. T còn nợ 80.000đ |
| 2 | Lý → **3 tháng**, `2100000`, Sửa cả kỳ đang chạy | Kỳ thành 10/12 – 09/03/2027 |
| 3 | Lý → **1 tháng**, `800000`, Sửa cả kỳ đang chạy | Trở lại 800.000đ. **Bắt buộc làm** để các bước sau đúng số |
| 4 | Toán → **1 tháng**, `900000`, **Từ kỳ sau** | Kỳ này vẫn 800.000đ, cột Kỳ sau: 900.000đ từ 01/01/2027. **Để nguyên** |

### 3B. Học sinh xem nợ

| # | Ai | Mong đợi |
|---|---|---|
| 1 | `athocsinh1` | "Học phí quá hạn: 800.000đ", có mã QR, nội dung bắt đầu bằng `HP` |
| 2 | `athocsinh4` | "Học phí cần đóng: 800.000đ", chưa quá hạn |
| 3 | `atgiaovien` | Không có menu Học phí |

### 3C. Thu tiền · `atnhanvien` · Công nợ → **Thu tiền**

| # | Làm | Mong đợi |
|---|---|---|
| 1 | An `800000`, Tiền mặt, bấm **Ghi biên lai** hai lần thật nhanh | Chỉ **một** biên lai PT-000001 |
| 2 | Bình `1000000`, Chuyển khoản | PT-000002, số dư **200.000đ** |
| 3 | Châu `100000`, Tiền mặt | PT-000003, còn nợ 300.000đ |
| 4 | Tab Biên lai: tìm nút Huỷ | Nhân viên **không có** |
| 5 | `atquanly` huỷ PT-000003, lý do `Ghi nhầm` | Biên lai còn đó, ghi "Đã huỷ" |
| 6 | `atnhanvien` thu lại Châu `100000` | **PT-000004**. Số cũ không dùng lại |

*Kiểm tra:* còn phải thu **1.900.000đ**, quá hạn **1.100.000đ**, số dư **200.000đ**.

### 3D. Điểm danh bù và giảm học phí

| # | Ai | Làm | Mong đợi |
|---|---|---|---|
| 1 | `atgiaovien` | Điểm danh → buổi Toán **22/12** | Không sửa được, đã qua ngày |
| 2 | `atquanly` | Cùng buổi đó: An **Vắng có phép**, Bình **Vắng không phép**, Châu **Có mặt** → **Lưu và nộp phiếu** | Nộp được. Tiền không tự trừ |
| 3 | `atquanly` | Buổi Toán **29/12**: để mọi em Có mặt, bấm **Lưu nháp**, **đừng nộp** | Phiếu nháp, dùng ở phần lương |
| 4 | `atquanly` | Công nợ → **Có buổi nghỉ** → Bình → **1 buổi** → giảm `1` buổi, lý do `Nghỉ ốm buổi 22/12` | Tự điền 100.000. Số dư của Bình thành **300.000đ** |
| 5 | `atquanly` | Trang học phí của An → **Thêm miễn giảm**: Toán, Theo %, `20`, từ **Kỳ sau**, lý do `Con giáo viên` | Kỳ 1 vẫn 800.000đ |

### 3E. Bấm nhầm "Rút khỏi lớp"

| # | Làm (`atquanly` · Lớp học → Toán) | Mong đợi |
|---|---|---|
| 1 | Rút **An**, lý do `Bấm nhầm` | An không còn trong danh sách Đang học |
| 2 | **Ghi danh** lại An | Vào lớp được |
| 3 | Trang học phí của An | Dòng cũ ghi "Đã nghỉ" với 0đ; dòng mới **800.000đ, Đã đóng**, hạn vẫn 08/12. **Không** bị thu thêm lần hai |

### 3F. Số dư: lịch sử, nạp trước, xin hoàn

| # | Ai | Làm | Mong đợi |
|---|---|---|---|
| 1 | `athocsinh2` | Học phí → **Số dư học phí** | Dùng được **300.000đ**. Lịch sử có 3 dòng, mới nhất ở trên: trả lại **+100.000**, trừ học phí **−800.000**, nộp tiền **+1.000.000** |
| 2 | `atnhanvien` | Trang học phí của Bình → cùng mục đó | Cùng 3 dòng và cùng con số, thêm cột **Người thực hiện** và lý do `Nghỉ ốm buổi 22/12` |
| 3 | `atnhanvien` | **Xuất CSV** → mở bằng Excel | Chữ tiếng Việt không lỗi, đủ 3 dòng |
| 4 | `athocsinh2` | **Nạp trước** → `500` | Báo từ 10.000đ đến 20.000.000đ, bội của 1.000đ |
| 5 | `athocsinh2` | **Nạp trước** → `500000` → Tạo mã QR | Có mã, nội dung bắt đầu bằng `HP`. Số dư **chưa đổi** vì chưa có tiền |
| 6 | `athocsinh4` | **Nạp trước** → `1000000`, đọc rồi bấm **Hủy** | Cảnh báo đang nợ 800.000đ: 800.000đ vào học phí, còn 200.000đ vào số dư |
| 7 | `athocsinh2` | **Xin hoàn** → `400000` | Báo tối đa 300.000đ |
| 8 | `athocsinh2` | **Xin hoàn** → `100000`, **Tiền mặt**, lý do `Thử` | HT-000001 "Chờ duyệt". Dùng được **200.000đ**, đang giữ **100.000đ** |
| 9 | `athocsinh2` | **Rút lại** yêu cầu đó. **Bắt buộc làm** | Dùng được trở lại **300.000đ**, lịch sử có 5 dòng |

**Đừng quét mã QR bằng app ngân hàng thật.** Mã trỏ tới tài khoản thật của trung tâm.

*Cuối phần 3:* còn phải thu **1.900.000đ**, quá hạn **1.100.000đ**, số dư **300.000đ**.

Sao lưu:

```powershell
powershell -ExecutionPolicy Bypass -File D:\Project\QuanLyDayThem\backend\scripts\sao-luu-db.ps1 -Ten sau-phan-3
```

---

## 4. Học sinh vào, ra, chuyển lớp

### 4A. Chuyển lớp giữa kỳ

| # | Ai | Làm | Mong đợi |
|---|---|---|---|
| 1 | `atnhanvien` | Thu T `800000`, tiền mặt | PT-000005, T hết nợ |
| 2 | `athocsinh5` | Lịch học → **Xin chuyển lớp** từ Lý sang **Văn**, lý do `Trùng lịch học thêm` | Yêu cầu chờ duyệt |
| 3 | `atquanly` | Phản hồi học sinh → **Duyệt** | T rời Lý, vào Văn. Khoản Văn mới: **600.000đ** (còn 6/8 buổi), hạn 07/01 |
| 4 | `atquanly` | Trang học phí của T → dòng Lý → **Chuyển số dư** | Gợi ý **200.000đ** (đã học 6/8 buổi) |
| 5 | | Lưu, lý do `Chuyển lớp` | Văn còn nợ **400.000đ** |

### 4B. Học sinh mới, hồ sơ trùng · `atquanly` · Lớp học → Văn → **Thêm học sinh mới**

| # | Làm | Mong đợi |
|---|---|---|
| 1 | Tạo học sinh **mới**, tên `Đỗ Văn Dũng`, phụ huynh `Đỗ Văn Sáu`, `0901000004` | Vào lớp, nợ **600.000đ**, hạn 07/01, có **link kích hoạt** |
| 2 | Nhập lại **y hệt** lần nữa | Cảnh báo có thể đã có hồ sơ. **Đừng tạo bản thứ hai**, bấm Hủy |
| 3 | Chép link kích hoạt, mở ở cửa sổ ẩn danh chưa đăng nhập | Thấy trang kích hoạt, yêu cầu đăng nhập |
| 4 | Đăng nhập `athocsinh2` (Bình) rồi mở link đó | Báo tài khoản đã có hồ sơ khác hoặc tên khác. Bấm **Không phải tôi**. Bình **không** được gắn vào hồ sơ Dũng |

### 4C. Nghỉ học giữa kỳ

| # | Ai | Làm | Mong đợi |
|---|---|---|---|
| 1 | `atnhanvien` | Thu Hạ `200000`, tiền mặt | PT-000006 |
| 2 | `athocsinh4` | Lịch học → **Xin rút**, lý do `Gia đình chuyển nhà` | Chờ duyệt |
| 3 | `atquanly` | Duyệt | Khoản của Hạ còn **200.000đ** đúng số đã đóng, hết nợ |

*Kiểm tra cuối 4C:* còn phải thu **1.300.000đ** (Châu 300.000 + T 400.000 + Dũng 600.000, em vừa tạo ở 4B), quá hạn **300.000đ**, số dư **300.000đ**.

---

## 5. Lịch dạy, đăng ký online, link mời

### 5A. Lịch dạy và trùng lịch · `atquanly`

| # | Làm | Mong đợi |
|---|---|---|
| 1 | Môn học → thêm `Tiếng Anh 9`. Lớp học → **Mở lớp mới** `Anh (mở 31/12)`, sĩ số `20` | Tạo được |
| 2 | Lịch dạy → **Tạo lịch lặp**: lớp Anh, Phạm Giáo Viên, Phòng 101, từ **04/01/2027** đến 31/03/2027, 18:00, 90 phút, **T2 và T5** → Xem trước | 25 buổi, không xung đột |
| 3 | **Bỏ ngày này** ở 01/02 → Lưu | 24 buổi |
| 4 | **Thêm buổi lẻ**: lớp Anh, Phạm Giáo Viên, Phòng 101, **05/01/2027 18:00** | **Bị chặn**: trùng giáo viên và phòng với Toán |
| 5 | Thêm buổi lẻ vào **hôm qua** | Bị chặn, chỉ tạo được buổi ở tương lai |
| 6 | Buổi Lý **05/01** → **Dời lịch** sang 06/01 19:45 | Dời được, buổi ghi "đã dời", xem được lịch sử |
| 7 | Buổi Lý **07/01** → **Hủy buổi**, lý do `Giáo viên bận` → **Xếp buổi bù** 10/01 09:00 | Có buổi bù. Xếp bù lần hai: bị chặn |
| 8 | Lớp Anh → **Ghi danh** An và Bình | Vào được, không trùng lịch với Toán |
| 9 | Học phí lớp → Anh `800000` | "Chưa học buổi nào", chưa có khoản thu |

**Chưa thêm buổi nào cho lớp Anh vào hôm nay.** Việc đó để dành cho phần 8.

### 5B. Đăng ký lớp online và đăng ký lại

| # | Ai | Làm | Mong đợi |
|---|---|---|---|
| 1 | `atquanly` | Lớp Anh → mở đăng ký | Lớp mở đăng ký |
| 2 | `athocsinh4` | Đăng ký học → tìm Ánh Trăng → đăng ký lớp Anh | Đơn chờ duyệt |
| 3 | `athocsinh4` | Đăng ký lớp Anh lần nữa | Báo đang có đơn chờ |
| 4 | `atquanly` | Đơn đăng ký lớp → **Duyệt** | Hạ vào lớp Anh |
| 5 | `atquanly` | Rút Hạ khỏi lớp Anh. **Bắt buộc làm** | Đã rút |
| 6 | `athocsinh4` | Đăng ký lớp Anh **lại** | Gửi được |
| 7 | `atquanly` | **Từ chối**, lý do `Lớp đủ nhóm` | Hạ thấy lý do |

### 5C. Link mời vào lớp

| # | Ai | Làm | Mong đợi |
|---|---|---|---|
| 1 | `atquanly` | Lớp Anh → **Tạo link mời**, 7 ngày, tối đa `1` lượt | Có link và mã |
| 2 | `athocsinh3` | Mở link → **Vào lớp** | Châu vào lớp Anh |
| 3 | `athocsinh5` | Mở cùng link | Báo hết lượt |
| 4 | `atquanly` | Rút Châu khỏi Anh, thu hồi link. **Bắt buộc làm** | Mở lại link: không dùng được nữa |

*Kiểm tra cuối phần 5:* lớp Anh còn đúng **2 em**: An và Bình. Còn phải thu vẫn **1.300.000đ**, quá hạn **300.000đ**, số dư **300.000đ**.

Sao lưu:

```powershell
powershell -ExecutionPolicy Bypass -File D:\Project\QuanLyDayThem\backend\scripts\sao-luu-db.ps1 -Ten sau-phan-5
```

---

## 6. Lương giáo viên

| # | Ai | Làm | Mong đợi |
|---|---|---|---|
| 1 | `admin` | Lương & thu nhập → Ánh Trăng → **Cấu hình**: bật, trả **theo buổi**, áp dụng từ **tháng 12/2026**, có lý do | Trung tâm có menu Lương |
| 2 | `atquanly` | Lương → **Đơn giá** → Phạm Giáo Viên `200000` từ 01/12/2026 | Lưu được |
| 3 | `atquanly` | Bảng tháng 12 | **2 buổi = 400.000đ** (Toán 22/12, Văn hôm nay). Có cảnh báo các buổi chưa nộp phiếu, gồm buổi Toán 29/12 đang nháp |
| 4 | `atquanly` | **Khoản cộng / trừ**: `100000`, `Thưởng cuối năm` | Thực nhận **500.000đ** |
| 5 | `atquanly` | Tìm nút Chốt tháng và chi tiền | Không có |
| 6 | `moonlit` | Chi trước `150000` | Còn lại **350.000đ** |
| 7 | `atgiaovien` | Thu nhập của tôi → báo sai: `Thiếu buổi Lý 24/12` | Chỉ thấy phần của mình |
| 8 | `moonlit` | Xem tháng 12 | Chưa chốt được vì còn báo sai chưa xử lý |
| 9 | `atquanly` | Điểm danh bù **Lý 24/12** → nộp; rồi xử lý báo sai | **3 buổi**, thực nhận 700.000đ, còn lại **550.000đ** |
| 10 | `moonlit` | **Chốt tháng**, đọc cảnh báo rồi xác nhận | Cảnh báo **tháng chưa kết thúc** và số buổi chưa nộp phiếu. Vẫn chốt được |
| 11 | `moonlit` | Chi `550000` | Còn lại **0đ** |
| 12 | `atquanly` | Điểm danh bù **Lý 22/12** → nộp, xem lại lương tháng 12 | Tháng đã chốt **không đổi**: vẫn 3 buổi, 700.000đ |
| 13 | `moonlit` | **Mở lại tháng**, lý do `Bù buổi Lý 22/12` | **4 buổi**, thực nhận **900.000đ**, đã chi 700.000đ, còn lại **200.000đ** |
| 14 | `moonlit` | Chốt lại, chi `200000` | Còn lại **0đ**. Lịch sử tháng ghi đủ chốt, mở lại, chốt |

---

## 7. Hoàn tiền

**Đừng quét mã QR ở bước 6.** Số tài khoản dưới đây là số bịa, có thể trùng với tài khoản của người thật.

| # | Ai | Làm | Mong đợi |
|---|---|---|---|
| 1 | `atnhanvien` | Thu An `300000`, tiền mặt | PT-000007. An không còn nợ nên cả số tiền thành số dư **300.000đ** |
| 2 | `athocsinh1` | **Xin hoàn** `200000`, Chuyển khoản, Vietcombank, `0123456789`, `NGUYEN VAN AN`, lý do `Con chuyển trường` | HT-000002. Dùng được **100.000đ**, đang giữ **200.000đ** |
| 3 | `atnhanvien`, `atquanly` | Học phí → **Hoàn tiền** | Thấy yêu cầu, chỉ thấy `****6789`, **không có** nút Duyệt |
| 4 | `atquanly` | Biên lai → **Huỷ** PT-000007 | **Bị chặn**: có tiền đang giữ để hoàn |
| 5 | `moonlit` | Hoàn tiền → **Duyệt** | Sang tab Chờ chuyển tiền |
| 6 | `moonlit` | **Trả tiền**: xem mã, nhập sai mật khẩu một lần | Hiện đủ số tài khoản, nội dung `HT000002 HOAN HOC PHI`. Sai mật khẩu: không cho xác nhận |
| 7 | `moonlit` | Nhập đúng mật khẩu → **Tôi đã trả tiền** | "Đã hoàn · chưa đối chiếu ngân hàng" |
| 8 | `athocsinh1` | Học phí | Dùng được **100.000đ**, không còn tiền giữ. Có dòng "Đã hoàn tiền" và email báo. **Không thấy** tên nhân viên |
| 9 | `atnhanvien` | Trang của An → **Xin hoàn** `50000`, Tiền mặt | HT-000003, dùng được 50.000đ |
| 10 | `moonlit` | **Từ chối**, lý do `Cần gặp phụ huynh` | Dùng được trở lại **100.000đ**. An thấy lý do, có email |
| 11 | `atnhanvien` | **Xin hoàn** `50000`, Tiền mặt lần nữa, rồi **để nguyên** | HT-000004 chờ duyệt, dùng ở phần 8 |

*Kiểm tra:* còn phải thu **1.300.000đ**, quá hạn **300.000đ**, số dư đang giữ hộ **400.000đ** (trong đó 50.000đ chờ hoàn), đã hoàn lại **200.000đ**.

Sao lưu:

```powershell
powershell -ExecutionPolicy Bypass -File D:\Project\QuanLyDayThem\backend\scripts\sao-luu-db.ps1 -Ten sau-phan-7
```

---

## 8. Kỳ học phí mới bắt đầu hôm nay

Kỳ học phí tính từ **buổi đầu tiên** của lớp. Thêm một buổi vào tối nay thì lớp Anh vào kỳ 1 ngay lập tức, khỏi chờ đến 04/01.

| # | Ai | Làm | Mong đợi |
|---|---|---|---|
| 1 | `atquanly` | Trang học phí của An → **Thêm miễn giảm**: lớp **Anh**, Theo %, `20`, từ **Kỳ đang chạy**, lý do `Con giáo viên` | Lưu được, chưa có khoản thu |
| 2 | `atquanly` | Lịch dạy → **Thêm buổi lẻ**: lớp Anh, Phạm Giáo Viên, Phòng 101, **hôm nay 31/12**, 21:30, 90 phút | Tạo được. Đã quá 21:30 thì chọn giờ khác **còn chưa tới**, buổi phải kết thúc trước 0:00 |
| 3 | `atquanly` | Công nợ → Tất cả, dòng **An** | Anh kỳ 1: **640.000đ** (800.000 − 20%), hạn 07/01. Tự trừ **chỉ 50.000đ**, còn nợ **590.000đ**: 50.000đ đang giữ để hoàn **không** bị trừ |
| 4 | `atquanly` | Dòng **Bình** | Anh kỳ 1: 800.000đ, số dư 300.000đ tự trừ, còn nợ **500.000đ** |
| 5 | `athocsinh2` | Học phí → Số dư học phí | Số dư 0đ, có thêm dòng **−300.000**. Bình nhận email báo đã trừ |
| 6 | — | Tổng ở trang Học phí | Còn phải thu **2.390.000đ**, quá hạn **300.000đ**, số dư giữ hộ **50.000đ** |
| 7 | `atnhanvien` | Tab Hoàn tiền → **Rút lại** HT-000004 | 50.000đ tự trả nợ: An còn nợ **540.000đ** |

*Tổng cuối ngày:* còn phải thu **2.340.000đ** = An 540.000 + Bình 500.000 + Châu 300.000 + T 400.000 + Dũng 600.000 (em tạo ở 4B). Quá hạn **300.000đ**, số dư **0đ**.

*Đối soát cả ngày:* tổng biên lai còn hiệu lực **3.200.000đ** = trừ vào học phí **3.000.000đ** + đã hoàn **200.000đ** + số dư **0đ**.

Sao lưu:

```powershell
powershell -ExecutionPolicy Bypass -File D:\Project\QuanLyDayThem\backend\scripts\sao-luu-db.ps1 -Ten sau-phan-8
```

---

## 9. Thành viên, tài khoản, trung tâm mới

### 9A. Thành viên và quyền

| # | Ai | Làm | Mong đợi |
|---|---|---|---|
| 1 | `moonlit` | Thành viên → mời `<gmail>+atthu@gmail.com` làm **Nhân viên** | Nhận email trong khoảng 1 phút |
| 2 | — | Mở link ở cửa sổ ẩn danh, tạo tài khoản | Vào được Ánh Trăng, không thấy menu Thành viên |
| 3 | — | Mở lại link lần hai | Không dùng được nữa |
| 4 | `moonlit` | **Ngừng quyền** tài khoản đó | Người đó tải lại trang: mất quyền ngay |
| 5 | `atnhanvien` | Dán thẳng địa chỉ trang Thành viên của `moonlit` | Không mời được ai |
| 6 | `athocsinh1` | Dán địa chỉ `/centers/…/tuition` của trung tâm | Bị từ chối |

### 9B. Tài khoản và phiên đăng nhập (dùng `athocsinh5`)

| # | Làm | Mong đợi |
|---|---|---|
| 1 | Đăng nhập sai mật khẩu | Thông báo chung, không nói tài khoản có tồn tại hay không |
| 2 | **Quên mật khẩu** với email của `athocsinh5` | Nhận mã 8 số. Đặt mật khẩu mới được. Mã dùng một lần |
| 3 | **Quên mật khẩu** với email không tồn tại | Hiện cùng một thông báo như trên |
| 4 | Đăng nhập ở 2 trình duyệt → Cài đặt → **Đăng xuất mọi nơi** | Trình duyệt kia bị đăng xuất |
| 5 | Cài đặt → đổi lại mật khẩu cũ cho dễ nhớ | Có email báo |

Mỗi tài khoản chỉ được 5 mã trong 24 giờ, cách nhau ít nhất 1 phút.

### 9C. Hồ sơ trung tâm

`moonlit` → Hồ sơ trung tâm → **Đề xuất thay đổi** số điện thoại → `admin` → Thay đổi → **Duyệt**. *Mong đợi:* trước khi duyệt vẫn hiện số cũ, sau khi duyệt mới đổi.

### 9D. Trung tâm mới từ đầu

| # | Ai | Làm | Mong đợi |
|---|---|---|---|
| 1 | Chưa đăng nhập | `http://localhost:3000/apply` → điền đơn, email `<gmail>+trungtammoi@gmail.com` | "Kiểm tra hộp thư của bạn" |
| 2 | — | Bấm link xác nhận trong email | Đã xác nhận email |
| 3 | `admin` | Đơn → **Duyệt & gửi lời mời** | Email mời chủ trung tâm |
| 4 | — | Mở link, tạo tài khoản chủ | Vào trung tâm mới, **không thấy** dữ liệu của Ánh Trăng |
| 5 | Chủ mới | Tạo giáo viên, phòng, môn, lớp, 1 học sinh, 1 buổi ngày mai | Làm được hết mà không cần hướng dẫn. Chỗ nào bạn phải dừng lại nghĩ thì ghi lại |
| 6 | Chủ mới | Dán địa chỉ trang học phí của Ánh Trăng | Bị từ chối |

### 9E. Điện thoại

Bấm **F12** → biểu tượng điện thoại → iPhone. Mở: cổng học sinh, lịch học, học phí có mã QR, lịch sử số dư, điểm danh của giáo viên, công nợ. *Mong đợi:* không phải kéo ngang cả trang, nút bấm được bằng ngón tay.

---

## 10. Không bắt buộc: liếc qua sau 0:00

Giá mới của lớp Toán ("Từ kỳ sau") chỉ có hiệu lực khi sang 01/01, nên không xem được trong hôm nay. Nếu tiện, sau 0:00 hoặc sáng mai mở Công nợ → Tất cả:

| Học sinh | Toán kỳ 2 (hạn 08/01) | Tổng còn nợ |
|---|---|---|
| An | **720.000đ** (900.000 − 20%) | 1.260.000đ |
| Bình | **900.000đ** | 1.400.000đ |
| Châu | **900.000đ** | 1.200.000đ |

Tổng còn phải thu **4.860.000đ**. Phần này đã chạy thử bằng đồng hồ giả và đúng.

---

## 11. Khi gặp trục trặc

| Hiện tượng | Cách xử lý |
|---|---|
| Trang báo không kết nối được máy chủ | API chưa chạy. Xem cửa sổ Visual Studio |
| Không có email | Worker chưa chạy, hoặc nằm trong Spam. `admin` → Email xem thư lỗi |
| Build báo file DLL đang bị dùng | Shift+F5 tắt API và Worker rồi build lại. Đừng xoá `bin`, `obj` |
| Lỗi `transient failure` | PostgreSQL chưa chạy. PowerShell quyền Administrator: `Start-Service postgresql-x64-18` |
| "Bạn thao tác quá nhanh" | Chờ 1 phút |
| Người khác vừa thay đổi dữ liệu | Tải lại trang rồi làm lại, đúng thiết kế |
| Làm nhầm, số tiền lệch hẳn | Khôi phục bản sao lưu gần nhất |

**Khôi phục database:** tắt API và Worker, chạy lệnh dưới, chọn bản, gõ `DONG Y`. Mọi dữ liệu sau lúc sao lưu sẽ mất. Sau đó chạy DbMigrator một lần.

```powershell
powershell -ExecutionPolicy Bypass -File D:\Project\QuanLyDayThem\backend\scripts\khoi-phuc-db.ps1
```

**Đừng làm khi đang test:** sửa dữ liệu bằng SQL; đổi khoá trong User Secrets; xoá thư mục migration; nhập thông tin học sinh thật.

## 12. Mẫu ghi lỗi

Chép mẫu này cho từng lỗi. **Mã tra cứu** hiện trong thông báo lỗi; tìm mã đó trong cửa sổ API để thấy nguyên nhân.

```text
Bước:            (ví dụ 4A-4)
Tài khoản:
Ngày giờ:
Đã làm:
Mong đợi:
Thực tế:         (kèm ảnh)
Mã tra cứu:
Mức độ:          Sai tiền / Lộ dữ liệu / Không làm tiếp được / Khó dùng
```

**Dừng test và sao lưu ngay** nếu gặp sai tiền hoặc thấy dữ liệu của trung tâm khác.

## 13. Đã biết, không phải lỗi

- Giáo viên và nhân viên **thấy số điện thoại phụ huynh**. Bạn cần quyết định có giữ như vậy không.
- Trung tâm chuyển sang dùng app giữa khoá không nhập được buổi học đã qua. Kỳ học phí tính từ buổi đầu tiên trong app.
- Gộp hai hồ sơ đã cùng bị thu tiền một kỳ: phải tự chỉnh bằng "Chuyển số dư".
- Ngừng quyền giáo viên không tự gỡ họ khỏi các buổi sắp tới. Phải đổi giáo viên bằng tay.
- Giáo viên không sửa được phiếu đã nộp, chỉ quản lý hoặc chủ sửa được.
- Tiền hoàn chưa tự đối chiếu với ngân hàng: chủ trung tâm tự xác nhận, app ghi "chưa đối chiếu ngân hàng".
- Mã QR nạp trước chỉ tự ghi nhận khi trung tâm đã nối SePay. Trên máy local chỉ thử được bước tạo mã.
- Biên lai tự động từ SePay cần tải lại trang mới thấy.
- Chưa quét QR bằng ngân hàng thật. SePay cần địa chỉ Internet, làm riêng theo `HUONG-DAN-KET-NOI-SEPAY.md`.

**Trước khi có trung tâm thật:** phải xong A6 (sao lưu tự động) và A7 (cất khoá bí mật) trong `KE-HOACH-KIEN-TRUC-VA-VAN-HANH.md`, và điền khoá Turnstile cho trang đăng ký trung tâm.
