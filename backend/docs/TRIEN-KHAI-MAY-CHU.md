# Triển khai lên máy chủ thật

Hướng dẫn đưa hệ thống lên **một VPS** chạy Docker Compose, có **Cloudflare** đứng trước và **Caddy** làm cổng vào (C4, C5, C6 trong `KE-HOACH-SUA-MUC-2-TO-CHUC-CODE.md`).

```text
Người dùng ──HTTPS──> Cloudflare ──HTTPS (chứng chỉ gốc Cloudflare)──> Caddy :443 ─┬─ /api/*  ──> api:8080 ──┐
                                                                                    └─ còn lại ──> web:3000   │
                                                       worker (gửi email, thanh toán, việc định kỳ) ──────────┤
                                                       db-migrator (chạy một lần mỗi lần cập nhật) ──────────┼──> postgres
                                                       seq (log, chỉ xem qua đường hầm SSH)  <── log, trace ─┘
```

Chỉ Caddy mở cổng (80, 443). Database, API, Worker không mở cổng nào ra ngoài. Seq chỉ nghe trên `127.0.0.1` của máy chủ.

Các file dùng trên máy chủ (đều nằm trong thư mục `backend/`):

| File | Vai trò |
|---|---|
| `compose.yaml` | Khai báo chung cho mọi môi trường |
| `compose.prod.yaml` | Phần riêng của máy chủ: Production, image từ GHCR, Caddy, giới hạn RAM, xoay vòng log, bắt buộc có mọi khoá bí mật |
| `deploy/Caddyfile` | Định tuyến, chứng chỉ, header bảo mật, IP thật của người dùng |
| `.env.prod` | Giá trị thật (mật khẩu, khoá). Tạo từ `.env.prod.example`, **không bao giờ commit** |
| `deploy/certs/origin.pem`, `origin.key` | Chứng chỉ gốc Cloudflare. **Không commit** (đã có trong `.gitignore`) |

Trên máy lập trình **không** dùng các file này: `docker compose up --build` đọc `compose.yaml` + `compose.override.yaml` (build từ mã nguồn, Development, Mailpit ở `http://localhost:8025`).

---

## Bước 1. Chuẩn bị VPS

Gợi ý: Ubuntu 24.04, tối thiểu 2 vCPU và 4 GB RAM (tổng giới hạn RAM trong `compose.prod.yaml` khoảng 3,8 GB).

```bash
# Docker Engine + Compose plugin (hướng dẫn chính thức: https://docs.docker.com/engine/install/ubuntu/)
curl -fsSL https://get.docker.com | sh
sudo usermod -aG docker "$USER"   # đăng xuất rồi đăng nhập lại

# Tường lửa: chỉ SSH, HTTP, HTTPS
sudo ufw allow OpenSSH
sudo ufw allow 80/tcp
sudo ufw allow 443/tcp
sudo ufw enable
```

> Lưu ý: cổng do Docker mở **bỏ qua** `ufw`. Vì vậy `compose.prod.yaml` cố ý không mở cổng nào ngoài 80/443 của Caddy, và Seq chỉ mở trên `127.0.0.1`. Đừng thêm `ports:` cho postgres/api/worker trên máy chủ.

## Bước 2. Cloudflare

1. Thêm tên miền vào Cloudflare, tạo bản ghi `A` (và `AAAA` nếu VPS có IPv6) trỏ tới IP của VPS, bật **Proxied** (đám mây màu cam).
2. **SSL/TLS → Overview:** chọn **Full (strict)**.
3. **SSL/TLS → Edge Certificates:** bật **Always Use HTTPS**.
4. **Security → WAF → Rate limiting rules** (gói miễn phí có 1 luật): giới hạn lớp ngoài cho đăng nhập, ví dụ
   - Nếu: `URI Path` bắt đầu bằng `/api/v1/auth/`
   - Giới hạn: 20 yêu cầu / 10 giây cho mỗi IP, hành động **Block** 10 giây.

   API vẫn tự giới hạn đăng nhập theo IP (`RateLimit:LoginPermitLimit`); luật này chặn sớm hơn, trước khi tới máy chủ (A8).

