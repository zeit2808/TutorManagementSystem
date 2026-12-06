using System.Globalization;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using TutorManagement.Application.Abstractions.Clock;
using TutorManagement.Modules.Academics.Application.Teaching;
using TutorManagement.Modules.Academics.Domain.Subjects;
using TutorManagement.Modules.Academics.Domain.Teaching;
using TutorManagement.Modules.Academics.Infrastructure.Persistence;
using TutorManagement.Modules.Academics.Infrastructure.Persistence.Repositories;
using TutorManagement.Modules.IdentityAccess.Domain.Authentication;
using TutorManagement.Modules.IdentityAccess.Infrastructure.Persistence;
using TutorManagement.Modules.Organizations.Domain.Centers;
using TutorManagement.Modules.Organizations.Domain.Rooms;
using TutorManagement.Modules.Organizations.Infrastructure.Persistence;

namespace TutorManagement.IntegrationTests;

/// <summary>
/// Same time, another room or teacher: allowed while the session runs, refused once it ended, checked for clashes,
/// and logged as its own kind of change (not as a move).
/// </summary>
public sealed class RealPostgresSessionReassignTests
{
    [LocalPostgresFact]
    public async Task A_running_session_changes_room_or_teacher_without_moving()
    {
        var connectionString = Environment.GetEnvironmentVariable("TM_E2E_CONNECTION_STRING") ??
            new ConfigurationBuilder().AddUserSecrets("TutorManagement.Api-LocalDevelopment").Build()
                .GetConnectionString("MainDatabase") ??
            throw new InvalidOperationException("Configure a local test database.");
        var now = DateTimeOffset.UtcNow;
        var t0 = new DateTimeOffset(now.Year, now.Month, now.Day, now.Hour, 0, 0, TimeSpan.Zero);
        var past = t0.AddDays(-30);
        var clock = new FixedClock(t0);
        var actor = User.CreateExternal($"owner-{Guid.NewGuid():N}@example.invalid", past);
        var center = Center.Create("Reassign LLC", "Trung tâm đổi phòng",
            RandomNumberGenerator.GetInt32(1_000_000_000, int.MaxValue).ToString(CultureInfo.InvariantCulture),
            null, "Test only", $"reassign-{Guid.NewGuid():N}@example.invalid", "0900000000", past);
        center.Approve(actor.Id, past);
        var room1 = Room.Create(center.Id, "R1", "Phòng 101", null, actor.Id, past);
        var room2 = Room.Create(center.Id, "R2", "Phòng 202", null, actor.Id, past);
        var identityOptions = new DbContextOptionsBuilder<IdentityDbContext>().UseNpgsql(connectionString).Options;
        var orgOptions = new DbContextOptionsBuilder<OrganizationDbContext>().UseNpgsql(connectionString).Options;
        var academicOptions = new DbContextOptionsBuilder<AcademicsDbContext>().UseNpgsql(connectionString).Options;

        try
        {
            await using (var identity = new IdentityDbContext(identityOptions))
            {
                identity.Users.Add(actor);
                await identity.SaveChangesAsync();
            }
            await using (var organization = new OrganizationDbContext(orgOptions))
            {
                organization.Centers.Add(center);
                organization.Rooms.AddRange(room1, room2);
                await organization.SaveChangesAsync();
            }

            var subject = Subject.Create(center.Id, "PHY", "Vật lý", null, actor.Id, past);
            var group = TeachingClass.Create(center.Id, subject.Id, "L10", "Lý 10", 12, actor.Id, past);
            var other = TeachingClass.Create(center.Id, subject.Id, "L11", "Lý 11", 12, actor.Id, past);
            var teacherA = Teacher.Create(center.Id, "GVA", "Nguyễn Văn A", past);
            var teacherB = Teacher.Create(center.Id, "GVB", "Trần Thị B", past);
            var teacherC = Teacher.Create(center.Id, "GVC", "Lê Văn C", past);
            // Started half an hour ago, ends in an hour.
            var running = TeachingSession.Create(center.Id, group.Id, teacherA.Id, room1.Id,
                t0.AddMinutes(-30), t0.AddMinutes(60), past);
            // Teacher B teaches another class at the same time.
            var busy = TeachingSession.Create(center.Id, other.Id, teacherB.Id, room2.Id,
                t0.AddMinutes(-30), t0.AddMinutes(60), past);
            var ended = TeachingSession.Create(center.Id, group.Id, teacherA.Id, room1.Id,
                t0.AddHours(-5), t0.AddHours(-4), past);
            await using (var academic = new AcademicsDbContext(academicOptions))
            {
                academic.Subjects.Add(subject);
                academic.Classes.AddRange(group, other);
                academic.Teachers.AddRange(teacherA, teacherB, teacherC);
                academic.Sessions.AddRange(running, busy, ended);
                await academic.SaveChangesAsync();
            }

            ScheduleConflictChecker Checker(AcademicsDbContext db) => new(new StudentTimetableStore(db), clock);
            SessionScheduler Scheduler(AcademicsDbContext db) => new(new TeachingStore(db), clock, new TeachingNameReader(db),
                new ScheduleChangeRecorder(new ScheduleChangeStore(db, clock, new ServiceCollection().BuildServiceProvider()),
                    new StudentTimetableStore(db), Checker(db)));

            await using (var db = new AcademicsDbContext(academicOptions))
            {
                var scheduler = Scheduler(db);
                Assert.Equal(TeachingErrors.InvalidSessionReason,
                    (await scheduler.ReassignAsync(center.Id, running.Id, teacherC.Id, room1.Id, 0, " ", actor.Id, default)).Error);
                Assert.Equal(TeachingErrors.SessionEnded,
                    (await scheduler.ReassignAsync(center.Id, ended.Id, teacherC.Id, room1.Id, 0, "GV ốm", actor.Id, default)).Error);
                Assert.Equal(TeachingErrors.Invalid,
                    (await scheduler.ReassignAsync(center.Id, running.Id, teacherA.Id, room1.Id, 0, "Không đổi gì", actor.Id, default)).Error);
                // Teacher B and room 202 are taken by the other class at this hour.
                Assert.Equal(TeachingErrors.ScheduleConflict,
                    (await scheduler.ReassignAsync(center.Id, running.Id, teacherB.Id, room1.Id, 0, "GV ốm", actor.Id, default)).Error);
                Assert.Equal(TeachingErrors.ScheduleConflict,
                    (await scheduler.ReassignAsync(center.Id, running.Id, teacherA.Id, room2.Id, 0, "Phòng hỏng điều hoà", actor.Id, default)).Error);
            }

            await using (var db = new AcademicsDbContext(academicOptions))
            {
                var changed = await Scheduler(db).ReassignAsync(center.Id, running.Id, teacherC.Id, room1.Id, 0,
                    "Thầy A ốm, thầy C dạy thay", actor.Id, default);
                Assert.True(changed.IsSuccess);
                Assert.Equal(teacherC.Id, changed.Value.TeacherId);
                Assert.Equal(running.StartUtc, changed.Value.StartUtc);
                Assert.Equal(running.EndUtc, changed.Value.EndUtc);
                Assert.False(changed.Value.IsRescheduled);
                Assert.Equal(1, changed.Value.Version);
            }

            await using (var db = new AcademicsDbContext(academicOptions))
            {
                var log = await db.ScheduleChanges.AsNoTracking().SingleAsync(x => x.SessionId == running.Id);
                Assert.Equal(ScheduleChangeKind.SessionReassigned, log.Kind);
                Assert.Equal(teacherA.Id, log.OldTeacherId);
                Assert.Equal(teacherC.Id, log.NewTeacherId);
                Assert.Equal(room1.Id, log.NewRoomId);
                Assert.Null(log.OldStartUtc);
                Assert.Equal("Thầy A ốm, thầy C dạy thay", log.Reason);
                // A stale version is refused.
                Assert.Equal(TeachingErrors.ConcurrentChange,
                    (await Scheduler(db).ReassignAsync(center.Id, running.Id, teacherA.Id, room1.Id, 0, "Đổi lại", actor.Id, default)).Error);
            }
        }
        finally
        {
            await using var connection = new NpgsqlConnection(connectionString);
            await connection.OpenAsync();
            await using var cleanup = new NpgsqlCommand("""
                DELETE FROM academics.schedule_notices WHERE center_id = @center;
                DELETE FROM academics.schedule_changes WHERE center_id = @center;
                DELETE FROM academics.teaching_sessions WHERE center_id = @center;
                DELETE FROM academics.classes WHERE center_id = @center;
                DELETE FROM academics.teachers WHERE center_id = @center;
                DELETE FROM academics.subjects WHERE center_id = @center;
                DELETE FROM organization.rooms WHERE center_id = @center;
                DELETE FROM organization.centers WHERE id = @center;
                DELETE FROM iam.users WHERE id = @actor;
                """, connection);
            cleanup.Parameters.AddWithValue("center", center.Id);
            cleanup.Parameters.AddWithValue("actor", actor.Id);
            await cleanup.ExecuteNonQueryAsync();
        }
    }

    private sealed class FixedClock(DateTimeOffset now) : IClock
    {
        public DateTimeOffset UtcNow => now;
    }
}
