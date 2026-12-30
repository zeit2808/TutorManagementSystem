# Bản test toàn bộ hệ thống trong 4 ngày (tự làm một mình)

Dùng trung tâm **Ánh Trăng** trên máy local. Bản này tính cho **tối 30/12/2026**, khi chưa làm bước test nào. Đã có phần **số dư học phí, nạp trước và hoàn tiền**.

| Ngày | Làm gì | Vì sao đúng ngày đó |
|---|---|---|
| **Ngày 1 · tối nay T4 30/12** | Chuẩn bị, giáo viên điểm danh (**1A, trước 0:00**), rồi học phí | Lớp Văn học 18:00 tối nay. Từ 31/12 đến 04/01 **không có buổi nào**, nên tối nay là dịp duy nhất để giáo viên điểm danh thật |
| **Ngày 2 · T5 31/12** | Chuyển lớp, nghỉ học, lịch dạy, lương | Phải xong **trước 0:00** để thấy tháng 12 còn chưa kết thúc |
| **Ngày 3 · T6 01/01** | Kỳ học phí mới, chốt lương, đăng ký online | Lớp Toán sang kỳ 2 |
| **Ngày 4 · T7 02/01** | **Hoàn tiền**, thành viên, tài khoản, trung tâm mới, điện thoại | Phần hoàn tiền (4A) phải làm **trước 04/01**, là ngày lớp Anh bắt đầu tính tiền |

- Mỗi ngày khoảng 1,5–2 giờ. Làm **đúng thứ tự**: bước sau dùng dữ liệu của bước trước.
- **Tối nay không kịp hết:** chỉ cần xong mục 1 và **1A**. Phần 1B–1G để sáng 31/12 làm tiếp rồi sang Ngày 2, số tiền không đổi.
- **Ngày 1 và Ngày 2 phải xong trước 01/01.** Trễ hơn thì kỳ Toán mới đã bắt đầu và các số tiền sẽ khác.
- Số tiền học phí và lương dưới đây đã chạy thử tối 30/12 trên bản sao dữ liệu hiện tại của bạn, kể cả các mốc sau 01/01 (bằng đồng hồ giả).
- Kết quả khác "Mong đợi": đừng sửa bừa cho khớp. Ghi lại theo mẫu ở mục 7 rồi làm tiếp.

## 1. Chuẩn bị (một lần)

### 1.1. Khởi động

Code mới đã có trên máy và database đã nâng cấp (tối 30/12), **không phải chạy DbMigrator nữa**.

1. Visual Studio: bấm **Shift+F5** nếu API hoặc Worker đang chạy.
2. Sao lưu trước khi test:

```powershell
powershell -ExecutionPolicy Bypass -File D:\Project\QuanLyDayThem\backend\scripts\sao-luu-db.ps1 -Ten truoc-ngay-1
```

3. Visual Studio: **Build → Rebuild Solution**, rồi chạy **API** và **Worker**. Thiếu Worker thì không có email và không có nhắc nợ.
4. FE: tắt cửa sổ `npm run dev` cũ, chạy lại lệnh dưới, rồi mở `http://localhost:3000`.

```powershell
npm --prefix D:\Project\QuanLyDayThemFE run dev
```

5. *Kiểm tra đúng bản mới:* `moonlit` → **Học phí** phải có tab **Hoàn tiền**. Không có thì FE đang chạy bản cũ.

### 1.2. Tài khoản

| Đăng nhập | Vai trò |
|---|---|
| `admin` | Quản trị nền tảng (mật khẩu riêng của bạn) |
| `moonlit` | Chủ trung tâm Ánh Trăng (mật khẩu riêng của bạn) |
| `atquanly` | Quản lý |
| `atnhanvien` | Nhân viên |
| `atgiaovien` | Giáo viên "Phạm Giáo Viên" |
| `athocsinh1` … `athocsinh5` | An, Bình, Châu, Hạ, T |

- Mật khẩu chung của các tài khoản `at…` ở mục 5.3 của file `D:\Project\QuanLyDayThem\.claude\worktrees\system-architecture-review-1b0889\backend\docs\HUONG-DAN-TEST-THANH-TOAN.md`. File đó chỉ có trên máy bạn, không đưa lên GitHub.
- Email của các tài khoản này đều về Gmail của bạn, dạng `<gmail>+<tên đăng nhập>@gmail.com`.
- Mỗi vai trò mở một cửa sổ ẩn danh hoặc một trình duyệt riêng.

