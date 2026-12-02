# Kế hoạch sửa mục 2: Cách tổ chức code và độ dễ bảo trì

Liên quan: [KE-HOACH-KIEN-TRUC-VA-VAN-HANH.md](KE-HOACH-KIEN-TRUC-VA-VAN-HANH.md), mục 2 (A1 → A10).
Trạng thái: **kế hoạch đã chốt, sẵn sàng làm PR 1**. Ngày lập và chốt: 02/12/2026.

## Quyết định đã chốt (02/12/2026)

| # | Câu hỏi | Chốt | Ảnh hưởng tới kế hoạch |
|---|---|---|---|
| C1 | CI chạy test khi nào | **Mọi PR chạy đủ**, kể cả test Postgres thật | Workflow `backend-ci` luôn bật Postgres tạm |
| C2 | CI cho frontend | **Làm luôn** | Thêm PR 2b ở repo `QuanLyDayThemFE`: lint, kiểm tra kiểu TypeScript, build |
| C3 | Công cụ theo dõi | **Seq** | Thêm hộp Seq vào Compose (dev và prod). API và Worker gửi log, tracing qua OpenTelemetry tới Seq. Đổi công cụ sau chỉ cần đổi cấu hình |
| C4 | Chạy ở đâu | **Một VPS + Docker Compose** | Postgres chạy trong Compose trên VPS, nên sao lưu (A6) là bắt buộc |
| C5 | Frontend chạy ở đâu | **Cùng VPS, qua Caddy** | Caddy chia đường: `/api/*` vào backend, còn lại vào Next.js. Cùng tên miền nên cookie đăng nhập giữ nguyên `SameSite=Lax`. Thêm Dockerfile cho frontend (PR 2b hoặc PR 4) |
| C6 | Cloudflare | **Có Cloudflare** đứng trước | Thứ tự: người dùng → Cloudflare → Caddy → API. Caddy chỉ tin IP do Cloudflare chuyển tới (dải IP công bố của Cloudflare), API chỉ tin Caddy. Tường lửa VPS chỉ mở cổng 80/443 cho dải IP Cloudflare |
| C7, C8 | Sao lưu | **Mất tối đa vài phút, lưu trên Backblaze B2** | Dùng WAL-G sao lưu liên tục lên B2. Giữ mặc định **30 ngày** (đổi được bằng cấu hình) |
| C9 | Khoá bí mật | **File + Docker secrets** | Hệ thống đọc khoá từ `/run/secrets/`. Không thêm dịch vụ quản lý khoá |

Mỗi phần dưới đây ghi: hiện tại thế nào, sẽ sửa gì, file nào bị đụng tới, làm sao biết là xong, và câu hỏi cần bạn chốt (nếu có). Các việc được gom thành **8 PR nhỏ** (PR: một gói thay đổi gửi lên GitHub để xem lại trước khi gộp vào nhánh chính), làm theo thứ tự ở mục cuối.

---

## A2 + A4. Sửa mã theo dõi yêu cầu và file đóng gói Docker (PR 1)

Gộp chung vì cả hai nhỏ, không cần chốt gì, và nên làm trước để các PR sau dùng được.

### A2. Mã theo dõi yêu cầu (*correlation id*)

**Hiện tại:** `CorrelationIdMiddleware` lấy nguyên giá trị header `X-Correlation-ID` mà phía người dùng gửi lên, dùng luôn làm mã ghi vào log và trả lại trong response. Không giới hạn độ dài hay ký tự.

**Sửa:**
- Chỉ nhận mã dài 1–64 ký tự, gồm chữ, số, `-`, `_`, `.`. Sai thì bỏ qua.
- Không có mã hợp lệ thì dùng mã của *Activity* (mã theo chuẩn W3C mà .NET tự sinh cho mỗi yêu cầu, sau này công cụ theo dõi ở A3 cũng dùng mã này). Nhờ vậy một mã duy nhất xuyên suốt log, tracing và response.
- Mã client gửi lên (nếu hợp lệ) được ghi thêm vào log dưới tên riêng `client_correlation_id`, không thay thế mã của hệ thống.

**File:** `src/Hosts/TutorManagement.Api/Middleware/CorrelationIdMiddleware.cs`, thêm test mới trong `tests/IntegrationTests`.

**Xong khi:** test gửi header dài 10.000 ký tự hoặc có ký tự xuống dòng thì response vẫn trả mã hợp lệ do hệ thống sinh; header hợp lệ thì được ghi lại.

### A4. File đóng gói Docker

**Hiện tại:** 3 Dockerfile (API, Worker, DbMigrator) đều `COPY . .` rồi mới tải thư viện, nên sửa một dòng code là phải tải lại toàn bộ thư viện. Không có `.dockerignore` (danh sách file không đưa vào khi đóng gói), nên cả `bin/`, `obj/`, `.vs/` cũng bị gửi vào. Chương trình chạy bằng quyền cao nhất (*root*). Không có bước tự kiểm tra sức khoẻ.

**Sửa:**
- Thêm `backend/.dockerignore`: bỏ `**/bin`, `**/obj`, `**/.vs`, `tests/`, `docs/`, `.local/`, `.env*`.
- Mỗi Dockerfile: copy các file `*.csproj`, `Directory.Build.props`, `Directory.Packages.props`, `global.json` trước, chạy `restore`, rồi mới copy code. Lần build sau, nếu không đổi thư viện, bước tải được dùng lại từ bộ nhớ đệm.
- Chạy bằng tài khoản thường `app` (image .NET 8 trở lên có sẵn tài khoản này): `USER $APP_UID`.
- API: `HEALTHCHECK` gọi `/health/live`. Worker: kiểm tra file "còn sống" (làm ở A3). DbMigrator chạy xong là thoát nên không cần.
- Gắn nhãn phiên bản (commit, ngày build) vào image để biết máy chủ đang chạy bản nào.