## Bước 3. Chứng chỉ gốc Cloudflare cho Caddy

Cloudflare giữ chứng chỉ HTTPS công khai. Giữa Cloudflare và Caddy dùng **Origin Certificate** (miễn phí, hạn tới 15 năm, chỉ Cloudflare tin), nên Caddy không cần tự xin chứng chỉ.

1. **SSL/TLS → Origin Server → Create Certificate**, giữ mặc định (RSA, `tên-miền` và `*.tên-miền`, 15 năm).
2. Trên VPS, trong thư mục triển khai (bước 5):

```bash
mkdir -p deploy/certs
nano deploy/certs/origin.pem   # dán "Origin Certificate"
nano deploy/certs/origin.key   # dán "Private Key" (Cloudflare chỉ hiện một lần)
chmod 644 deploy/certs/origin.pem
chmod 600 deploy/certs/origin.key   # Caddy trong container chạy bằng root, chỉ đọc qua volume :ro
chmod 700 deploy/certs
```

## Bước 4. Tạo các khoá bí mật

Mỗi khoá là 32 byte ngẫu nhiên, dạng base64:

```bash
openssl rand -base64 32   # chạy một lần cho mỗi biến: POSTGRES_PASSWORD, JWT_SIGNING_KEY,
                          # PAYMENTS_ENCRYPTION_KEY_K1, PAYMENTS_FINGERPRINT_KEY, SEQ_ADMIN_PASSWORD
```

- `PAYMENTS_ENCRYPTION_KEY_K1` mã hoá thông tin tài khoản SePay của các trung tâm **và số tài khoản phụ huynh nhận hoàn tiền** trong database. Bắt buộc có, kể cả khi chưa trung tâm nào nối SePay. **Mất khoá này là mất dữ liệu đó.** Lưu bản sao ở nơi an toàn ngoài máy chủ (trình quản lý mật khẩu).
- Đổi `JWT_SIGNING_KEY` làm mọi người dùng phải đăng nhập lại; không mất dữ liệu.
- `POSTGRES_PASSWORD` chỉ có tác dụng **lần đầu** tạo database. Đổi sau đó phải đổi cả trong Postgres (`ALTER USER`).

Việc chuyển các khoá sang file Docker secrets và cách đổi khoá thanh toán không mất dữ liệu là A7 (PR 6).

## Bước 5. Đưa file cấu hình lên máy chủ

Máy chủ chỉ cần vài file cấu hình, không cần mã nguồn:

```bash
sudo mkdir -p /opt/tutor && sudo chown "$USER" /opt/tutor && cd /opt/tutor
git clone --depth 1 --filter=blob:none --sparse https://github.com/zeit2808/TutorManagementSystem.git src
cd src && git sparse-checkout set --no-cone /backend/compose.yaml /backend/compose.prod.yaml /backend/deploy /backend/.env.prod.example
cd backend
cp .env.prod.example .env.prod && chmod 600 .env.prod
nano .env.prod   # điền DOMAIN, IMAGE_TAG, WEB_TAG và các khoá ở bước 4
```

Thay đường dẫn repo nếu khác. Không dùng git thì chép 4 thứ trên bằng `scp` cũng được.

`IMAGE_TAG` / `WEB_TAG`: lấy từ trang **Packages** của GitHub, dạng `sha-abc1234` (mỗi lần CI trên `main` thành công) hoặc `v1.2.0` (khi gắn tag phiên bản). Không có tag `latest`: luôn biết chính xác máy chủ đang chạy bản nào, và quay lại bản cũ chỉ là sửa một dòng.

## Bước 6. Cho máy chủ tải image từ GHCR

Image do hai workflow đẩy lên GHCR:

| Workflow | Repo | Image |
|---|---|---|
| `backend-publish` | backend | `ghcr.io/zeit2808/tutor-management-api`, `-worker`, `-migrator` |
| `frontend-publish` | frontend | `ghcr.io/zeit2808/tutor-management-web` |