### 1.3. Trạng thái xuất phát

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
| Văn (mở 26/12) | T4, T7 · 18:00–19:30 | **T4 30/12 (tối nay)** | T4 06/01 |


---

## 2. Ngày 1 (tối 30/12): điểm danh và học phí

**Làm 1A trước**, phải nộp phiếu trước 0:00.

### 1A. Tối nay: giáo viên điểm danh thật · `atgiaovien` · **trước 0:00**

| # | Làm | Mong đợi |
|---|---|---|
| 1 | Mở buổi Toán **05/01** | Chưa đến giờ, chưa điểm danh được |
| 2 | Buổi **Văn 30/12** (18:00 tối nay): Hạ **Có mặt** → nộp | Nộp được |
| 3 | Buổi Văn đó → **Hiệu chỉnh phiếu**, đổi Hạ thành **Đi muộn** | Bắt buộc lý do, xem được lịch sử sửa |

Lỡ quá 0:00: `atquanly` điểm danh bù buổi Văn 30/12 rồi nộp. Số tiền và lương phía sau vẫn đúng, chỉ mất phần thử với giáo viên.

### 1B. Đặt giá và sửa giá nhập nhầm · `atquanly` · Học phí → Học phí lớp

| # | Làm | Mong đợi |
|---|---|---|
| 1 | Lý → **Đổi học phí** → `80000`, **Sửa cả kỳ đang chạy** → Xem trước → Xác nhận | Xem trước ghi 800.000đ → 80.000đ. T còn nợ 80.000đ |
| 2 | Lý → **3 tháng**, `2100000`, Sửa cả kỳ đang chạy | Kỳ thành 10/12 – 09/03/2027 |
| 3 | Lý → **1 tháng**, `800000`, Sửa cả kỳ đang chạy | Trở lại 800.000đ. **Bắt buộc làm** để các bước sau đúng số |
| 4 | Toán → **1 tháng**, `900000`, **Từ kỳ sau** | Kỳ này vẫn 800.000đ, cột Kỳ sau: 900.000đ từ 01/01/2027. **Để nguyên** |

### 1C. Học sinh xem nợ

| # | Ai | Mong đợi |
|---|---|---|
| 1 | `athocsinh1` | "Học phí quá hạn: 800.000đ", có mã QR, nội dung bắt đầu bằng `HP` |
| 2 | `athocsinh4` | "Học phí cần đóng: 800.000đ", chưa quá hạn |
| 3 | `atgiaovien` | Không có menu Học phí |

### 1D. Thu tiền · `atnhanvien` · Công nợ → **Thu tiền**

| # | Làm | Mong đợi |
|---|---|---|
| 1 | An `800000`, Tiền mặt, bấm **Ghi biên lai** hai lần thật nhanh | Chỉ **một** biên lai PT-000001 |
| 2 | Bình `1000000`, Chuyển khoản | PT-000002, số dư **200.000đ** |
| 3 | Châu `100000`, Tiền mặt | PT-000003, còn nợ 300.000đ |
| 4 | Tab Biên lai: tìm nút Huỷ | Nhân viên **không có** |
| 5 | `atquanly` huỷ PT-000003, lý do `Ghi nhầm` | Biên lai còn đó, ghi "Đã huỷ" |
| 6 | `atnhanvien` thu lại Châu `100000` | **PT-000004**. Số cũ không dùng lại |

*Kiểm tra:* còn phải thu **1.900.000đ**, quá hạn **1.100.000đ**, số dư **200.000đ**.

### 1E. Điểm danh bù và giảm học phí

