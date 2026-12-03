# Đo tốc độ phần học phí (R1)

Đợt R1 trong `KE-HOACH-KIEN-TRUC-VA-VAN-HANH.md` (mục 3, H1 bước 1 và H2): đo thật trước khi sửa phần học phí.

**Kết luận ngắn:** phần học phí chậm hơn nhiều so với ước tính trong kế hoạch, và chậm vì **code tính toán trong bộ nhớ**, không phải vì database. Với một trung tâm đã dùng 3 năm, mở màn tổng quan học phí mất từ **45 giây đến hơn 4 phút**; ghi một lần thu tiền giữ khoá sổ khoảng **8 giây**. Phải sửa trước khi có trung tâm thật dùng lâu (đợt R5 nên làm ngay, trước R2).

**Đã sửa bước 1 và 2** (mục "Sau khi sửa" bên dưới): với trung tâm 3 năm, màn tổng quan còn ~1,1 s, ghi một lần thu tiền giữ khoá sổ ~1,9 s.

**Đã sửa bước 4** (mục "Sau khi sửa bước 4"): ghi một lần thu tiền chỉ đọc và khoá đúng một học sinh, còn ~30 ms; nhiều người thu tiền cho các học sinh khác nhau không còn xếp hàng.

---

## Cách đo

Bài đo là `tests/IntegrationTests/TuitionPerformanceTests.cs`. Nó **không** chạy cùng bộ test thường (CI bỏ qua), chỉ chạy khi bật biến `TM_PERF_TUITION=1`:

```powershell
$env:TM_PERF_TUITION = "1"
$env:TM_E2E_CONNECTION_STRING = "Host=localhost;Port=55432;Database=tutor_management;Username=tutor_ci;Password=ci-only-password"
dotnet test tests/IntegrationTests -c Release --filter "FullyQualifiedName~TuitionPerformanceTests"
```

- Nên chạy trên một Postgres riêng vứt đi được (ví dụ container `postgres:17.6-alpine` ở cổng 55432, đã chạy DbMigrator), vì bài đo ghi hàng chục nghìn dòng.
- Kết quả in ra và ghi vào `TestResults/tuition-performance.md`. Dữ liệu giả bị xoá khi xong; đặt `TM_PERF_KEEP=1` để giữ lại mà xem bằng `psql`.
- Với code hiện tại bài đo chạy **gần 50 phút**, phần lớn là chờ các màn hình chậm. Sau khi sửa sẽ nhanh hơn nhiều.

Dữ liệu giả (mỗi trung tâm):

- 50 lớp, mỗi lớp một giáo viên và một phòng riêng, 2 buổi mỗi tuần, học phí 600.000–1.000.000 đ/tháng từ ngày đầu.
- 500 học sinh, mỗi lớp 12 em; cứ 3 tháng mỗi lớp có 2 em nghỉ và 2 em mới vào.
- Mọi khoản thu trước kỳ đang chạy đã trả đủ bằng một biên lai tiền mặt. Kỳ đang chạy còn nợ.
- Chưa có: điểm danh vắng, giảm giá, biên lai trả dư hay trả nhiều kỳ, chuyển khoản ngân hàng. Dữ liệu thật sẽ nặng hơn một chút, không nhẹ hơn.
- "Hôm nay" cố định là 20/11/2026 để các lần đo so được với nhau.

Mỗi bước chạy 1 lần làm nóng rồi 5 lần đo; bảng ghi nhỏ nhất / giữa / lớn nhất, đơn vị mili-giây.

## Kết quả (03/12/2026, máy lập trình 16 CPU, Postgres 17.6 trong Docker)

### Trung tâm dùng 1 năm

50 lớp, 500 học sinh, 5.620 buổi học, 900 lần ghi danh, 7.620 khoản thu, 6.720 biên lai. Lập khoản thu cho cả năm trong một lần: 7,5 s.

| Bước | nhỏ nhất | giữa | lớn nhất |
|---|---:|---:|---:|
| Đọc cả trung tâm từ database | 567 | 746 | 782 |
| Đọc + lập khoản thu trong bộ nhớ | 930 | 1.139 | 1.189 |
| Tổng quan học phí | 10.588 | 14.058 | 15.036 |
| Danh sách khoản thu, trang đầu (còn nợ) | 11.395 | 11.828 | 13.518 |
| Danh sách khoản thu, tìm theo tên | 12.034 | 14.508 | 16.127 |
| Học phí các lớp | 1.945 | 2.074 | 2.359 |
| Tài khoản một học sinh | 931 | 1.371 | 1.499 |
| Biên lai, trang đầu | 951 | 1.330 | 1.575 |
| Ghi một lần thu tiền (giữ khoá sổ) | 1.304 | 1.334 | 1.501 |
| 4 người thu tiền cùng lúc (tổng 5.949) | 1.022 | 4.463 | 5.932 |