Package trên GHCR mặc định là **riêng tư**. Tạo một Personal Access Token (classic) chỉ có quyền `read:packages`, rồi trên máy chủ:

```bash
echo '<token>' | docker login ghcr.io -u <tên-tài-khoản-github> --password-stdin
```

Frontend: trước khi build lần đầu, đặt biến repo `NEXT_PUBLIC_GOOGLE_CLIENT_ID` (Settings → Secrets and variables → Actions → **Variables**) bằng đúng giá trị `GOOGLE_CLIENT_ID` trong `.env.prod`. Giá trị này được biên dịch vào image, nên đổi nó phải build lại image web.

Form "xin dùng hệ thống" cho chủ trung tâm cần **Cloudflare Turnstile** (ô chống bot miễn phí). Vào dash.cloudflare.com → Turnstile → Add widget cho tên miền, lấy hai khoá:
- **Secret key** đặt vào `TURNSTILE_SECRET_KEY` trong `.env.prod`. Để trống thì API từ chối mọi đơn.
- **Site key** đặt vào biến repo frontend `NEXT_PUBLIC_TURNSTILE_SITE_KEY` (cùng chỗ với `NEXT_PUBLIC_GOOGLE_CLIENT_ID`), rồi build lại image web.

## Bước 7. Chạy

```bash
cd /opt/tutor/src/backend
alias dc='docker compose -f compose.yaml -f compose.prod.yaml --env-file .env.prod'
dc pull
dc up -d
dc ps
```

Thứ tự khởi động do Compose tự lo: postgres khoẻ → db-migrator chạy xong → api, worker → caddy (đợi api và web khoẻ).

Thiếu biến nào trong `.env.prod` thì lệnh dừng ngay và báo tên biến, ví dụ `required variable JWT_SIGNING_KEY is missing a value`.

## Bước 8. Kiểm tra sau khi chạy

| Kiểm tra | Cách | Kết quả đúng |
|---|---|---|
| Các container | `dc ps` | `api`, `web`, `worker` ở `healthy`; `db-migrator` đã `Exited (0)` |
| Trang web | Mở `https://<DOMAIN>` | Trang đăng nhập, ổ khoá HTTPS hợp lệ |
| API qua Caddy | `curl -s -o /dev/null -w '%{http_code}' -X POST https://<DOMAIN>/api/v1/auth/refresh-token` | `400` hoặc `401` (API trả lời), không phải `502` |
| Swagger bị tắt | `curl -I https://<DOMAIN>/swagger` | Không phải trang Swagger (Production không bật) |
| Health không lộ ra ngoài | `curl -I https://<DOMAIN>/health/ready` | `404` |
| Database đóng | Từ máy khác: `nc -vz <IP-VPS> 5432` | Không kết nối được |
| Email | Tạo tài khoản thử, quên mật khẩu | Email tới hộp thư; nếu không, xem log worker |
| IP thật | Đăng nhập sai vài lần, xem log `api` trong Seq | Địa chỉ IP là IP người dùng, không phải `172.30.0.10` hay IP Cloudflare |

**Webhook SePay:** trong trang cấu hình thanh toán của trung tâm, hệ thống hiện địa chỉ dạng `https://<DOMAIN>/api/v1/payments/webhooks/sepay/<mã>`. Dán vào SePay, dùng nút gửi thử của SePay, rồi xem log `api`.

## Bước 9. Xem log và Seq

```bash
dc logs -f api          # log JSON của API
dc logs --since 1h worker
```

Log của Docker được giới hạn 10 MB × 5 file mỗi container, nên không làm đầy ổ đĩa.

Seq (log, trace, số liệu tập trung) **không** mở ra internet. Xem qua đường hầm SSH từ máy của bạn:

```bash
ssh -L 5380:127.0.0.1:5380 <user>@<IP-VPS>
# rồi mở http://localhost:5380, đăng nhập "admin" với SEQ_ADMIN_PASSWORD
```