| # | Ai | Làm | Mong đợi |
|---|---|---|---|
| 1 | `atgiaovien` | Điểm danh → buổi Toán **22/12** | Không sửa được, đã qua ngày |
| 2 | `atquanly` | Cùng buổi đó: An **Vắng có phép**, Bình **Vắng không phép**, Châu **Có mặt** → **Lưu và nộp phiếu** | Nộp được. Tiền không tự trừ |
| 3 | `atquanly` | Buổi Toán **29/12**: để mọi em Có mặt, bấm **Lưu nháp**, **đừng nộp** | Phiếu nháp, dùng ở phần lương |
| 4 | `atquanly` | Công nợ → **Có buổi nghỉ** → Bình → **1 buổi** → giảm `1` buổi, lý do `Nghỉ ốm buổi 22/12` | Tự điền 100.000. Số dư của Bình thành **300.000đ** |
| 5 | `atquanly` | Trang học phí của An → **Thêm miễn giảm**: Toán, Theo %, `20`, từ **Kỳ sau**, lý do `Con giáo viên` | Kỳ 1 vẫn 800.000đ |

### 1F. Bấm nhầm "Rút khỏi lớp" (**lỗi đã sửa**)

| # | Làm (`atquanly` · Lớp học → Toán) | Mong đợi |
|---|---|---|
| 1 | Rút **An**, lý do `Bấm nhầm` | An không còn trong danh sách Đang học |
| 2 | **Ghi danh** lại An | Vào lớp được |
| 3 | Trang học phí của An | Dòng cũ ghi "Đã nghỉ" với 0đ; dòng mới **800.000đ, Đã đóng**, hạn vẫn 08/12. **Không** bị thu thêm lần hai |

### 1G. Số dư: lịch sử, nạp trước, xin hoàn (**mới**)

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

*Cuối ngày 1:* còn phải thu **1.900.000đ**, quá hạn **1.100.000đ**, số dư **300.000đ**.

Sao lưu cuối ngày:

```powershell
powershell -ExecutionPolicy Bypass -File D:\Project\QuanLyDayThem\backend\scripts\sao-luu-db.ps1 -Ten sau-ngay-1
```

---

## 3. Ngày 2 (31/12): học sinh vào, ra, chuyển lớp, lịch dạy, lương

Làm giờ nào trong ngày cũng được, miễn xong trước 0:00.

### 2A. Chuyển lớp giữa kỳ

| # | Ai | Làm | Mong đợi |
|---|---|---|---|
| 1 | `atnhanvien` | Thu T `800000`, tiền mặt | PT-000005, T hết nợ |
| 2 | `athocsinh5` | Lịch học → **Xin chuyển lớp** từ Lý sang **Văn**, lý do `Trùng lịch học thêm` | Yêu cầu chờ duyệt |
| 3 | `atquanly` | Phản hồi học sinh → **Duyệt** | T rời Lý, vào Văn. Khoản Văn mới: **600.000đ** (còn 6/8 buổi), hạn 07/01 |
| 4 | `atquanly` | Trang học phí của T → dòng Lý → **Chuyển số dư** | Gợi ý **200.000đ** (đã học 6/8 buổi) |
| 5 | | Lưu, lý do `Chuyển lớp` | Văn còn nợ **400.000đ** |

### 2B. Học sinh mới, hồ sơ trùng · `atquanly` · Lớp học → Văn → **Thêm học sinh mới**

| # | Làm | Mong đợi |
|---|---|---|
| 1 | `Đỗ Văn Dũng`, phụ huynh `Đỗ Văn Sáu`, `0901000004` | Vào lớp, nợ **600.000đ**, hạn 07/01, có **link kích hoạt** |
| 2 | Nhập lại **y hệt** lần nữa | Cảnh báo có thể đã có hồ sơ. **Đừng tạo bản thứ hai**, bấm Hủy |
| 3 | Chép link kích hoạt, mở ở cửa sổ ẩn danh chưa đăng nhập | Thấy trang kích hoạt, yêu cầu đăng nhập |
| 4 | Đăng nhập `athocsinh2` (Bình) rồi mở link đó | Báo tài khoản đã có hồ sơ khác hoặc tên khác. Bấm **Không phải tôi**. Bình **không** được gắn vào hồ sơ Dũng |

### 2C. Nghỉ học giữa kỳ

| # | Ai | Làm | Mong đợi |
|---|---|---|---|
| 1 | `atnhanvien` | Thu Hạ `200000`, tiền mặt | PT-000006 |
| 2 | `athocsinh4` | Lịch học → **Xin rút**, lý do `Gia đình chuyển nhà` | Chờ duyệt |
| 3 | `atquanly` | Duyệt | Khoản của Hạ còn **200.000đ** đúng số đã đóng, hết nợ |