### Trung tâm dùng 3 năm

50 lớp, 500 học sinh, 16.080 buổi học, 1.700 lần ghi danh, 22.820 khoản thu, 21.120 biên lai. Lập khoản thu cho 3 năm trong một lần: 19,8 s.

| Bước | nhỏ nhất | giữa | lớn nhất |
|---|---:|---:|---:|
| Đọc cả trung tâm từ database | 1.963 | 2.408 | 2.804 |
| Đọc + lập khoản thu trong bộ nhớ | 4.715 | 6.221 | 7.877 |
| Tổng quan học phí | 44.875 | 188.552 | 269.441 |
| Danh sách khoản thu, trang đầu (còn nợ) | 39.746 | 67.504 | 97.895 |
| Danh sách khoản thu, tìm theo tên | 51.355 | 183.164 | 223.520 |
| Học phí các lớp | 9.820 | 9.922 | 10.862 |
| Tài khoản một học sinh | 6.808 | 7.553 | 7.812 |
| Biên lai, trang đầu | 6.554 | 7.140 | 7.711 |
| Ghi một lần thu tiền (giữ khoá sổ) | 6.770 | 8.059 | 8.520 |
| 4 người thu tiền cùng lúc (tổng 30.474) | 7.089 | 22.973 | 30.473 |

### Phía database (`pg_stat_statements`, cả lần đo)

| Câu lệnh | Số lần | Trung bình | Dòng mỗi lần |
|---|---:|---:|---:|
| Chờ khoá sổ (`pg_advisory_xact_lock`) | 22 | 2.406 ms | 1 |
| Đọc mọi biên lai + phân bổ của trung tâm | 120 | 64 ms | 13.456 |
| Đọc mọi khoản thu của trung tâm | 120 | 53 ms | 14.712 |
| Đọc mọi buổi học | 120 | 15 ms | 10.850 |
| Đọc ghi danh | 120 | 2 ms | 1.300 |

## Đọc kết quả

1. **Database không phải chỗ chậm.** Mỗi lần đọc cả trung tâm 3 năm chỉ tốn khoảng 140 ms trong Postgres. Thời gian chờ lớn nhất ở database là **chờ khoá sổ**: người thu tiền xếp hàng sau nhau.
2. **Chỗ chậm nhất là phép tính "đã trả bao nhiêu" (`CenterLedger.PaidFor`).** Với mỗi khoản thu, nó duyệt lại **toàn bộ** biên lai của trung tâm. Màn tổng quan và danh sách khoản thu tính việc này cho mọi khoản thu, nên số phép tính bằng *số khoản thu × số biên lai*: khoảng 50 triệu với trung tâm 1 năm, **480 triệu** với trung tâm 3 năm. Vì vậy dữ liệu tăng 3 lần mà màn hình chậm hơn 10–13 lần.
3. **Đọc cả trung tâm vào bộ nhớ tốn ~2,4 s** (3 năm), dù Postgres chỉ mất ~140 ms. Phần còn lại là Entity Framework dựng và *theo dõi thay đổi* hàng chục nghìn đối tượng, kể cả trên màn hình chỉ đọc.
4. **Lập khoản thu trong bộ nhớ (`Sync`) tốn thêm ~4 s** (3 năm), và chạy ở **mọi** lần mở màn hình, dù thường không có gì mới để lập.
5. **Ghi tiền giữ khoá sổ ~8 s**, vì nó đọc cả trung tâm và lập khoản thu trước khi ghi. 4 người thu tiền cùng lúc thì người cuối chờ ~30 s. Phần tự ghi tiền từ ngân hàng dùng cùng khoá này nên cũng xếp hàng chung.
6. **Ước tính trong kế hoạch quá lạc quan.** Kế hoạch đoán "vài trăm mili-giây tới vài giây"; thực tế với trung tâm 1 năm đã 12–14 s cho màn hình chính.

## Đề xuất (R5, làm ngay sau R1)

Theo thứ tự lợi nhiều, rủi ro ít trước. Mỗi bước đo lại bằng bài đo này.

