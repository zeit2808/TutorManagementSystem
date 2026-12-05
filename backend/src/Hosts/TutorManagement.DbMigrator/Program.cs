using TutorManagement.Observability;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;
using TutorManagement.Infrastructure;
using TutorManagement.Infrastructure.Scheduling;
using TutorManagement.Modules.Academics.Infrastructure;
using TutorManagement.Modules.Academics.Infrastructure.Persistence;
using TutorManagement.Modules.Finance.Infrastructure;
using TutorManagement.Modules.Finance.Infrastructure.Persistence;
using TutorManagement.Modules.IdentityAccess.Infrastructure;
using TutorManagement.Modules.IdentityAccess.Infrastructure.Persistence;
using TutorManagement.Modules.IdentityAccess.Infrastructure.Seeding;
using TutorManagement.Modules.Organizations.Infrastructure;
using TutorManagement.Modules.Organizations.Infrastructure.Persistence;

var builder = Host.CreateApplicationBuilder(args);
builder.AddTutorObservability("tutor-management-migrator", isWebHost: false);

var connectionString = builder.Configuration.GetConnectionString("MainDatabase")
    ?? throw new InvalidOperationException("Connection string 'MainDatabase' is not configured.");

builder.Services.AddSharedInfrastructure();
builder.Services.AddIdentityAccessInfrastructure(connectionString);
builder.Services.AddOrganizationsInfrastructure(connectionString);
builder.Services.AddAcademicsInfrastructure(connectionString);
builder.Services.AddFinanceReminders(connectionString);
builder.Services.AddOpsPersistence(connectionString);

using var host = builder.Build();
await using var scope = host.Services.CreateAsyncScope();
var logger = scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger("DbMigrator");

await using (var connection = new NpgsqlConnection(connectionString))
{
    await connection.OpenAsync();
    await using var command = new NpgsqlCommand(
        "CREATE SCHEMA IF NOT EXISTS iam; " +
        "CREATE SCHEMA IF NOT EXISTS organization; " +
        "CREATE SCHEMA IF NOT EXISTS academics; " +
        "CREATE SCHEMA IF NOT EXISTS finance; " +
        "CREATE SCHEMA IF NOT EXISTS ops;",
        connection);
    await command.ExecuteNonQueryAsync();
}

var contexts = new DbContext[]
{
    scope.ServiceProvider.GetRequiredService<OrganizationDbContext>(),
    scope.ServiceProvider.GetRequiredService<IdentityDbContext>(),
    scope.ServiceProvider.GetRequiredService<AcademicsDbContext>(),
    scope.ServiceProvider.GetRequiredService<FinanceDbContext>(),
    scope.ServiceProvider.GetRequiredService<OpsDbContext>()
};

foreach (var context in contexts)
{
    MigrationLog.Applying(logger, context.GetType().Name);
    await context.Database.MigrateAsync();
}

// H2: query statistics. Only where the server preloads the library (compose.yaml does); the extension itself needs a
// role allowed to create it. Either missing only costs the statistics, never the migration. Reading the setting itself
// needs superuser or pg_read_all_settings, which a plain application role on a local server does not have.
await using (var connection = new NpgsqlConnection(connectionString))
{
    await connection.OpenAsync();
    bool? isPreloaded;
    try
    {
        await using var preloaded = new NpgsqlCommand(
            "SELECT current_setting('shared_preload_libraries') LIKE '%pg_stat_statements%'", connection);
        isPreloaded = await preloaded.ExecuteScalarAsync() is true;
    }
    catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.InsufficientPrivilege)
    {
        isPreloaded = null;
        MigrationLog.QueryStatisticsUnknown(logger);
    }

    if (isPreloaded is true)
    {
        try
        {
            await using var create = new NpgsqlCommand("CREATE EXTENSION IF NOT EXISTS pg_stat_statements", connection);
            await create.ExecuteNonQueryAsync();
            MigrationLog.QueryStatisticsOn(logger);
        }
        catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.InsufficientPrivilege)
        {
            MigrationLog.QueryStatisticsNotAllowed(logger);
        }
    }
    else if (isPreloaded is false)
    {
        MigrationLog.QueryStatisticsOff(logger);
    }
}

if (builder.Environment.IsDevelopment())
{
    var seedPassword = builder.Configuration["Seed:OwnerPassword"];
    if (!string.IsNullOrWhiteSpace(seedPassword))
    {
        var seedUsername = builder.Configuration["Seed:OwnerUsername"] ?? "admin";
        var seeder = scope.ServiceProvider.GetRequiredService<IdentitySeeder>();
        await seeder.SeedOwnerAsync(seedUsername, seedPassword, CancellationToken.None);
        MigrationLog.OwnerSeeded(logger, seedUsername);
    }
}

MigrationLog.Completed(logger);

internal static partial class MigrationLog
{
    [LoggerMessage(EventId = 2000, Level = LogLevel.Information, Message = "Applying migrations for {DbContext}.")]
    internal static partial void Applying(ILogger logger, string dbContext);

    [LoggerMessage(EventId = 2001, Level = LogLevel.Information, Message = "All database migrations were applied successfully.")]
    internal static partial void Completed(ILogger logger);

    [LoggerMessage(EventId = 2002, Level = LogLevel.Information, Message = "Development owner account '{Username}' is available.")]
    internal static partial void OwnerSeeded(ILogger logger, string username);

    [LoggerMessage(EventId = 2003, Level = LogLevel.Information, Message = "Query statistics (pg_stat_statements) are on.")]
    internal static partial void QueryStatisticsOn(ILogger logger);

    [LoggerMessage(EventId = 2004, Level = LogLevel.Information,
        Message = "Query statistics are off: the server does not preload pg_stat_statements (docs/DO-TOC-DO-HOC-PHI.md).")]
    internal static partial void QueryStatisticsOff(ILogger logger);

    [LoggerMessage(EventId = 2005, Level = LogLevel.Warning,
        Message = "pg_stat_statements is preloaded but this role may not create the extension; ask a superuser to run CREATE EXTENSION pg_stat_statements.")]
    internal static partial void QueryStatisticsNotAllowed(ILogger logger);

    [LoggerMessage(EventId = 2006, Level = LogLevel.Information,
        Message = "Query statistics skipped: this role may not read shared_preload_libraries (needs pg_read_all_settings).")]
    internal static partial void QueryStatisticsUnknown(ILogger logger);
}
