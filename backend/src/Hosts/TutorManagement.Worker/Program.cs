using TutorManagement.Observability;
using Microsoft.Extensions.DependencyInjection.Extensions;
using TutorManagement.Infrastructure;
using TutorManagement.Infrastructure.Persistence;
using TutorManagement.Infrastructure.Scheduling;
using TutorManagement.Modules.Academics.Infrastructure;
using TutorManagement.Modules.Finance.Infrastructure;
using TutorManagement.Modules.IdentityAccess.Infrastructure;
using TutorManagement.Worker;

var builder = Host.CreateApplicationBuilder(args);
builder.AddTutorObservability("tutor-management-worker", isWebHost: false);

// Same pool settings as the API. The Worker runs a handful of loops, so it keeps fewer connections warm by default.
const int workerDefaultMinPoolSize = 2;
var dbMinPoolSize = builder.Configuration.GetValue("DatabasePool:MinPoolSize", workerDefaultMinPoolSize);
var dbIdleLifetimeSeconds = builder.Configuration.GetValue(
    "DatabasePool:IdleLifetimeSeconds", DatabaseConnectionPool.DefaultIdleLifetimeSeconds);
DatabaseConnectionPool.EnsureValidSettings(dbMinPoolSize, dbIdleLifetimeSeconds);
var connectionString = DatabaseConnectionPool.Tune(
    builder.Configuration.GetConnectionString("MainDatabase")
        ?? throw new InvalidOperationException("Connection string 'MainDatabase' is not configured."),
    dbMinPoolSize,
    dbIdleLifetimeSeconds);
// Nobody waits on a screen here, so the Worker is more patient than the API; it retries what times out.
connectionString = DatabaseConnectionPool.WithTimeouts(connectionString,
    builder.Configuration.GetValue("DatabaseTimeouts:LockSeconds", 25),
    builder.Configuration.GetValue("DatabaseTimeouts:StatementSeconds", 28),
    builder.Configuration.GetValue("DatabaseTimeouts:IdleInTransactionSeconds", 300));

builder.Services.AddSharedInfrastructure();
builder.Services.AddIdentityAccessEmailWorker(connectionString, builder.Configuration);
builder.Services.AddFinanceReminders(connectionString);
builder.Services.AddAcademicsLinkRetention(connectionString, LinkRetention.EnsureValid(
    builder.Configuration.GetValue(LinkRetention.SettingKey, LinkRetention.DefaultDays)));
builder.Services.AddFinancePaymentPulling();
builder.Services.TryAddSingleton(TimeProvider.System);
builder.Services.AddOptions<WorkerHeartbeatOptions>()
    .Bind(builder.Configuration.GetSection(WorkerHeartbeatOptions.SectionName))
    .Validate(options => options.IsValid(), "Worker:Heartbeat settings are outside the supported range.")
    .ValidateOnStart();
builder.Services.AddSingleton<WorkerHeartbeat>();
builder.Services.AddHostedService<WorkerHeartbeatWriter>();
builder.Services.AddHostedService<Worker>();
// Scheduled jobs (ops.scheduled_jobs, A9): the schedule is in the database, so restarts and extra Workers are safe.
builder.Services.AddOpsPersistence(connectionString);
builder.Services.AddScheduledJob<TuitionRemindersJob>(TuitionRemindersJob.Name, TimeSpan.FromHours(1));
builder.Services.AddScheduledJob<BalanceAuditJob>(BalanceAuditJob.Name, TimeSpan.FromHours(1));
builder.Services.AddScheduledJob<UnreadableWebhookRetentionJob>(UnreadableWebhookRetentionJob.Name, TimeSpan.FromDays(1));
builder.Services.AddScheduledJob<SecurityAuditRetentionJob>(SecurityAuditRetentionJob.Name, TimeSpan.FromDays(1));
builder.Services.AddScheduledJob<InvitationRetentionJob>(InvitationRetentionJob.Name, TimeSpan.FromDays(1));
builder.Services.AddScheduledJob<StudentLinkRetentionJob>(StudentLinkRetentionJob.Name, TimeSpan.FromDays(1));
builder.Services.AddHostedService<SchedulerWorker>();
builder.Services.AddHostedService<PaymentWorker>();
builder.Services.AddHostedService<PaymentOpsWorker>();

var host = builder.Build();
await host.RunAsync();