| # | Việc | Dự kiến |
|---|---|---|
| 1 | Tính "đã trả" của **mọi** khoản thu **một lần** (một bảng tra theo mã khoản thu) thay vì duyệt lại mọi biên lai cho từng khoản. Không đổi kết quả, chỉ đổi cách tính | Tổng quan và danh sách khoản thu từ hàng chục–hàng trăm giây xuống còn bằng "đọc + lập khoản thu" (~6 s với 3 năm) |
| 2 | Màn hình chỉ đọc thì đọc **không theo dõi thay đổi** (`AsNoTracking`), chỉ đọc các cột cần | Đọc cả trung tâm từ ~2,4 s xuống gần mức của Postgres |
| 3 | Đưa việc lập khoản thu cho kỳ mới ra **chương trình chạy nền** (việc định kỳ trong `ops.scheduled_jobs`, PR 7). Màn hình không phải chạy `Sync` nữa | Bỏ ~4 s mỗi lần mở màn hình |
| 4 | Khi ghi tiền, chỉ đọc khoản **còn nợ** và biên lai **còn dư** của **một học sinh**, không đọc cả trung tâm | Thời gian giữ khoá sổ từ ~8 s xuống vài chục mili-giây; hết cảnh xếp hàng |
| 5 | Lưu sẵn tổng "đã trả" trên khoản thu, cập nhật cùng lúc khi ghi tiền; đối soát đêm kiểm tra lại | Màn hình chỉ đọc đúng trang đang xem (H1 bước 4) |

Bước 1 và 2 nhỏ, không đổi dữ liệu, có thể làm trong một PR. Bước 3–5 đổi cách lập khoản thu và ghi tiền nên cần test kỹ hơn, mỗi bước một PR.

## Sau khi sửa bước 1 và 2 (03/12/2026)

Đã làm:

- **Bước 1:** `CenterLedger` tính "đã trả" của mọi khoản thu một lần rồi cập nhật ngay khi tiền được phân bổ, trả lại hay khi huỷ biên lai (huỷ biên lai giờ đi qua `CenterLedger.VoidReceipt`). Cũng bỏ ba chỗ duyệt lặp khác cùng kiểu: `Sync` tìm khoản thu của từng lần ghi danh bằng bảng tra thay vì duyệt mọi khoản thu cho mỗi kỳ; tìm lần ghi danh của một khoản thu bằng bảng tra; xem biên lai không dựng lại bảng mọi khoản thu cho từng biên lai.
- **Bước 2:** màn hình chỉ đọc đọc trung tâm **không theo dõi thay đổi**. Việc "có gì cần lưu không" giờ do chính `CenterLedger` báo (`Changed`, cùng các khoản thu và mốc kỳ mới) thay vì Entity Framework dò lại mọi đối tượng. Test `RealPostgresTuitionSnapshotTests` giữ đúng điều này: một học sinh nghỉ giữa kỳ, màn hình đầu tiên mở ra phải lưu việc đóng kỳ sớm; bỏ cờ `Changed` ở đó thì test đỏ.

Cùng bài đo, cùng máy (giá trị giữa, mili-giây):

| Bước | 1 năm: trước | 1 năm: sau | 3 năm: trước | 3 năm: sau |
|---|---:|---:|---:|---:|
| Đọc cả trung tâm từ database | 746 | 352 | 2.408 | 883 |
| Đọc + lập khoản thu trong bộ nhớ | 1.139 | 280 | 6.221 | 521 |
| Tổng quan học phí | 14.058 | 307 | 188.552 | 1.120 |
| Danh sách khoản thu, trang đầu | 11.828 | 405 | 67.504 | 1.111 |
| Danh sách khoản thu, tìm theo tên | 14.508 | 386 | 183.164 | 2.223 |
| Học phí các lớp | 2.074 | 295 | 9.922 | 872 |
| Tài khoản một học sinh | 1.371 | 276 | 7.553 | 673 |
| Biên lai, trang đầu | 1.330 | 283 | 7.140 | 650 |
| Ghi một lần thu tiền (giữ khoá sổ) | 1.334 | 812 | 8.059 | 1.859 |
| 4 người thu tiền cùng lúc, người cuối | 4.463 | 1.533 | 22.973 | 5.660 |

Bài đo cả hai trung tâm giờ chạy khoảng 2,5 phút thay vì 47 phút.

Còn lại:

- **Ghi tiền vẫn giữ khoá sổ ~1,9 s** với trung tâm 3 năm (người thứ 4 chờ ~5,7 s), vì vẫn đọc cả trung tâm *có theo dõi* rồi lập khoản thu trước khi ghi. Đây là bước 3 và 4.
- Số đo dao động giữa các lần chạy trên máy lập trình (ví dụ "ghi một lần thu tiền" của trung tâm 1 năm: 358 ms ở một lần đo chỉ có bước 1, 812 ms ở lần này, dù bước 2 không đụng tới đường ghi). So sánh nên xem độ lớn (giây so với phút), không phải từng chục mili-giây.

## Sau khi sửa bước 4 (04/12/2026)

Làm bước 4 trước bước 3, vì đây là chỗ người dùng phải chờ và xếp hàng.