*Kiểm tra cuối 2C:* còn phải thu **1.300.000đ** (Châu 300.000 + T 400.000 + Dũng 600.000), quá hạn **300.000đ**, số dư **300.000đ**.

### 2D. Lịch dạy và trùng lịch · `atquanly`

| # | Làm | Mong đợi |
|---|---|---|
| 1 | Môn học → thêm `Tiếng Anh 9`. Lớp học → **Mở lớp mới** `Anh (mở 04/01)`, sĩ số `20` | Tạo được |
| 2 | Lịch dạy → **Tạo lịch lặp**: lớp Anh, Phạm Giáo Viên, Phòng 101, từ **04/01/2027** đến 31/03/2027, 18:00, 90 phút, **T2 và T5** → Xem trước | 25 buổi, không xung đột |
| 3 | **Bỏ ngày này** ở 01/02 → Lưu | 24 buổi |
| 4 | **Thêm buổi lẻ**: lớp Anh, Phạm Giáo Viên, Phòng 101, **05/01/2027 18:00** | **Bị chặn**: trùng giáo viên và phòng với Toán |
| 5 | Thêm buổi lẻ vào **hôm qua** | Bị chặn, chỉ tạo được buổi ở tương lai |
| 6 | Buổi Lý **05/01** → **Dời lịch** sang 06/01 19:45 | Dời được, buổi ghi "đã dời", xem được lịch sử |
| 7 | Buổi Lý **07/01** → **Hủy buổi**, lý do `Giáo viên bận` → **Xếp buổi bù** 10/01 09:00 | Có buổi bù. Xếp bù lần hai: bị chặn |
| 8 | Lớp Anh → **Ghi danh** An | Vào được, không trùng lịch với Toán |
| 9 | Học phí lớp → Anh `800000` | "Chưa học buổi nào", chưa có khoản thu |

### 2E. Lương giáo viên

| # | Ai | Làm | Mong đợi |
|---|---|---|---|
| 1 | `admin` | Lương & thu nhập → Ánh Trăng → **Cấu hình**: bật, trả **theo buổi**, áp dụng từ **tháng 12/2026**, có lý do | Trung tâm có menu Lương |
| 2 | `atquanly` | Lương → **Đơn giá** → Phạm Giáo Viên `200000` từ 01/12/2026 | Lưu được |
| 3 | `atquanly` | Bảng tháng 12 | **2 buổi = 400.000đ** (Toán 22/12, Văn 30/12). Có cảnh báo các buổi chưa nộp phiếu, gồm buổi Toán 29/12 đang nháp |
| 4 | `atquanly` | **Khoản cộng / trừ**: `100000`, `Thưởng cuối năm` | Thực nhận **500.000đ** |
| 5 | `atquanly` | Tìm nút Chốt tháng và chi tiền | Không có |
| 6 | `moonlit` | Chi trước `150000` | Còn lại **350.000đ** |
| 7 | `atgiaovien` | Thu nhập của tôi → báo sai: `Thiếu buổi Lý 24/12` | Chỉ thấy phần của mình |
| 8 | `moonlit` | Xem tháng 12 | Chưa chốt được vì còn báo sai chưa xử lý |
| 9 | `atquanly` | Điểm danh bù **Lý 24/12** → nộp; rồi xử lý báo sai | **3 buổi**, thực nhận 700.000đ, còn lại **550.000đ** |
| 10 | `moonlit` | Bấm **Chốt tháng**, đọc cảnh báo rồi bấm **Đóng** | Hộp xác nhận ghi **tháng chưa kết thúc** và số buổi chưa nộp phiếu. **Đừng chốt hôm nay** |

Sao lưu cuối ngày:

```powershell
powershell -ExecutionPolicy Bypass -File D:\Project\QuanLyDayThem\backend\scripts\sao-luu-db.ps1 -Ten sau-ngay-2
```

---

## 4. Ngày 3 (01/01/2027): kỳ học phí mới, chốt lương, đăng ký online

