# Các chỗ đọc/ghi chéo giữa các khối (module)

Mỗi khối có schema riêng trong Postgres:

| Schema | Khối sở hữu |
|---|---|
| `iam` | IdentityAccess (tài khoản, email gửi đi) |
| `organization` | Organizations (trung tâm, phòng) |
| `academics` | Academics (lớp, buổi học, học sinh, điểm danh) |
| `finance` | Finance (học phí, thanh toán, lương) |
| `ops` | BuildingBlocks (lịch việc của Worker) |

Nguyên tắc: khối này lấy dữ liệu của khối khác qua `Contracts` của khối đó. Một số chỗ vẫn viết SQL tay đọc thẳng bảng của khối khác cho nhanh. **Code vẫn build được sau khi khối kia đổi tên cột**, chỉ lỗi khi chạy thật. Vì vậy mọi chỗ như vậy phải nằm trong danh sách dưới đây và được test canh giữ.

## Danh sách hiện tại

**Khi sửa một bảng trong danh sách** (đổi tên, xoá cột, đổi kiểu), xem lại các file dùng bảng đó.

| File (trong `src/Modules/…/Persistence/Repositories/`) | Bảng của khối khác | Loại | Test kiểm cột |
|---|---|---|---|
| Finance `TuitionAcademicsReader.cs` | `academics.attendance_entries`, `attendance_sheets`, `classes`, `enrollments`, `students`, `teaching_sessions`; `organization.centers` | đọc | Hợp đồng đọc chéo |
| Finance `PayrollAcademicsReader.cs` | `academics.attendance_sheets`, `classes`, `teachers`, `teaching_sessions`; `organization.centers` | đọc | Hợp đồng đọc chéo |
| Finance `TuitionStore.cs` | `iam.users` (đọc email), `iam.email_outbox_messages` (**ghi** email nhắc nợ) | đọc + ghi | `RealPostgresTuitionTests` và các test thanh toán |
| Academics `TeachingNameReader.cs` | `organization.rooms` | đọc | Hợp đồng đọc chéo |
| Academics `ScheduleReadStores.cs` (`StudentTimetableStore`, `PersonalScheduleStore`) | `organization.centers`, `organization.rooms` | đọc | Hợp đồng đọc chéo |
| Academics `TeachingStore.cs` | `organization.rooms` (phòng còn dùng được) | đọc | `RealPostgresTeachingFlowTests` và các test lịch dạy |
| Academics `ClassRegistrationStore.cs` | `organization.centers` (trung tâm đã duyệt, khoá `FOR SHARE`; tên trung tâm cho trang mở bằng link đăng ký) | đọc | `RealPostgresClassRegistrationTests` |
| Academics `CourseDirectoryStore.cs` | `organization.centers` | đọc | `RealPostgresStudentAccessTests`, `RealPostgresSessionLifecycleTests` |
| Academics `StudentLinkStore.cs` | `organization.centers` | đọc | `RealPostgresStudentAccessTests` |
| Academics `ScheduleChangeStores.cs` | `iam.users` (đọc email), `iam.email_outbox_messages` (**ghi** email báo đổi lịch) | đọc + ghi | `RealPostgresClassRegistrationTests`, `RealPostgresPersonalScheduleTests` |
| Organizations `CenterApplicationStore.cs` | `iam.email_outbox_messages` (**ghi** email của đơn xin dùng) | ghi | `RealPostgresCenterApplicationTests` |
| Organizations `RoomArchiveGuard.cs` | `academics.teaching_sessions` (phòng còn buổi học sắp tới) | đọc | Hợp đồng đọc chéo |

Ghi chú:
- **Ba chỗ ghi thẳng vào hàng đợi email của IdentityAccess** (`iam.email_outbox_messages`) là ràng buộc chặt nhất. Đổi cấu trúc bảng này thì phải sửa cả Finance, Academics và Organizations. Hướng tốt hơn về sau: IdentityAccess đưa ra một hàm "xếp email vào hàng đợi" trong `Contracts`, và các khối kia gọi hàm đó.
- Các file `*Store` vừa đọc vừa ghi, nên không gọi thử tự động được. Cột của chúng được kiểm qua các test luồng chạy trên Postgres thật ghi ở cột cuối.

## Test canh giữ

1. **Quy tắc kiến trúc** `tests/ArchitectureTests/CrossModuleSqlTests.cs` (không cần database):
   - Quét mã nguồn các khối (bỏ qua thư mục `Migrations`) tìm mọi `schema.bảng` thuộc khối khác, rồi so với danh sách đăng ký trong test.
   - Có chỗ mới chưa đăng ký thì test đỏ. Chỗ đã đăng ký mà code không còn dùng nữa cũng đỏ, để danh sách luôn đúng.
2. **Hợp đồng đọc chéo** `tests/IntegrationTests/RealPostgresCrossModuleReaderTests.cs` (Postgres thật, chạy trong CI):
   - Gọi **mọi** hàm trả về `Task` của 6 lớp chỉ-đọc trên database đã chạy đủ migration. Hàm thêm sau cũng tự được gọi.
   - Postgres kiểm tra tên bảng, tên cột ngay khi lập kế hoạch truy vấn, kể cả khi không có dòng nào khớp. Vì vậy đổi tên một cột thì đúng những hàm dùng cột đó đỏ, kèm lỗi `42703: column … does not exist`.
   - Đã thử: đổi tên `academics.teaching_sessions.end_utc` thì đúng 6 hàm dùng cột đó đỏ, 23 hàm còn lại vẫn xanh.

## Thêm một chỗ đọc chéo mới

1. Ưu tiên đi qua `Contracts` của khối kia.
2. Nếu thật sự cần SQL đọc thẳng:
   - đặt nó trong một lớp chỉ-đọc tên `*Reader`;
   - thêm lớp đó vào `Readers` trong `RealPostgresCrossModuleReaderTests`;
   - đăng ký file và bảng trong `CrossModuleSqlTests`;
   - cập nhật bảng ở trên.
