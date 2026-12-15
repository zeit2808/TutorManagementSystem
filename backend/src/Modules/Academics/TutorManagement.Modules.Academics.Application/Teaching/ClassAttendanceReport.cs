using TutorManagement.Modules.Academics.Domain.Teaching;
using TutorManagement.SharedKernel.Primitives;

namespace TutorManagement.Modules.Academics.Application.Teaching;

/// <summary>One mark of a submitted sheet of the class.</summary>
public sealed record ClassAttendanceMarkRow(Guid SessionId, DateTimeOffset StartUtc, Guid StudentId, AttendanceMark Mark);

/// <summary>One enrollment of the class, active or withdrawn, with its student.</summary>
public sealed record ClassAttendanceEnrollmentRow(Guid StudentId, string FullName, string? ParentPhone,
    DateTimeOffset EnrolledAtUtc, DateTimeOffset? WithdrawnAtUtc);

public sealed class ClassAttendanceStudentDto
{
    public Guid StudentId { get; init; }
    public string FullName { get; init; } = string.Empty;
    public string? ParentPhone { get; init; }
    /// <summary>The student is in the class now (an enrollment is still active).</summary>
    public bool IsEnrolled { get; init; }
    public DateTimeOffset EnrolledAtUtc { get; init; }
    /// <summary>Set only when the student has left the class.</summary>
    public DateTimeOffset? WithdrawnAtUtc { get; init; }
    /// <summary>Submitted sheets that list this student.</summary>
    public int Sessions { get; init; }
    public int Present { get; init; }
    public int Late { get; init; }
    public int ExcusedAbsent { get; init; }
    public int UnexcusedAbsent { get; init; }
    /// <summary>Submitted with "Chưa điểm danh" for this student.</summary>
    public int Unmarked { get; init; }
    public DateTimeOffset? LastAbsentAtUtc { get; init; }
}

public sealed class ClassAttendanceSummaryDto
{
    public Guid ClassId { get; init; }
    public DateTimeOffset? FromUtc { get; init; }
    public DateTimeOffset? ToUtc { get; init; }
    /// <summary>Submitted sheets of the class in the range; drafts are not counted, as for tuition.</summary>
    public int SubmittedSessions { get; init; }
    public IReadOnlyList<ClassAttendanceStudentDto> Students { get; init; } = [];
}

/// <summary>
/// Attendance of every student of one class, counted from submitted sheets only (the same source tuition uses).
/// An approved absence request becomes "Vắng có phép" on the sheet, so it is counted here once the sheet is submitted.
/// </summary>
public sealed class ClassAttendanceReport(ITeachingStore teaching, IAttendanceStore attendance)
{
    public static readonly Error InvalidRange = new("validation_error", "fromUtc must be before toUtc.", "fromUtc");

    public async Task<Result<ClassAttendanceSummaryDto>> GetAsync(Guid centerId, Guid classId,
        DateTimeOffset? fromUtc, DateTimeOffset? toUtc, CancellationToken token)
    {
        if (fromUtc is not null && toUtc is not null && fromUtc >= toUtc)
            return Result<ClassAttendanceSummaryDto>.Failure(InvalidRange);
        if (await teaching.FindClassAsync(centerId, classId, token) is null)
            return Result<ClassAttendanceSummaryDto>.Failure(TeachingErrors.NotFound);

        var marks = await attendance.ListClassMarksAsync(centerId, classId, fromUtc, toUtc, token);
        var enrollments = await attendance.ListClassEnrollmentsAsync(centerId, classId, token);
        var marksByStudent = marks.GroupBy(x => x.StudentId).ToDictionary(x => x.Key, x => x.ToArray());

        var students = enrollments.GroupBy(x => x.StudentId).Select(group =>
        {
            // A student may leave and join again: the first enrollment dates the start, an active one means "in class".
            var first = group.MinBy(x => x.EnrolledAtUtc)!;
            var enrolled = group.Any(x => x.WithdrawnAtUtc is null);
            var own = marksByStudent.GetValueOrDefault(group.Key) ?? [];
            int Count(AttendanceMark mark) => own.Count(x => x.Mark == mark);
            return new ClassAttendanceStudentDto
            {
                StudentId = group.Key,
                FullName = first.FullName,
                ParentPhone = first.ParentPhone,
                IsEnrolled = enrolled,
                EnrolledAtUtc = first.EnrolledAtUtc,
                WithdrawnAtUtc = enrolled ? null : group.Max(x => x.WithdrawnAtUtc),
                Sessions = own.Length,
                Present = Count(AttendanceMark.Present),
                Late = Count(AttendanceMark.Late),
                ExcusedAbsent = Count(AttendanceMark.ExcusedAbsent),
                UnexcusedAbsent = Count(AttendanceMark.UnexcusedAbsent),
                Unmarked = Count(AttendanceMark.Unknown),
                LastAbsentAtUtc = own.Where(x => x.Mark is AttendanceMark.ExcusedAbsent or AttendanceMark.UnexcusedAbsent)
                    .Select(x => (DateTimeOffset?)x.StartUtc).Max(),
            };
        }).OrderBy(x => x.FullName, StringComparer.CurrentCulture).ThenBy(x => x.StudentId).ToArray();

        return Result<ClassAttendanceSummaryDto>.Success(new ClassAttendanceSummaryDto
        {
            ClassId = classId,
            FromUtc = fromUtc,
            ToUtc = toUtc,
            SubmittedSessions = marks.Select(x => x.SessionId).Distinct().Count(),
            Students = students,
        });
    }
}
