using TutorManagement.Observability;
using Microsoft.Extensions.DependencyInjection.Extensions;
using TutorManagement.Infrastructure;
using TutorManagement.Infrastructure.Persistence;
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

builder.Services.AddSharedInfrastructure();
builder.Services.AddIdentityAccessEmailWorker(connectionString, builder.Configuration);
builder.Services.AddFinanceReminders(connectionString);
builder.Services.AddFinancePaymentPulling();
builder.Services.TryAddSingleton(TimeProvider.System);
builder.Services.AddOptions<WorkerHeartbeatOptions>()
    .Bind(builder.Configuration.GetSection(WorkerHeartbeatOptions.SectionName))
    .Validate(options => options.IsValid(), "Worker:Heartbeat settings are outside the supported range.")
    .ValidateOnStart();
builder.Services.AddSingleton<WorkerHeartbeat>();
builder.Services.AddHostedService<WorkerHeartbeatWriter>();
builder.Services.AddHostedService<Worker>();
builder.Services.AddHostedService<PaymentWorker>();
builder.Services.AddHostedService<PaymentOpsWorker>();

var host = builder.Build();
await host.RunAsync();