- **Khoá theo học sinh.** Ghi tiền giờ lấy khoá sổ của trung tâm ở chế độ *dùng chung* (`pg_advisory_xact_lock_shared`), rồi khoá riêng của học sinh đó (`TuitionStore.BeginStudentGuardAsync`). Ghi tiền cho các học sinh khác nhau chạy song song. Mọi việc khác vẫn lấy khoá sổ *độc quyền* như cũ (lập khoản thu khi màn hình cần lưu, đổi học phí, giảm giá, huỷ biên lai, ngân hàng tự ghi, bảng lương), nên vẫn chờ mọi lần ghi tiền đang chạy và ngược lại. Luôn khoá trung tâm trước, học sinh sau, nên không thể có hai bên chờ nhau mãi.
- **Chỉ đọc một học sinh.** `CenterLedger.LoadStudentAsync` đọc lớp, học phí, mốc kỳ, danh sách học sinh của cả trung tâm (ít dòng, cần để theo hồ sơ đã gộp), còn ghi danh, buổi học, khoản thu, giảm giá, biên lai chỉ của học sinh đó và các hồ sơ đã gộp vào họ. Rồi lập khoản thu kỳ mới **chỉ cho học sinh đó** và ghi tiền như trước.
- **Quay về khoá cả trung tâm** khi việc lập khoản thu chạm tới dòng dùng chung: lớp chưa có mốc kỳ đầu, hoặc còn dòng của hồ sơ đã gộp chưa chuyển sang hồ sơ mới (`CenterLedger.LeftScope`). Khi đó làm lại đúng như trước bước 4.
- Số biên lai vẫn cấp từ một bộ đếm của trung tâm (khoá dòng tới lúc lưu), nên các lần ghi tiền chỉ nối nhau ở đoạn cuối, vài mili-giây.
- Test `RealPostgresTuitionStudentPaymentTests`: (1) khi khoá của học sinh B đang bị giữ, ghi tiền cho A vẫn chạy, lập đúng kỳ mới của A và không lập cho B; khi khoá cả trung tâm đang bị giữ, ghi tiền cho B phải chờ, rồi lập và trả kỳ mới của B. (2) lớp chưa có mốc kỳ và hồ sơ vừa gộp thì quay về khoá cả trung tâm, kết quả giống trước.

Bài đo (giá trị giữa, mili-giây):

| Bước | 1 năm: sau bước 2 | 1 năm: sau bước 4 | 3 năm: sau bước 2 | 3 năm: sau bước 4 |
|---|---:|---:|---:|---:|
| Ghi một lần thu tiền (cả lần gọi) | 812 | 29 | 1.859 | 26 |
| 4 người thu tiền cùng lúc, người cuối | 1.533 | 112 | 5.660 | 45 |

Các màn hình chỉ đọc không đổi ở bước này; lần đo này chúng nhanh hơn lần trước (ví dụ tổng quan 3 năm 579 ms so với 1.120 ms) chỉ vì máy dao động giữa các lần chạy.

Còn lại:

- Ngân hàng tự ghi (`PaymentBooker`), gán chuyển khoản bằng tay (`PaymentQueue`), mã QR, huỷ biên lai, chỉnh khoản thu, giảm giá vẫn đọc cả trung tâm dưới khoá độc quyền. Có thể chuyển dần sang khoá theo học sinh theo cùng cách nếu cần.
- Bước 3 (lập khoản thu bằng việc chạy nền) và bước 5 (lưu sẵn tổng "đã trả") chưa làm. Màn hình chỉ đọc với trung tâm 3 năm vẫn ~0,5–1 s.

## Thống kê truy vấn chậm (H2)

`compose.yaml` bật thư viện `pg_stat_statements` cho Postgres, và DbMigrator tự tạo extension khi thư viện đã bật. Xem các câu lệnh tốn thời gian nhất:

```sql
SELECT calls, round(total_exec_time) AS total_ms, round(mean_exec_time::numeric, 1) AS mean_ms,
       rows / greatest(calls, 1) AS rows_per_call, left(query, 120) AS query
FROM pg_stat_statements ORDER BY total_exec_time DESC LIMIT 20;

SELECT pg_stat_statements_reset();   -- bắt đầu đếm lại
```

- **Docker (máy lập trình và máy chủ):** đã bật sẵn. Database tạo trước khi có thay đổi này cũng dùng được, vì thư viện được bật bằng tham số khởi động, không phải lúc tạo database; chỉ cần `docker compose up -d` lại để Postgres khởi động với tham số mới, rồi chạy DbMigrator.
- **PostgreSQL cài trên Windows:** mở `postgresql.conf`, đặt `shared_preload_libraries = 'pg_stat_statements'`, khởi động lại dịch vụ PostgreSQL, rồi chạy một lần bằng tài khoản `postgres`: `CREATE EXTENSION IF NOT EXISTS pg_stat_statements;` trong database `tutor_management`. Không bật cũng không sao: DbMigrator chỉ ghi một dòng thông báo rồi chạy tiếp.