### 3A. Học phí kỳ 2 lớp Toán · `atquanly` · Công nợ → Tất cả

| Học sinh | Mong đợi | Vì sao |
|---|---|---|
| An | **720.000đ**, hạn 08/01 | 900.000 − 20% |
| Bình | 900.000đ, **còn 600.000đ** | Số dư 300.000 tự trừ. Lịch sử số dư có thêm dòng **−300.000**, số dư 0đ, và Bình nhận email báo đã trừ |
| Châu | **900.000đ**, và vẫn nợ kỳ 1 300.000đ | Từ kỳ thứ hai đóng đủ |

Tổng còn phải thu **3.520.000đ** (thêm T 400.000 và Dũng 600.000 của lớp Văn), quá hạn **300.000đ**. Lớp Anh vẫn chưa có khoản nào (04/01 mới có).

### 3B. Chốt lương tháng 12 · `moonlit`

| # | Làm | Mong đợi |
|---|---|---|
| 1 | Chốt tháng 12 | Không còn cảnh báo "tháng chưa kết thúc". Chốt được |
| 2 | Chi `550000` | Còn lại 0đ |
| 3 | `atquanly` điểm danh bù **Lý 22/12** → nộp | Tháng 12 **không đổi**. Tháng 1 có "Điều chỉnh tháng trước" **+200.000đ** |

### 3C. Đăng ký lớp online và đăng ký lại (**lỗi đã sửa**)

| # | Ai | Làm | Mong đợi |
|---|---|---|---|
| 1 | `atquanly` | Lớp Anh → mở đăng ký | Lớp mở đăng ký |
| 2 | `athocsinh4` | Đăng ký học → tìm Ánh Trăng → đăng ký lớp Anh | Đơn chờ duyệt |
| 3 | `athocsinh4` | Đăng ký lớp Anh lần nữa | Báo đang có đơn chờ |
| 4 | `atquanly` | Đơn đăng ký lớp → **Duyệt** | Hạ vào lớp Anh |
| 5 | `atquanly` | Rút Hạ khỏi lớp Anh | Đã rút |
| 6 | `athocsinh4` | Đăng ký lớp Anh **lại** | **Gửi được** (trước đây bị chặn mãi mãi) |
| 7 | `atquanly` | **Từ chối**, lý do `Lớp đủ nhóm` | Hạ thấy lý do |

### 3D. Link mời vào lớp

| # | Ai | Làm | Mong đợi |
|---|---|---|---|
| 1 | `atquanly` | Lớp Anh → **Tạo link mời**, 7 ngày, tối đa `1` lượt | Có link và mã |
| 2 | `athocsinh3` | Mở link → **Vào lớp** | Châu vào lớp Anh |
| 3 | `athocsinh2` | Mở cùng link | Báo hết lượt |
| 4 | `atquanly` | Rút Châu khỏi Anh, thu hồi link | Mở lại link: không dùng được nữa |

Sao lưu cuối ngày:

```powershell
powershell -ExecutionPolicy Bypass -File D:\Project\QuanLyDayThem\backend\scripts\sao-luu-db.ps1 -Ten sau-ngay-3
```

---

## 5. Ngày 4 (02/01/2027): hoàn tiền, thành viên, tài khoản, trung tâm mới

### 4A. Hoàn tiền (**mới**) · làm trước 04/01

**Đừng quét mã QR ở bước 6.** Số tài khoản dưới đây là số bịa, có thể trùng với tài khoản của người thật.

