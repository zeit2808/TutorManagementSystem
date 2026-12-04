# Ghi chú cho Claude

## Việc còn treo trước khi chạy thật

Hai việc của phần 2 trong `backend/docs/KE-HOACH-KIEN-TRUC-VA-VAN-HANH.md` được **hoãn có chủ ý**: dự án chưa có dữ liệu thật và chưa có máy chủ thật, nên làm lúc này chưa có ích.

**Nhắc người dùng làm A6 và A7 khi:**
- người dùng nói đã làm xong các chức năng của hệ thống, hoặc
- người dùng chuẩn bị đưa trung tâm thật đầu tiên lên máy chủ, hoặc
- người dùng hỏi việc nào còn lại trước khi chạy thật.

Phải làm xong cả hai việc **trước** khi có dữ liệu thật trên máy chủ.

### A6: Sao lưu database (Gấp)

- **Vấn đề:** chưa có sao lưu database, mà theo thiết kế dữ liệu tiền phải giữ mãi.
- **Đã chốt (C7, C8):** dùng **WAL-G** sao lưu Postgres liên tục lên **Backblaze B2**.
- **Cần làm:**
  - Khôi phục được về đúng một thời điểm bất kỳ (ví dụ "lúc 9:15 sáng qua").
  - Định kỳ **thử khôi phục thật** để chắc bản sao lưu dùng được.
  - Thêm vào `backend/compose.prod.yaml` và `backend/docs/TRIEN-KHAI-MAY-CHU.md`.

### A7: Cất khoá bí mật an toàn (Nên làm)

- **Vấn đề:** khoá ký phiên đăng nhập, khoá mã hoá thông tin SePay và mật khẩu email đang nằm trong cấu hình hoặc biến môi trường. Chưa có quy trình thay khoá mã hoá.
- **Đã chốt (C9):** dùng **file + Docker secrets** trên máy chủ.
- **Cần làm:**
  - Viết hướng dẫn thay khoá theo đúng thứ tự:
    1. Thêm khoá mới.
    2. Chuyển sang dùng khoá mới.
    3. Mã hoá lại dữ liệu cũ.
    4. Rồi mới bỏ khoá cũ.
  - Cập nhật `backend/compose.prod.yaml`, `backend/.env.prod.example` và tài liệu triển khai.

## Cách làm việc với người dùng

- Trả lời và đặt câu hỏi bằng **tiếng Việt**.
- Người dùng tự mở và merge PR. Sau khi push, viết sẵn mô tả PR và đưa link tạo PR.
