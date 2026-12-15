using Microsoft.EntityFrameworkCore;
using TutorManagement.Modules.Academics.Application.Teaching;
using TutorManagement.Modules.Academics.Domain.Teaching;

namespace TutorManagement.Modules.Academics.Infrastructure.Persistence.Repositories;

public sealed class AttendanceStore(AcademicsDbContext db) : IAttendanceStore
{
    public Task<SessionAttendance?> FindSheetAsync(Guid centerId, Guid sessionId, CancellationToken token) =>
        db.AttendanceSheets.SingleOrDefaultAsync(x => x.CenterId == centerId && x.Id == sessionId, token);

    public async Task<IReadOnlyList<AttendanceEntry>> ListEntriesAsync(Guid centerId, Guid sessionId,
        CancellationToken token) => await db.AttendanceEntries.Where(x => x.CenterId == centerId &&
            x.SessionId == sessionId).OrderBy(x => x.StudentId).ToArrayAsync(token);

    public async Task<IReadOnlyList<AttendanceRosterRow>> ListRosterAsync(Guid centerId, Guid classId,
        DateTimeOffset sessionStartUtc, CancellationToken token) =>
        await (from enrollment in db.Enrollments.AsNoTracking()
               join student in db.Students.AsNoTracking()
                   on new { enrollment.CenterId, Id = enrollment.StudentId }
                   equals new { student.CenterId, student.Id }
               where enrollment.CenterId == centerId && enrollment.ClassId == classId &&
                   enrollment.EnrolledAtUtc <= sessionStartUtc &&
                   (enrollment.WithdrawnAtUtc == null || enrollment.WithdrawnAtUtc > sessionStartUtc)
               orderby student.FullName, student.Id
               select new AttendanceRosterRow(enrollment.Id, student.Id, student.Code,
                   student.FullName)).ToArrayAsync(token);

    public async Task<IReadOnlyList<AttendanceRevision>> ListRevisionsAsync(Guid centerId, Guid sessionId,
        CancellationToken token) => await db.AttendanceRevisions.AsNoTracking()
            .Where(x => x.CenterId == centerId && x.SessionId == sessionId)
            .OrderBy(x => x.Version).ToArrayAsync(token);

    public async Task<IReadOnlyDictionary<Guid, string>> ListApprovedAbsencesAsync(Guid centerId, Guid sessionId,
        CancellationToken token) =>
        (await db.StudentRequests.AsNoTracking()
            .Where(x => x.CenterId == centerId && x.SessionId == sessionId &&
                x.Kind == StudentRequestKind.ExcusedAbsence && x.Status == StudentRequestStatus.Approved)
            .Select(x => new { x.StudentId, x.Reason }).ToListAsync(token))
            .GroupBy(x => x.StudentId).ToDictionary(x => x.Key, x => x.First().Reason);

    public async Task<IReadOnlyList<ClassAttendanceMarkRow>> ListClassMarksAsync(Guid centerId, Guid classId,
        DateTimeOffset? fromUtc, DateTimeOffset? toUtc, CancellationToken token) =>
        await (from sheet in db.AttendanceSheets.AsNoTracking()
               join session in db.Sessions.AsNoTracking()
                   on new { sheet.CenterId, sheet.Id } equals new { session.CenterId, session.Id }
               join entry in db.AttendanceEntries.AsNoTracking()
                   on new { sheet.CenterId, SessionId = sheet.Id } equals new { entry.CenterId, entry.SessionId }
               where sheet.CenterId == centerId && sheet.ClassId == classId &&
                   sheet.Status == AttendanceSheetStatus.Submitted &&
                   (fromUtc == null || session.StartUtc >= fromUtc) && (toUtc == null || session.StartUtc < toUtc)
               select new ClassAttendanceMarkRow(sheet.Id, session.StartUtc, entry.StudentId, entry.Mark))
            .ToArrayAsync(token);

    public async Task<IReadOnlyList<ClassAttendanceEnrollmentRow>> ListClassEnrollmentsAsync(Guid centerId,
        Guid classId, CancellationToken token) =>
        await (from enrollment in db.Enrollments.AsNoTracking()
               join student in db.Students.AsNoTracking()
                   on new { enrollment.CenterId, Id = enrollment.StudentId }
                   equals new { student.CenterId, student.Id }
               where enrollment.CenterId == centerId && enrollment.ClassId == classId
               select new ClassAttendanceEnrollmentRow(student.Id, student.FullName, student.ParentPhone,
                   enrollment.EnrolledAtUtc, enrollment.WithdrawnAtUtc)).ToArrayAsync(token);

    public Task AddSheetAsync(SessionAttendance sheet, CancellationToken token) =>
        db.AttendanceSheets.AddAsync(sheet, token).AsTask();
    public Task AddEntriesAsync(IEnumerable<AttendanceEntry> entries, CancellationToken token) =>
        db.AttendanceEntries.AddRangeAsync(entries, token);
    public Task AddRevisionAsync(AttendanceRevision revision, CancellationToken token) =>
        db.AttendanceRevisions.AddAsync(revision, token).AsTask();
}