| # | Ai | Làm | Mong đợi |
|---|---|---|---|
| 1 | `atnhanvien` | Thu An `1000000`, tiền mặt | PT-000007. Kỳ 2 Toán đã đóng, số dư **280.000đ** |
| 2 | `athocsinh1` | **Xin hoàn** `200000`, Chuyển khoản, Vietcombank, `0123456789`, `NGUYEN VAN AN`, lý do `Con chuyển trường` | HT-000002. Dùng được **80.000đ**, đang giữ **200.000đ** |
| 3 | `atnhanvien`, `atquanly` | Học phí → **Hoàn tiền** | Thấy yêu cầu, chỉ thấy `****6789`, **không có** nút Duyệt |
| 4 | `atquanly` | Biên lai → **Huỷ** PT-000007 | **Bị chặn**: có tiền đang giữ để hoàn |
| 5 | `moonlit` | Hoàn tiền → **Duyệt** | Sang tab Chờ chuyển tiền |
| 6 | `moonlit` | **Trả tiền**: xem mã, nhập sai mật khẩu một lần | Hiện đủ số tài khoản, nội dung `HT000002 HOAN HOC PHI`. Sai mật khẩu: không cho xác nhận |
| 7 | `moonlit` | Nhập đúng mật khẩu → **Tôi đã trả tiền** | "Đã hoàn · chưa đối chiếu ngân hàng" |
| 8 | `athocsinh1` | Học phí | Dùng được **80.000đ**, không còn tiền giữ. Có dòng "Đã hoàn tiền" và email báo. **Không thấy** tên nhân viên |
| 9 | `atnhanvien` | Trang của An → **Xin hoàn** `50000`, Tiền mặt | HT-000003, dùng được 30.000đ |
| 10 | `moonlit` | **Từ chối**, lý do `Cần gặp phụ huynh` | Dùng được trở lại **80.000đ**. An thấy lý do, có email |
| 11 | `atnhanvien` | **Xin hoàn** `50000`, Tiền mặt lần nữa, rồi **để nguyên** | HT-000004 chờ duyệt, dùng cho ngày 04/01 |

*Kiểm tra:* còn phải thu **2.800.000đ**, quá hạn **300.000đ**, số dư đang giữ hộ **80.000đ** (trong đó 50.000đ chờ hoàn), đã hoàn lại **200.000đ**.

### 4B. Thành viên và quyền

| # | Ai | Làm | Mong đợi |
|---|---|---|---|
| 1 | `moonlit` | Thành viên → mời `<gmail>+atthu@gmail.com` làm **Nhân viên** | Nhận email trong khoảng 1 phút |
| 2 | — | Mở link ở cửa sổ ẩn danh, tạo tài khoản | Vào được Ánh Trăng, không thấy menu Thành viên |
| 3 | — | Mở lại link lần hai | Không dùng được nữa |
| 4 | `moonlit` | **Ngừng quyền** tài khoản đó | Người đó tải lại trang: mất quyền ngay |
| 5 | `atnhanvien` | Dán thẳng địa chỉ trang Thành viên của `moonlit` | Không mời được ai |
| 6 | `athocsinh1` | Dán địa chỉ `/centers/…/tuition` của trung tâm | Bị từ chối |

### 4C. Tài khoản và phiên đăng nhập (dùng `athocsinh5`)

| # | Làm | Mong đợi |
|---|---|---|
| 1 | Đăng nhập sai mật khẩu | Thông báo chung, không nói tài khoản có tồn tại hay không |
| 2 | **Quên mật khẩu** với email của `athocsinh5` | Nhận mã 8 số. Đặt mật khẩu mới được. Mã dùng một lần |
| 3 | **Quên mật khẩu** với email không tồn tại | Hiện cùng một thông báo như trên |
| 4 | Đăng nhập ở 2 trình duyệt → Cài đặt → **Đăng xuất mọi nơi** | Trình duyệt kia bị đăng xuất |
| 5 | Cài đặt → đổi lại mật khẩu cũ cho dễ nhớ | Có email báo |

Mỗi tài khoản chỉ được 5 mã trong 24 giờ, cách nhau ít nhất 1 phút.

### 4D. Hồ sơ trung tâm

`moonlit` → Hồ sơ trung tâm → **Đề xuất thay đổi** số điện thoại → `admin` → Thay đổi → **Duyệt**. *Mong đợi:* trước khi duyệt vẫn hiện số cũ, sau khi duyệt mới đổi.

### 4E. Trung tâm mới từ đầu

