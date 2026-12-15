using System.Globalization;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Npgsql;
using TutorManagement.Application.Abstractions.Clock;
using TutorManagement.Modules.Academics.Application.Teaching;
using TutorManagement.Modules.Academics.Contracts.Teaching;
using TutorManagement.Modules.Academics.Domain.Subjects;
using TutorManagement.Modules.Academics.Domain.Teaching;
using TutorManagement.Modules.Academics.Infrastructure.Persistence;
using TutorManagement.Modules.Academics.Infrastructure.Persistence.Repositories;
using TutorManagement.Modules.Organizations.Domain.Centers;
using TutorManagement.Modules.Organizations.Domain.Rooms;
using TutorManagement.Modules.Organizations.Infrastructure.Persistence;

namespace TutorManagement.IntegrationTests;

public sealed class RealPostgresClassAttendanceSummaryTests
{
    [LocalPostgresFact]
    public async Task Summary_counts_submitted_sheets_per_student_including_withdrawn_ones()
    {
        var connectionString = Environment.GetEnvironmentVariable("TM_E2E_CONNECTION_STRING") ??
            new ConfigurationBuilder().AddUserSecrets("TutorManagement.Api-LocalDevelopment").Build()
                .GetConnectionString("MainDatabase") ??
            throw new InvalidOperationException("Configure the local E2E connection string.");
        // Whole seconds: Postgres keeps microseconds, so session times read back equal to the ones sent.
        var clock = new MutableClock { UtcNow = DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.ToUnixTimeSeconds()) };
        var actorId = Guid.NewGuid();
        var center = Center.Create("E2E Attendance Summary", "E2E Attendance Summary",
            RandomNumberGenerator.GetInt32(1_000_000_000, int.MaxValue).ToString(CultureInfo.InvariantCulture),
            null, "Test only", "e2e_attendance_summary@example.invalid", "0900000000", clock.UtcNow);
        center.Approve(actorId, clock.UtcNow);
        var orgOptions = new DbContextOptionsBuilder<OrganizationDbContext>().UseNpgsql(connectionString).Options;
        var academicOptions = new DbContextOptionsBuilder<AcademicsDbContext>().UseNpgsql(connectionString).Options;
        try
        {
            Guid roomId;
            await using (var org = new OrganizationDbContext(orgOptions))
            {
                var room = Room.Create(center.Id, "SR1", "Summary room", null, actorId, clock.UtcNow);
                roomId = room.Id;
                org.Centers.Add(center);
                org.Rooms.Add(room);
                await org.SaveChangesAsync();
            }

            await using var db = new AcademicsDbContext(academicOptions);
            var subject = Subject.Create(center.Id, "SS1", "Summary subject", null, actorId, clock.UtcNow);
            var teachingClass = TeachingClass.Create(center.Id, subject.Id, "SC1", "Summary class", 5, actorId, clock.UtcNow);
            var teacher = Teacher.Create(center.Id, "ST1", "Summary teacher", clock.UtcNow);
            var leaver = Student.Create(center.Id, "SST1", "An leaves", clock.UtcNow);
            var regular = Student.Create(center.Id, "SST2", "Binh stays", clock.UtcNow);
            var newcomer = Student.Create(center.Id, "SST3", "Chau joins", clock.UtcNow);
            db.Subjects.Add(subject);
            db.Classes.Add(teachingClass);
            db.Teachers.Add(teacher);
            db.Students.AddRange(leaver, regular, newcomer);
            await db.SaveChangesAsync();

            var store = new TeachingStore(db);
            var enrollment = new EnrollmentWorkflow(store, clock);
            var scheduler = new SessionScheduler(store, clock);
            var attendance = new AttendanceWorkflow(store, new AttendanceStore(db), clock);
            var report = new ClassAttendanceReport(store, new AttendanceStore(db));
            Assert.True((await enrollment.EnrollAsync(center.Id, teachingClass.Id, leaver.Id, default)).IsSuccess);
            Assert.True((await enrollment.EnrollAsync(center.Id, teachingClass.Id, regular.Id, default)).IsSuccess);

            var start = clock.UtcNow.AddHours(1);
            var sessions = new List<Guid>();
            foreach (var day in new[] { 0, 1, 2 })
            {
                var scheduled = await scheduler.ScheduleAsync(center.Id, teachingClass.Id, teacher.Id, roomId,
                    start.AddDays(day), start.AddDays(day).AddHours(2), default);
                Assert.True(scheduled.IsSuccess);
                sessions.Add(scheduled.Value.Id);
            }

            async Task Mark(Guid sessionId, DateTimeOffset at, bool submit, params AttendanceOverrideRequest[] overrides)
            {
                clock.UtcNow = at.AddMinutes(5);
                var draft = await attendance.SaveDraftAsync(center.Id, sessionId,
                    new SaveAttendanceDraftRequest(0, teacher.Id, null, "Present", overrides), actorId, default);
                Assert.True(draft.IsSuccess);
                if (submit)
                    Assert.True((await attendance.SubmitAsync(center.Id, sessionId, draft.Value.Version, actorId, default)).IsSuccess);
            }

            // Session 1: An present, Binh excused. Then An leaves and Chau joins before session 2.
            await Mark(sessions[0], start, true, new AttendanceOverrideRequest(regular.Id, "ExcusedAbsent", "Sick"));
            clock.UtcNow = start.AddHours(3);
            Assert.True((await enrollment.WithdrawAsync(center.Id, teachingClass.Id, leaver.Id, "Moved away", actorId, default)).IsSuccess);
            Assert.True((await enrollment.EnrollAsync(center.Id, teachingClass.Id, newcomer.Id, default)).IsSuccess);
            // Session 2: Binh absent without leave, Chau late. Session 3 stays a draft and is not counted.
            await Mark(sessions[1], start.AddDays(1), true,
                new(regular.Id, "UnexcusedAbsent", null), new(newcomer.Id, "Late", null));
            await Mark(sessions[2], start.AddDays(2), false, new AttendanceOverrideRequest(regular.Id, "UnexcusedAbsent", null));

            var all = await report.GetAsync(center.Id, teachingClass.Id, null, null, default);
            Assert.True(all.IsSuccess);
            Assert.Equal(2, all.Value.SubmittedSessions);
            Assert.Equal(["An leaves", "Binh stays", "Chau joins"], all.Value.Students.Select(x => x.FullName).ToArray());
            var an = all.Value.Students[0];
            Assert.False(an.IsEnrolled);
            Assert.NotNull(an.WithdrawnAtUtc);
            Assert.Equal((1, 1, 0), (an.Sessions, an.Present, an.ExcusedAbsent));
            var binh = all.Value.Students[1];
            Assert.True(binh.IsEnrolled);
            Assert.Equal((2, 0, 1, 1), (binh.Sessions, binh.Present, binh.ExcusedAbsent, binh.UnexcusedAbsent));
            Assert.Equal(start.AddDays(1), binh.LastAbsentAtUtc);
            var chau = all.Value.Students[2];
            Assert.Equal((1, 1, 0), (chau.Sessions, chau.Late, chau.Present));

            var fromSecond = await report.GetAsync(center.Id, teachingClass.Id, start.AddDays(1), null, default);
            Assert.True(fromSecond.IsSuccess);
            Assert.Equal(1, fromSecond.Value.SubmittedSessions);
            Assert.Equal(0, fromSecond.Value.Students[0].Sessions);
            Assert.Equal((1, 0, 1), (fromSecond.Value.Students[1].Sessions, fromSecond.Value.Students[1].ExcusedAbsent,
                fromSecond.Value.Students[1].UnexcusedAbsent));

            Assert.Equal(ClassAttendanceReport.InvalidRange,
                (await report.GetAsync(center.Id, teachingClass.Id, start, start, default)).Error);
            Assert.Equal(TeachingErrors.NotFound,
                (await report.GetAsync(center.Id, Guid.NewGuid(), null, null, default)).Error);
        }
        finally
        {
            await using var connection = new NpgsqlConnection(connectionString);
            await connection.OpenAsync();
            await using var command = new NpgsqlCommand("""
                DELETE FROM academics.attendance_revisions WHERE center_id = @center;
                DELETE FROM academics.attendance_entries WHERE center_id = @center;
                DELETE FROM academics.attendance_sheets WHERE center_id = @center;
                DELETE FROM academics.teaching_sessions WHERE center_id = @center;
                DELETE FROM academics.enrollments WHERE center_id = @center;
                DELETE FROM academics.classes WHERE center_id = @center;
                DELETE FROM academics.students WHERE center_id = @center;
                DELETE FROM academics.teachers WHERE center_id = @center;
                DELETE FROM academics.subjects WHERE center_id = @center;
                DELETE FROM organization.rooms WHERE center_id = @center;
                DELETE FROM organization.centers WHERE id = @center AND contact_email = 'e2e_attendance_summary@example.invalid';
                """, connection);
            command.Parameters.AddWithValue("center", center.Id);
            await command.ExecuteNonQueryAsync();
        }
    }

    private sealed class MutableClock : IClock
    {
        public DateTimeOffset UtcNow { get; set; } = DateTimeOffset.UtcNow;
    }
}