**File:** 3 file `src/Hosts/*/Dockerfile`, `backend/.dockerignore` (mới).

**Xong khi:** `docker compose build` lần hai (không đổi thư viện) chỉ build lại phần code; `docker compose exec api whoami` ra `app`; `docker ps` hiện API ở trạng thái `healthy`.

**Câu hỏi:** không có.

---

## A1. Kiểm tra code tự động bằng GitHub Actions (PR 2)

**Hiện tại:** repo `zeit2808/TutorManagementSystem` không có thư mục `.github/`. Bộ test có 3 phần:

- `ArchitectureTests`: kiểm tra các khối không dùng lẫn của nhau.
- `ContractTests`: so tài liệu API với bản chụp đã lưu, để biết khi nào API đổi làm frontend phải sửa theo.
- `IntegrationTests`: phần lớn chạy với Postgres thật. Các test này tự bỏ qua nếu không có biến `TM_E2E_CONNECTION_STRING` hoặc `TM_RUN_LOCAL_E2E=1`.

Hiện mọi thứ chỉ chạy tay trong Visual Studio.

**Sửa:** thêm `.github/workflows/backend-ci.yml`, chạy mỗi khi mở hoặc cập nhật PR và khi gộp vào `main`, gồm các bước:

1. Cài .NET đúng phiên bản trong `global.json`, lưu bộ nhớ đệm thư viện NuGet để lần sau nhanh hơn.
2. Build toàn bộ solution ở chế độ Release. Dự án đã bật "coi cảnh báo là lỗi" nên mọi cảnh báo mới đều làm build đỏ.
3. Bật một Postgres 17 tạm (*service container*: một hộp Docker chạy kèm trong lúc CI chạy, xong thì xoá).
4. Chạy `DbMigrator` để tạo bảng trong database tạm đó.
5. Chạy cả 3 bộ test, với `TM_E2E_CONNECTION_STRING` trỏ vào database tạm. Vì database mới tinh nên không bị lẫn dữ liệu rác như trên máy bạn.
6. Lưu kết quả test thành file để xem trên GitHub khi có test đỏ.