| # | Ai | Làm | Mong đợi |
|---|---|---|---|
| 1 | Chưa đăng nhập | `http://localhost:3000/apply` → điền đơn, email `<gmail>+trungtammoi@gmail.com` | "Kiểm tra hộp thư của bạn" |
| 2 | — | Bấm link xác nhận trong email | Đã xác nhận email |
| 3 | `admin` | Đơn → **Duyệt & gửi lời mời** | Email mời chủ trung tâm |
| 4 | — | Mở link, tạo tài khoản chủ | Vào trung tâm mới, **không thấy** dữ liệu của Ánh Trăng |
| 5 | Chủ mới | Tạo giáo viên, phòng, môn, lớp, 1 học sinh, 1 buổi ngày mai | Làm được hết mà không cần hướng dẫn. Chỗ nào bạn phải dừng lại nghĩ thì ghi lại |
| 6 | Chủ mới | Dán địa chỉ trang học phí của Ánh Trăng | Bị từ chối |

### 4F. Điện thoại

Bấm **F12** → biểu tượng điện thoại → iPhone. Mở: cổng học sinh, lịch học, học phí có mã QR, lịch sử số dư, điểm danh của giáo viên, công nợ. *Mong đợi:* không phải kéo ngang cả trang, nút bấm được bằng ngón tay.

### 4G. Các ngày sau (xem lại khi tiện)

| Ngày | Mong đợi |
|---|---|
| 04/01 | An có thêm Anh kỳ 1: 800.000đ, hạn 11/01, tự trừ **chỉ 30.000đ**, còn nợ **770.000đ**: 50.000đ đang giữ để hoàn **không** bị trừ |
| 04/01 | Rút lại HT-000004 (`atnhanvien`, tab Hoàn tiền) → 50.000đ tự trả nợ, An còn nợ **720.000đ** |
| 05/01 | 18:00 Toán, 19:45 trống (buổi Lý đã dời sang 06/01). `atgiaovien` điểm danh Toán, có An, Bình, Châu |
| 08/01 | T (400.000đ) và Dũng (600.000đ) ở lớp Văn chuyển quá hạn nếu chưa đóng. T nhận một email nhắc |
| 09/01 | Kỳ 2 lớp Toán quá hạn: Bình (600.000đ) và Châu (900.000đ), mỗi em **một** email nhắc. An đã đóng nên không có |
| 26/01 | Văn kỳ 2: T và Dũng mỗi em 800.000đ. Hạ không có |

---

## 6. Khi gặp trục trặc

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

## 7. Mẫu ghi lỗi

Chép mẫu này cho từng lỗi. **Mã tra cứu** hiện trong thông báo lỗi; tìm mã đó trong cửa sổ API để thấy nguyên nhân.

```text
Bước:            (ví dụ 2A-4)
Tài khoản:
Ngày giờ:
Đã làm:
Mong đợi:
Thực tế:         (kèm ảnh)
Mã tra cứu:
Mức độ:          Sai tiền / Lộ dữ liệu / Không làm tiếp được / Khó dùng
```

**Dừng test và sao lưu ngay** nếu gặp sai tiền hoặc thấy dữ liệu của trung tâm khác.

## 8. Đã biết, không phải lỗi

- Giáo viên và nhân viên **thấy số điện thoại phụ huynh**. Bạn cần quyết định có giữ như vậy không.
- Trung tâm chuyển sang dùng app giữa khoá không nhập được buổi học đã qua. Kỳ học phí tính từ buổi đầu tiên trong app.
- Gộp hai hồ sơ đã cùng bị thu tiền một kỳ: phải tự chỉnh bằng "Chuyển số dư".
- Ngừng quyền giáo viên không tự gỡ họ khỏi các buổi sắp tới. Phải đổi giáo viên bằng tay.
- Tiền hoàn chưa tự đối chiếu với ngân hàng: chủ trung tâm tự xác nhận, app ghi "chưa đối chiếu ngân hàng".
- Mã QR nạp trước chỉ tự ghi nhận khi trung tâm đã nối SePay. Trên máy local chỉ thử được bước tạo mã.
- Biên lai tự động từ SePay cần tải lại trang mới thấy.
- Chưa quét QR bằng ngân hàng thật. SePay cần địa chỉ Internet, làm riêng theo `HUONG-DAN-KET-NOI-SEPAY.md`.

**Trước khi có trung tâm thật:** phải xong A6 (sao lưu tự động) và A7 (cất khoá bí mật) trong `KE-HOACH-KIEN-TRUC-VA-VAN-HANH.md`, và điền khoá Turnstile cho trang đăng ký trung tâm.