Lần đăng nhập đầu tiên Seq bắt đổi mật khẩu; lưu mật khẩu mới vào trình quản lý mật khẩu (`SEQ_ADMIN_PASSWORD` chỉ dùng cho lần khởi động đầu).

## Bước 10. Cập nhật phiên bản và quay lại bản cũ

```bash
cd /opt/tutor/src/backend
nano .env.prod          # đổi IMAGE_TAG (và WEB_TAG nếu frontend đổi)
dc pull
dc up -d                # db-migrator chạy migration mới trước, rồi api/worker được thay
docker image prune -f   # xoá image cũ không dùng
```

**Riêng bản có migration `StudentBalances`:** chạy `dc stop api worker` trước `dc up -d`, và không quay lại bản cũ hơn sau đó. Bản cũ không ghi sổ số dư, nên tiền thu bằng bản cũ sẽ làm số dư lệch (hệ thống sẽ báo Chủ).

Quay lại bản cũ: đặt lại tag cũ và chạy lại 2 lệnh trên. **Chú ý:** migration đã chạy thì không tự quay lại. Bản cũ vẫn chạy được nếu migration mới chỉ *thêm* (bảng, cột cho phép rỗng). Migration xoá hoặc đổi tên cột cần kế hoạch riêng, ghi trong mô tả PR.

Khi `compose.yaml`, `compose.prod.yaml` hoặc `Caddyfile` đổi: `git pull` trong `/opt/tutor/src` trước, rồi `dc up -d` (Caddy tự khởi động lại khi file cấu hình đổi qua `up -d`; nếu không thì `dc restart caddy`).

## Bước 11. Bảo trì định kỳ

- **Dải IP Cloudflare:** `deploy/Caddyfile` liệt kê các dải từ `https://www.cloudflare.com/ips/` (kiểm tra ngày 03/12/2026). Cloudflare hiếm khi đổi; kiểm tra lại vài tháng một lần. Nếu thiếu một dải, người dùng đi qua dải đó sẽ bị tính chung một IP (IP Cloudflare) khi giới hạn đăng nhập.
- **Chứng chỉ gốc** hạn 15 năm, không cần gia hạn thường xuyên.
- **Cập nhật hệ điều hành:** `sudo apt update && sudo apt upgrade`, cân nhắc bật `unattended-upgrades`.
- **Sao lưu database:** chưa có trong PR này. A6 (PR 5) thêm WAL-G lên Backblaze B2 và bài tập khôi phục. **Trước khi có dữ liệu thật**, ít nhất chạy tay:

  ```bash
  dc exec -T postgres pg_dump -U tutor_app -Fc tutor_management > backup-$(date +%F).dump
  ```

  và chép file ra khỏi máy chủ.

## Khi có sự cố

| Triệu chứng | Nguyên nhân thường gặp |
|---|---|
| Cloudflare báo lỗi 526 | Chưa chọn Full (strict) đúng, hoặc `deploy/certs` sai/thiếu file, xem `dc logs caddy` |
| Cloudflare báo lỗi 521/522 | Caddy không chạy, hoặc tường lửa nhà cung cấp VPS chặn 443 |
| Cloudflare báo lỗi 502 | Caddy chạy nhưng `api`/`web` chưa khoẻ: `dc ps`, `dc logs api` |
| `db-migrator` thoát mã khác 0 | Sai mật khẩu database, hoặc migration lỗi: `dc logs db-migrator` |
| `Pool overlaps with other one on this address space` | Dải `172.30.0.0/24` trùng mạng khác. Đặt `DOCKER_SUBNET` và `CADDY_IP` (cùng dải) trong `.env.prod` |
| Mọi người cùng bị chặn đăng nhập | API không thấy IP thật: kiểm tra `CADDY_IP` khớp địa chỉ Caddy (`docker inspect`), và dải IP Cloudflare trong `Caddyfile` |
| `worker` ở `unhealthy` | Một vòng chạy nền đứng quá 60 giây: `dc logs worker`, tìm `tm.worker.loop.failures` trong Seq |