Thêm:
- `.github/dependabot.yml`: mỗi tuần tự mở PR khi thư viện NuGet, image Docker hoặc GitHub Actions có bản mới.
- CodeQL (công cụ miễn phí của GitHub, quét lỗ hổng bảo mật trong code C#), chạy mỗi tuần và mỗi PR.
- Một workflow kiểm tra build Docker (chỉ build, không đẩy image đi đâu), để biết Dockerfile còn chạy được.

**Việc bạn phải tự làm trên GitHub** (tôi không bật được thay bạn): vào Settings → Branches → thêm quy tắc cho `main`: bắt buộc qua PR và bắt buộc bước `backend-ci` xanh mới được gộp.

**Xong khi:** một PR thử có test cố ý đỏ thì GitHub chặn nút gộp; PR bình thường xanh trong khoảng dưới 10 phút.

**Câu hỏi cần chốt:**
- **C1.** Chạy toàn bộ test (cả test Postgres thật) ở **mọi PR**, hay mỗi PR chỉ chạy test nhanh, còn test Postgres chạy mỗi đêm? *Khuyến nghị: mọi PR.* Test thanh toán và học phí là phần dễ hỏng nhất, chạy ban đêm thì lỗi bị phát hiện muộn.
- **C2.** Repo frontend `QuanLyDayThemFE` có cần CI luôn trong đợt này không (lint, kiểm tra kiểu TypeScript, build)?

---

## A3. Log có cấu trúc, công cụ theo dõi và báo "còn sống" (PR 3)

**Hiện tại:** API, Worker và DbMigrator đều in log bằng `SimpleConsole`, dạng chữ một dòng. Không đo số liệu (bao nhiêu yêu cầu, chậm bao nhiêu). Không có *tracing* (ghi lại đường đi của một yêu cầu: vào API → câu lệnh database nào → gọi SePay → mất bao lâu ở mỗi bước). Worker treo thì không ai biết.

**Sửa:**

1. **Log dạng JSON** (mỗi dòng log là một bản ghi có các trường như thời gian, mức độ, nội dung, mã yêu cầu, mã trung tâm…; máy đọc và lọc được). Bật bằng cấu hình `Logging:Format = Json`. Khi lập trình vẫn để dạng chữ cho dễ đọc.
2. Mỗi dòng log tự gắn: mã yêu cầu (từ A2), mã người dùng, mã trung tâm (nếu có trong đường dẫn). Không bao giờ ghi mật khẩu, token, khoá bí mật (đã có quy tắc này, sẽ thêm test kiểm tra).
3. **OpenTelemetry** cho API và Worker: thu số liệu và tracing của ASP.NET Core, HttpClient (gọi SePay, Google), Npgsql (database). Chỉ gửi đi khi có cấu hình địa chỉ nhận (`OTEL_EXPORTER_OTLP_ENDPOINT`); không cấu hình thì tắt, không ảnh hưởng gì.
4. Thêm vài số liệu nghiệp vụ: số email gửi được/lỗi, số giao dịch kéo về, số biên lai tự ghi, độ trễ chuyển tiền → biên lai, số lần đăng nhập Google lỗi.
5. **Worker báo còn sống:** mỗi vòng lặp của 3 phần chạy nền ghi thời điểm vào một file nhỏ trong hộp Docker. `HEALTHCHECK` của Worker kiểm tra file này; quá 2 phút không cập nhật thì Docker đánh dấu `unhealthy` (và Uptime Kuma ở mục 7 có thể báo cho bạn).
6. Worker dùng chung cách cấu hình kết nối database như API (`DatabaseConnectionPool.Tune`), hiện Worker chưa dùng.

**File:** `Program.cs` của 3 host, `Worker.cs`, `PaymentWorker.cs`, `PaymentOpsWorker.cs`, `Directory.Packages.props` (thêm gói OpenTelemetry), file mới cho heartbeat và cấu hình log.

**Xong khi:** log trong Docker là JSON có mã yêu cầu; dừng hẳn vòng lặp Worker (giả lập) thì sau 2 phút `docker ps` hiện `unhealthy`; có cấu hình địa chỉ nhận thì thấy được tracing của một yêu cầu thu tiền, gồm từng câu lệnh database.

**Câu hỏi cần chốt:**
- **C3.** Dùng công cụ nào để **xem** log, số liệu và tracing?
  - (a) **Seq**: một hộp Docker, giao diện tìm log rất dễ dùng, bản miễn phí cho một người. Đơn giản nhất. *Khuyến nghị cho giai đoạn đầu.*
  - (b) **Grafana + Prometheus + Loki + Tempo** tự cài: đầy đủ nhất, vẽ được bảng theo dõi, nhưng 4–5 hộp Docker, tốn RAM (khoảng 1–2 GB) và công cài đặt.
  - (c) **Grafana Cloud** bản miễn phí + **Sentry** bản miễn phí: không phải tự cài, nhưng log gửi ra dịch vụ bên ngoài (có giới hạn dung lượng miễn phí).
  
  Code ở A3 dùng chuẩn OpenTelemetry nên đổi công cụ sau này chỉ cần đổi cấu hình, không phải sửa code.

---

## A5 + A8. Tách Docker Compose cho máy lập trình và máy chủ thật, thêm Caddy (PR 4)

**Hiện tại:** một file `docker-compose.yml` duy nhất:
- Đặt chế độ `Development`, nên trang thử API (Swagger) và trang `/dev/google-login` bị mở.
- Mở cổng database 5432 ra ngoài.
- Không có HTTPS. SePay bắt buộc gửi webhook tới một địa chỉ HTTPS công khai.
- Email khi lập trình ghi ra file, phải mở thư mục để xem.
- Bộ đếm chống spam đăng nhập nằm trong bộ nhớ từng máy (A8). Chạy một máy thì ổn.

**Sửa:**

| File | Dùng khi | Nội dung |
|---|---|---|
| `compose.yaml` | Mọi nơi | Khai báo chung: postgres, db-migrator, api, worker, mạng nội bộ, ổ đĩa lưu dữ liệu |
| `compose.override.yaml` | Máy lập trình (Docker tự đọc file này) | Chế độ Development, mở cổng 5432 và 8080, thêm **Mailpit** (hộp thư giả, xem email ở `http://localhost:8025`) |
| `compose.prod.yaml` | Máy chủ thật | Chế độ Production; database **không** mở cổng; thêm **Caddy** (tự xin chứng chỉ HTTPS, chuyển yêu cầu vào API); tự khởi động lại khi lỗi; giới hạn RAM/CPU mỗi hộp; giới hạn dung lượng file log để không đầy ổ |
| `deploy/Caddyfile` | Máy chủ thật | Tên miền, HTTPS, nén dữ liệu, header bảo mật, giới hạn kích thước yêu cầu |
| `.env.prod.example` | Máy chủ thật | Danh sách biến cần điền, không chứa giá trị thật |

Kèm theo:
- API tin địa chỉ IP thật của người dùng do Caddy chuyển vào (`RateLimit:TrustedProxies` trỏ đúng Caddy), để giới hạn đăng nhập theo IP vẫn đúng khi đứng sau Caddy (A8).
- Caddy giới hạn số yêu cầu tới `/auth/*` và webhook ở vòng ngoài (A8, lớp bảo vệ thứ hai).
- Image được build trên GitHub và đẩy lên **GHCR** (kho image Docker miễn phí của GitHub). Máy chủ chỉ việc tải về, không cần build.
- Hướng dẫn triển khai từng bước: `backend/docs/TRIEN-KHAI-MAY-CHU.md`.

**Xong khi:** trên máy lập trình, `docker compose up` chạy đủ và email hiện trong Mailpit; trên một VPS thử, `docker compose -f compose.yaml -f compose.prod.yaml up -d` chạy được qua HTTPS, `/swagger` trả 404, cổng 5432 không truy cập được từ ngoài, SePay gửi webhook tới được.

**Câu hỏi cần chốt:**
- **C4.** Chạy máy chủ thật ở đâu?
  - (a) **Một VPS** (máy chủ thuê theo tháng, ví dụ Vultr, DigitalOcean, Hetzner, hoặc nhà cung cấp trong nước như Viettel IDC, BizFly) chạy Docker Compose. Rẻ, đơn giản, đủ cho vài trăm trung tâm. *Khuyến nghị.*
  - (b) VPS cho API + **database do nhà cung cấp quản lý hộ** (tự sao lưu, tự cập nhật). Đắt hơn, đỡ việc sao lưu ở A6.
  - (c) Chưa có kế hoạch: tôi làm sẵn cho (a), đổi sau được.
- **C5.** Frontend Next.js chạy ở đâu: **cùng VPS** (Caddy chia đường: `/api` vào backend, còn lại vào frontend) hay trên **Vercel** (dịch vụ chạy Next.js, có bản miễn phí)? Ảnh hưởng tới cookie đăng nhập: cùng tên miền thì đơn giản nhất.
- **C6.** Đã có **tên miền** chưa? Có muốn đặt **Cloudflare** đứng trước (miễn phí, chặn tấn công, che IP máy chủ) không? Nếu có Cloudflare thì danh sách IP tin cậy ở A8 phải thêm dải IP của Cloudflare.

---

## A6. Sao lưu và khôi phục database (PR 5)

**Hiện tại:** không có sao lưu. Ổ cứng VPS hỏng hoặc lỡ tay xoá là mất toàn bộ dữ liệu, kể cả biên lai và giao dịch tiền.

**Sửa (phụ thuộc C7, C8):**
- Thêm hộp Docker sao lưu chạy cạnh Postgres:
  - Nếu chọn sao lưu liên tục: **WAL-G** (gửi liên tục từng thay đổi của database lên kho lưu trữ, cộng một bản đầy đủ mỗi đêm). Khôi phục được về đúng thời điểm bất kỳ, mất tối đa vài phút dữ liệu.
  - Nếu chọn sao lưu hằng đêm: `pg_dump` mỗi đêm, nén, mã hoá, đẩy lên kho lưu trữ. Đơn giản hơn, nhưng có thể mất tới gần 24 giờ dữ liệu.
- Bản sao lưu được **mã hoá** trước khi gửi đi (dữ liệu có thông tin học sinh và tài chính).
- Script khôi phục `deploy/restore.sh` và hướng dẫn từng bước.
- **Diễn tập khôi phục** mỗi tháng: dựng một database tạm từ bản sao lưu, chạy kiểm tra đối soát (K17) trên đó để chắc dữ liệu đúng. Có thể tự động hoá bằng GitHub Actions chạy theo lịch.
- Cảnh báo khi bản sao lưu gần nhất cũ hơn 26 giờ.
- Hướng dẫn riêng cho phần tiền: khôi phục về thời điểm cũ thì các giao dịch SePay sau thời điểm đó sẽ được **lần kéo kế tiếp tự lấy lại** (nhờ chống trùng hai lớp), nên không mất tiền và không ghi trùng. Cần ghi rõ để người vận hành không ghi tay lại.

**Xong khi:** xoá thử database trên VPS thử rồi khôi phục được; số liệu đối soát khớp trước và sau.

**Câu hỏi cần chốt:**
- **C7.** Chấp nhận mất tối đa bao nhiêu dữ liệu khi có sự cố?
  - (a) **Vài phút** → WAL-G sao lưu liên tục. *Khuyến nghị*, vì có dữ liệu tiền.
  - (b) **Tối đa 1 ngày** → `pg_dump` hằng đêm.
- **C8.** Lưu bản sao lưu ở đâu? (Phải là **nơi khác** với VPS.)
  - (a) **Cloudflare R2** (không tính phí tải về, 10 GB đầu miễn phí). *Khuyến nghị.*
  - (b) Backblaze B2 (rẻ).
  - (c) Amazon S3.
  
  Và giữ bao lâu: 30 ngày, 90 ngày hay 1 năm?

---

## A7. Cất khoá bí mật và quy trình thay khoá (PR 6)

**Hiện tại:** các khoá bí mật nằm trong User Secrets (khi lập trình) hoặc biến môi trường:
- `Jwt:SigningKey`: khoá ký phiên đăng nhập. Lộ khoá này thì kẻ xấu tự tạo được phiên đăng nhập của bất kỳ ai.
- `Payments:EncryptionKeys:*`, `Payments:FingerprintKey`: khoá mã hoá thông tin kết nối SePay của các trung tâm.
- Mật khẩu SMTP, mật khẩu database.

Biến môi trường dễ lộ (hiện trong `docker inspect`, trong log khi lỗi). Đã thiết kế được nhiều khoá mã hoá cùng lúc (có `key_id`), nhưng chưa có công cụ mã hoá lại dữ liệu cũ khi thay khoá.

**Sửa:**
1. Hệ thống đọc thêm khoá từ **file** trong `/run/secrets/` (cách Docker secrets hoạt động: mỗi khoá là một file chỉ hộp đó đọc được, không hiện trong biến môi trường). Vẫn đọc được biến môi trường như cũ để không phá cách đang chạy.
2. Khi khởi động ở chế độ Production, **từ chối chạy** nếu thiếu khoá hoặc khoá quá ngắn, thay vì chạy rồi lỗi giữa chừng.
3. Thêm lệnh `DbMigrator reencrypt-payment-secrets`: đọc mọi cấu hình SePay, giải mã bằng khoá cũ, mã hoá lại bằng khoá đang dùng, cập nhật `key_id`. Chạy lại nhiều lần vẫn an toàn.
4. Quy trình thay khoá ký đăng nhập: cho phép 2 khoá cùng lúc (khoá mới để ký, khoá cũ chỉ để kiểm tra) trong khoảng 15 phút (thời hạn của phiên đăng nhập ngắn), nên người dùng không bị đăng xuất khi thay khoá.
5. Hướng dẫn `backend/docs/THAY-KHOA-BI-MAT.md`: khi nào thay, thay từng bước, làm gì nếu nghi lộ khoá.

**Xong khi:** test: thay khoá mã hoá → chạy lệnh mã hoá lại → bỏ khoá cũ → Worker vẫn kéo được giao dịch SePay; thay khoá ký → phiên cũ còn dùng được tới khi hết hạn.

**Câu hỏi cần chốt:**
- **C9.** Cất khoá trên máy chủ bằng cách nào?
  - (a) **File trên VPS**, chỉ tài khoản quản trị đọc được, gắn vào hộp Docker dưới dạng Docker secrets. Không cần thêm dịch vụ. *Khuyến nghị cho một VPS.*
  - (b) **Infisical** (dịch vụ quản lý khoá bí mật, có bản miễn phí hoặc tự cài): có lịch sử ai xem/sửa khoá, chia quyền cho nhiều người. Đáng làm khi có nhiều người cùng vận hành.

---

## A9. Bảng lịch việc cho chương trình chạy nền (PR 7)

**Hiện tại:** trong `Worker.cs`, một vòng lặp vừa gửi email, vừa dọn nhật ký bảo mật cũ, vừa chạy lập khoản thu và nhắc nợ mỗi giờ. "Giờ chạy lần tới" nằm trong bộ nhớ:
- Khởi động lại Worker là chạy lại ngay.
- Chạy 2 Worker thì nhắc nợ chạy 2 lần mỗi giờ (không gửi trùng nhờ chống trùng, nhưng tốn).
- Nhắc nợ chạy lâu thì email bị chậm theo, vì chung vòng lặp.

**Sửa:**
- Bảng mới `ops.scheduled_jobs`: tên việc, lần chạy tới, ai đang giữ việc và giữ tới khi nào, lần chạy xong gần nhất, lỗi gần nhất. Dùng đúng cách nhận việc bằng *lease* (giữ chỗ có thời hạn: Worker nhận việc thì ghi "tôi giữ tới 10:05"; Worker chết thì quá giờ đó Worker khác nhận lại) như các bảng email và thanh toán đang dùng.
- Một bộ chạy việc chung nhỏ, đặt trong `BuildingBlocks`. Mỗi việc khai báo tên và nhịp chạy.
- Chuyển sang bộ này: lập khoản thu và nhắc nợ (mỗi giờ), dọn nhật ký bảo mật (mỗi ngày). Đối soát 02:00 và email tổng hợp 07:00 của thanh toán đang có cách riêng chạy đúng, có thể chuyển sau.
- Gửi email ở lại vòng lặp riêng, không còn bị nhắc nợ làm chậm.
- Màn quản trị (sau này) đọc được bảng này để biết việc nào chạy lúc nào, lỗi gì.

Không dùng Hangfire hay Quartz (thư viện lập lịch có sẵn): chúng thêm nhiều bảng và một cách làm khác hẳn, trong khi cách giữ chỗ bằng Postgres đã có sẵn và đã được test kỹ.

**File:** `BuildingBlocks/TutorManagement.Infrastructure` (bộ chạy việc + migration), `Worker.cs`, `DbMigrator/Program.cs` (tạo schema `ops`).

**Xong khi:** test chạy 2 Worker cùng lúc thì mỗi giờ nhắc nợ chạy đúng 1 lần; khởi động lại Worker không chạy lại việc vừa chạy; nhắc nợ chạy chậm thì email vẫn đi đúng nhịp.

**Câu hỏi:** không có.

---

## A10. Test kiểm tra các chỗ đọc chéo giữa các khối (PR 8)

**Hiện tại:** khối Tài chính đọc thẳng bảng của khối Học vụ bằng câu lệnh SQL viết tay (`TuitionAcademicsReader`, `PayrollAcademicsReader`, phần đọc học sinh của thanh toán). Nếu sau này đổi tên cột bên Học vụ, code vẫn build được, chỉ lỗi khi chạy thật.

**Sửa:**
- Bộ test chạy từng hàm đọc trên database có đủ migration (chạy trong CI ở A1), kiểm tra mọi cột được đọc đều tồn tại và đúng kiểu.
- Thêm vào `ArchitectureTests` quy tắc: chỉ các file tên `*Reader` trong Infrastructure mới được viết SQL chạm vào schema của khối khác. Tìm được chỗ vi phạm là test đỏ.
- Ghi danh sách các chỗ đọc chéo vào tài liệu kiến trúc, để khi sửa bảng Học vụ biết phải xem những đâu.

**Xong khi:** đổi tên thử một cột trong `academics.sessions` thì test đỏ, chỉ đúng hàm đọc bị ảnh hưởng.

**Câu hỏi:** không có.

---

## Thứ tự làm

| Thứ tự | PR | Nội dung | Cần chốt trước | Ước lượng |
|---|---|---|---|---|
| 1 | PR 1 | A2 + A4: mã theo dõi yêu cầu, Dockerfile, `.dockerignore` | Không | Nhỏ |
| 2 | PR 2 | A1: GitHub Actions, Dependabot, CodeQL | C1, C2 | Nhỏ |
| 2b | PR 2b (repo frontend) | CI frontend: lint, kiểm tra kiểu, build; Dockerfile Next.js | C2, C5 | Nhỏ |
| 3 | PR 3 | A3: log JSON, OpenTelemetry, Worker báo còn sống | C3 | Vừa |
| 4 | PR 7 | A9: bảng lịch việc | Không | Vừa |
| 5 | PR 8 | A10: test đọc chéo | Không | Nhỏ |
| 6 | PR 4 | A5 + A8: Compose dev/prod, Caddy, Mailpit, GHCR | C4, C5, C6 | Vừa |
| 7 | PR 5 | A6: sao lưu, khôi phục, diễn tập | C7, C8 | Vừa |
| 8 | PR 6 | A7: khoá bí mật, thay khoá | C9 | Vừa |

PR 1, 2, 7, 8 không phụ thuộc vào máy chủ nên làm trước. PR 4, 5, 6 cần biết chạy ở đâu (C4) nên làm sau khi bạn chốt. PR 2 nên vào sớm để các PR sau đều được CI kiểm tra.

---

## Tiến độ

### PR 1 (A2 + A4) — xong 02/12/2026

- `CorrelationIdMiddleware`: mã của yêu cầu là trace id W3C của `Activity` (32 ký tự hex), hoặc mã server tự có khi không có `Activity`. Mã client gửi trong `X-Correlation-ID` **không còn thay** mã hệ thống; nếu hợp lệ (1–64 ký tự `A–Z a–z 0–9 . _ -`) thì chỉ được ghi vào log dưới tên `ClientCorrelationId`. Header `traceparent` chuẩn W3C được tôn trọng. Response, `traceId` trong JSON và nhật ký bảo mật dùng chung một mã.
- **Khác với kế hoạch:** thay vì sửa 3 Dockerfile, gộp thành **một** `backend/Dockerfile` có 3 đích (`api`, `worker`, `migrator`); `docker-compose.yml` trỏ vào đó bằng `target`. Bước tải thư viện dùng chung cho cả 3 image và được lưu đệm (đã kiểm: sửa một file `.cs` thì bước `dotnet restore` hiện `CACHED`).
- **Lỗi có sẵn được phát hiện và sửa:** Dockerfile cũ của Worker và DbMigrator dùng image `runtime`, nhưng hai chương trình này cần bộ `Microsoft.AspNetCore.App`, nên **chưa bao giờ khởi động được trong Docker** (migrator thoát mã 150). Giờ cả 3 dùng image `aspnet`.
- Chạy bằng tài khoản `app`; API có `HEALTHCHECK` gọi `/health/live` bằng `bash /dev/tcp` (image không có curl). Image gắn nhãn commit (`GIT_SHA`) và ngày build.
- `.dockerignore` mới: không gửi `bin/`, `obj/`, `tests/`, `docs/`, `.env`… vào khi build.
- Đã kiểm trên Docker 28.4: cả cụm Compose chạy, migrator áp dụng đủ migration và thoát 0, API `healthy`, `whoami` = `app`; header 300 ký tự bị bỏ, `traceparent` được dùng làm mã. Toàn bộ test xanh (Architecture 3, Contract 57, Integration 232 + 29 bỏ qua vì cần Postgres thật).
- **Để lại cho A7:** Worker thiếu khoá `Payments:*` thì phần thanh toán báo lỗi mỗi giây thay vì từ chối khởi động. A7 sẽ kiểm khoá ngay lúc khởi động.

### PR 2 (A1) — xong 02/12/2026

- `.github/workflows/backend-ci.yml` chạy ở mọi PR, mỗi lần gộp vào `main` và khi bấm tay:
  - **build-and-test:** cài .NET theo `global.json`, lưu đệm thư viện NuGet, build Release (cảnh báo = lỗi), bật Postgres 17.6 tạm (cùng image với Compose), chạy `DbMigrator`, rồi chạy **cả 3 bộ test kể cả test Postgres thật** (`TM_E2E_CONNECTION_STRING`). Kết quả test (`.trx`) được lưu 14 ngày để tải về xem khi đỏ.
  - **docker-build (api / worker / migrator):** build 3 image từ `backend/Dockerfile`, không đẩy đi đâu, có bộ đệm của GitHub.
  - PR mới đẩy thêm commit thì lượt chạy cũ bị huỷ cho đỡ tốn thời gian.
- `.github/workflows/codeql.yml`: CodeQL quét bảo mật C# ở mọi PR, trên `main` và mỗi thứ Hai (repo công khai nên miễn phí).
- `.github/dependabot.yml`: mỗi thứ Hai mở PR cập nhật NuGet (gộp bản nhỏ thành một PR, bản lớn tách riêng), image Docker, Compose và GitHub Actions.
- **Phát hiện khi chạy thử y như CI trên Postgres mới tinh:** 4 test (`RealPostgresAuthFlowTests`, `RealPostgresGoogleLoginTests`) có chốt an toàn chỉ cho chạy trên database tên `tutor_management` ở localhost. Database của CI vì vậy được đặt tên đúng là `tutor_management`; chốt an toàn giữ nguyên.
- **Việc bạn tự làm trên GitHub:** Settings → Branches (hoặc Rules → Rulesets) → quy tắc cho `main`: bắt buộc qua PR, bắt buộc các bước `build-and-test`, `docker-build (api)`, `docker-build (worker)`, `docker-build (migrator)` xanh. Có thể thêm `analyze (csharp)` nếu muốn CodeQL cũng chặn gộp.

### PR 2b (CI frontend) — xong 02/12/2026

- Repo `TutorManagementSystemFE`, nhánh `claude/frontend-ci`: workflow `frontend-ci` (lint, kiểm tra kiểu, `npm audit` mức cao, build, build thử Docker image), `Dockerfile` Next.js `standalone` chạy bằng tài khoản `node` với `HEALTHCHECK` ở `/healthz`, Dependabot.
- **Phát hiện khi làm:** Next.js 16.4.2 dính 7 lỗ hổng đã công bố (mọi bản ≤ 16.4.4) và `next build` từ chối chạy; đã nâng lên 16.4.6 trong một commit riêng.

### PR 3 (A3) — xong 02/12/2026

- Project mới `src/BuildingBlocks/TutorManagement.Observability`, dùng chung cho API, Worker, DbMigrator:
  - `Logging:Format=Json` → log JSON, mỗi dòng có `TraceId`/`SpanId` (trùng mã yêu cầu của A2). Mặc định vẫn là dạng chữ.
  - OpenTelemetry 1.21.0 (traces, metrics, logs qua OTLP) chỉ bật khi có `OTEL_EXPORTER_OTLP_ENDPOINT`. Thu ASP.NET Core (bỏ `/health/*`), HttpClient, Npgsql (từng câu SQL, không có giá trị tham số), runtime và mọi meter/source tên `TutorManagement.*`.
- `LogContextMiddleware` (API): gắn `UserId` và `CenterId` vào log và span của yêu cầu đã đăng nhập (chỉ mã dạng GUID).
- Worker: `WorkerHeartbeat` + `WorkerHeartbeatWriter`; 3 vòng chạy nền báo mỗi lượt; image Worker có `HEALTHCHECK` theo file `/tmp/tutor-worker.alive`. Số liệu `tm.worker.loop.failures{loop}`. Worker dùng `DatabaseConnectionPool.Tune` như API (mặc định giữ 2 kết nối).
- Compose: thêm Seq 2026.1 (`127.0.0.1:5380`, không đăng nhập, chỉ cho máy lập trình); API, Worker, migrator ghi log JSON; API và Worker gửi OTLP về Seq.
- Test mới: `ObservabilityTests` (định dạng log, bật/tắt OpenTelemetry, gắn mã người dùng/trung tâm, heartbeat và file heartbeat). Test tham chiếu Worker qua `extern alias worker` vì từ .NET 10 lớp `Program` sinh tự động là `public`, trùng với của API.
- **Đã kiểm trên Docker:** log JSON có `TraceId` đúng với `traceparent` gửi lên; Seq nhận span của yêu cầu đăng nhập kèm span Postgres có câu SQL; Worker `healthy`, và khi đặt `MaxSilenceSeconds=5` (vòng đối soát 30 s mới quay lại) thì Worker ghi log `Critical` và chuyển `unhealthy`.
- **Chưa làm, để lại:** số liệu nghiệp vụ chi tiết (email gửi/lỗi, giao dịch kéo về, biên lai tự ghi, độ trễ chuyển tiền → biên lai, đăng nhập Google lỗi) cần thêm meter trong từng module; test tự động kiểm tra không log mật khẩu/token. Ghi vào PR sau.

### PR 7 (A9) — xong 02/12/2026

- Bảng mới `ops.scheduled_jobs` (migration `InitialOps`, `OpsDbContext` trong `BuildingBlocks/TutorManagement.Infrastructure/Scheduling`; DbMigrator tạo schema `ops` và chạy migration này cùng các module). Mỗi việc một dòng: lần chạy tới, lease (`lease_id`, `lease_until_utc`, `leased_by`), lần bắt đầu / xong / lỗi gần nhất, lỗi gần nhất (tối đa 2000 ký tự), thời gian chạy, số lần chạy, số lần lỗi liên tiếp.
- Bộ chạy việc chung: `IScheduledJob` (trả về `null` hoặc "chạy lại sớm sau X"), `AddScheduledJob<T>(tên, nhịp, lease?, chờ thử lại?)`, `ScheduledJobRunner.RunDueJobsAsync` chạy lần lượt các việc đến giờ. Nhận việc bằng một câu `UPDATE … WHERE next_run_at_utc <= now AND lease hết hạn`, nên nhiều Worker cùng chạy thì mỗi lượt chỉ một Worker làm. Lịch tính từ lúc bắt đầu lượt trước (`bắt đầu + nhịp`). Lỗi thì ghi lại và thử lại sau 5 phút (mặc định). Số liệu `tm.scheduled_job.runs{job,outcome}`, `tm.scheduled_job.duration{job}` và một span cho mỗi lượt chạy.
- Worker: vòng email **chỉ còn gửi email**. Vòng mới `SchedulerWorker` (15 giây kiểm một lần) chạy:
  - `finance.tuition-reminders`: lập khoản thu và nhắc nợ, mỗi giờ;
  - `identity.security-audit-retention`: dọn nhật ký bảo mật, mỗi ngày (còn tồn thì quay lại sau 1 phút, như trước).
- Heartbeat (A3): mỗi vòng có thể khai thời gian im lặng tối đa riêng; vòng lập lịch được im lặng bằng lease dài nhất (30 phút) vì một lượt chạy trọn một việc.
- Test Postgres thật (`RealPostgresScheduledJobTests`): 2 Worker cùng lúc → chạy đúng 1 lần; khởi động lại → không chạy lại trước giờ; lỗi → ghi lỗi, thử lại sau 5 phút rồi xoá lỗi khi thành công; việc tồn → chạy lại sau 1 phút; Worker chết giữ lease → Worker khác nhận lại khi lease hết.
- **Để lại:** đối soát 02:00 và email tổng hợp 07:00 của thanh toán vẫn dùng cách riêng (đã đúng); có thể chuyển sang bảng này sau. Lease chưa tự gia hạn: việc chạy quá 30 phút sẽ có cảnh báo `Scheduled job … ran longer than its lease`. Màn quản trị đọc bảng này chưa làm.

### PR 8 (A10) — xong 02/12/2026

- **Khác với kế hoạch:** đọc chéo không chỉ nằm trong các file `*Reader` của Tài chính. Có **11 file** chạm bảng của khối khác. Trong đó có 2 chỗ **ghi** thẳng vào `iam.email_outbox_messages`: `TuitionStore` (Tài chính) và `ScheduleChangeStores` (Học vụ). Vì vậy quy tắc "chỉ file `*Reader`" sẽ đỏ ngay. Thay vào đó, 11 file hiện có được đăng ký làm mốc; chỗ mới phải đăng ký mới qua được test. Danh sách và hướng xử lý nằm trong [DOC-CHEO-GIUA-CAC-KHOI.md](DOC-CHEO-GIUA-CAC-KHOI.md).
- `ArchitectureTests/CrossModuleSqlTests`: quét `schema.bảng` của khối khác trong mã nguồn các khối, so với danh sách đăng ký. Chỗ mới hoặc chỗ đã bỏ mà danh sách chưa cập nhật đều làm test đỏ. Đã thử thêm một file đọc `academics.*` từ Tài chính: test đỏ và chỉ đúng file đó.
- `IntegrationTests/RealPostgresCrossModuleReaderTests`: gọi mọi hàm của 6 lớp chỉ-đọc (`TuitionAcademicsReader`, `PayrollAcademicsReader`, `TeachingNameReader`, `StudentTimetableStore`, `PersonalScheduleStore`, `RoomArchiveGuard`), tổng 28 hàm, trên database đủ migration. Đã thử đổi tên `academics.teaching_sessions.end_utc`: đúng 6 hàm dùng cột đó đỏ (`42703`), 23 hàm còn lại xanh. Thêm `LocalPostgresTheoryAttribute`.
- `ArchitectureTests`: hàm tìm thư mục backend chuyển sang `ArchitectureTestPaths`, dùng chung cho các test.
- **Để lại:** đưa việc xếp email vào hàng đợi thành một hàm trong `Contracts` của IdentityAccess, để Tài chính và Học vụ không ghi thẳng vào `iam.email_outbox_messages`.

### PR 4 (A5 + A8) — xong 03/12/2026

- `docker-compose.yml` đổi thành 3 file:
  - `compose.yaml`: phần chung (postgres, seq, db-migrator, api, worker), giá trị mặc định chỉ hợp cho máy lập trình.
  - `compose.override.yaml`: Docker tự đọc trên máy lập trình. Build từ mã nguồn, Development, khoá dùng thử công khai, **Mailpit** (`http://localhost:8025`), mở cổng 5432/8080, Seq không đăng nhập.
  - `compose.prod.yaml`: image từ GHCR, Production, Caddy + web (Next.js), `restart: unless-stopped`, giới hạn RAM từng container, log Docker 10 MB × 5. Mọi khoá bí mật bắt buộc (`${VAR:?}`): thiếu một biến thì `docker compose` dừng và báo tên biến. Chỉ Caddy mở cổng (80, 443); Seq chỉ trên `127.0.0.1:5380` (xem qua SSH). API không nhận cấu hình SMTP, chỉ Worker.
- `deploy/Caddyfile`: `/api/*` → API, còn lại → web; `/health/*` trả 404 từ ngoài; HSTS và các header bảo mật, nén, giới hạn thân yêu cầu 2 MB; HTTP tự chuyển sang HTTPS.
- **IP thật (A8):** Caddy chỉ tin `CF-Connecting-IP` khi kết nối đến từ dải IP Cloudflare, rồi **thay** `X-Forwarded-For` bằng IP đó. Caddy có địa chỉ cố định `172.30.0.10` trong mạng Docker cố định; API chỉ tin `X-Forwarded-For` từ đúng địa chỉ này (`RateLimit:TrustedProxies`).
- `.env.prod.example`: danh sách biến cho máy chủ. `.gitignore` chặn `.env.*` (trừ `*.example`) và `deploy/certs/`.
- Workflow `backend-publish`: sau khi `backend-ci` xanh trên `main` (hoặc khi gắn tag `v*`), build đúng commit đó và đẩy 3 image lên GHCR với tag `sha-<7 ký tự>` và `main` / `v…`. Không có tag `latest`.
- Repo frontend, nhánh `claude/frontend-publish`: workflow `frontend-publish` tương tự cho image `tutor-management-web`; `NEXT_PUBLIC_GOOGLE_CLIENT_ID` lấy từ biến repo.
- Hướng dẫn từng bước: [TRIEN-KHAI-MAY-CHU.md](TRIEN-KHAI-MAY-CHU.md). README mục 20 cập nhật.
- **Khác với kế hoạch:**
  - Caddy **không tự xin chứng chỉ**: vì có Cloudflare đứng trước (C6), Caddy dùng chứng chỉ gốc Cloudflare (Full strict).
  - Caddy bản chuẩn **không có** giới hạn số yêu cầu. Lớp giới hạn ngoài cho `/api/v1/auth/` chuyển sang một luật rate limiting của Cloudflare (gói miễn phí có 1 luật), ghi ở bước 2 của hướng dẫn. API vẫn tự giới hạn đăng nhập theo IP.
- **Đã kiểm trên Docker (máy lập trình):**
  - Dev: `docker compose up --build` chạy đủ; một email xếp vào hàng đợi hiện trong Mailpit; Swagger 200.
  - Prod (image dựng sẵn, chứng chỉ tự ký, tên `tutor.test`): trang chủ 200; `/swagger` 404; `/health/ready` 404; `/dev/google-login` 404; API qua Caddy trả 401; HTTP → 308 sang HTTPS; có HSTS, `X-Frame-Options`, gzip; thân yêu cầu 3 MB → 413; Postgres không mở cổng; `db-migrator` thoát 0; api, web, worker `healthy`.
  - IP thật (giới hạn tạm 3 lần/phút): gửi từ máy không phải Cloudflare với `CF-Connecting-IP`/`X-Forwarded-For` giả khác nhau → vẫn bị tính là một người (lần 4 bị 429). Giả lập Cloudflare (cho Caddy tin dải nội bộ): người A bị 429 ở lần 4, người B (gửi kèm `X-Forwarded-For` của A) vẫn 401, tức là API tính theo IP Caddy đưa vào và header giả bị thay.
  - `actionlint` sạch cho cả 2 workflow.
- **Chưa kiểm:** chạy thật trên VPS với Cloudflare, và workflow đẩy GHCR (chỉ chạy được trên GitHub sau khi merge).
- **Để lại:** sao lưu database (PR 5, A6); khoá bí mật dạng file Docker secrets (PR 6, A7). Log khởi động có dòng `libgssapi_krb5.so.2: cannot open shared object file` từ Npgsql: vô hại (không dùng Kerberos), đã có từ trước.
