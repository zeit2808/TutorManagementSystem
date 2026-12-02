using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using TutorManagement.Modules.Academics.Application.Teaching;
using TutorManagement.Modules.Academics.Domain.Teaching;
using TutorManagement.Modules.Academics.Infrastructure.Persistence;
using TutorManagement.Modules.Academics.Infrastructure.Persistence.Repositories;
using TutorManagement.Modules.Finance.Infrastructure.Persistence;
using TutorManagement.Modules.Finance.Infrastructure.Persistence.Repositories;
using TutorManagement.Modules.Organizations.Infrastructure.Persistence;
using TutorManagement.Modules.Organizations.Infrastructure.Persistence.Repositories;

namespace TutorManagement.IntegrationTests;

/// <summary>
/// A10: the read-only classes whose hand-written SQL reads another module's tables
/// (docs/DOC-CHEO-GIUA-CAC-KHOI.md). Every method — including ones added later — is called once against a fully
/// migrated database. Postgres checks every table and column name while planning a query, even when no row matches,
/// so a renamed or dropped column in the other module turns exactly the affected method red here.
/// </summary>
public sealed class RealPostgresCrossModuleReaderTests
{
    private static readonly Type[] Readers =
    [
        typeof(TuitionAcademicsReader),
        typeof(PayrollAcademicsReader),
        typeof(TeachingNameReader),
        typeof(StudentTimetableStore),
        typeof(PersonalScheduleStore),
        typeof(RoomArchiveGuard)
    ];

    public static TheoryData<string> ReaderMethods()
    {
        var data = new TheoryData<string>();
        foreach (var method in Readers.SelectMany(QueryMethods))
            data.Add($"{method.DeclaringType!.Name}.{method.Name}");
        return data;
    }

    [Fact]
    public void Every_reader_has_methods_to_check() =>
        Assert.All(Readers, reader => Assert.NotEmpty(QueryMethods(reader)));

    [LocalPostgresTheory]
    [MemberData(nameof(ReaderMethods))]
    public async Task Cross_module_query_matches_the_migrated_schema(string readerMethod)
    {
        var (typeName, methodName) = (readerMethod.Split('.')[0], readerMethod.Split('.')[1]);
        var reader = Readers.Single(x => x.Name == typeName);
        var method = QueryMethods(reader).Single(x => x.Name == methodName);

        await using var services = BuildServices();
        await using var scope = services.CreateAsyncScope();
        var instance = method.IsStatic ? null : ActivatorUtilities.CreateInstance(scope.ServiceProvider, reader);
        var arguments = method.GetParameters().Select(p => ArgumentFor(p, scope.ServiceProvider)).ToArray();

        var task = (Task)method.Invoke(instance, arguments)!;
        await task;
        if (task.GetType().GetProperty("Result")?.GetValue(task) is IAsyncDisposable disposable)
            await disposable.DisposeAsync();
    }

    /// <summary>Methods that talk to the database: everything returning a Task, public or internal, instance or static.</summary>
    private static MethodInfo[] QueryMethods(Type reader) =>
        reader.GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic |
                          BindingFlags.DeclaredOnly)
            .Where(m => !m.IsPrivate && !m.IsSpecialName && typeof(Task).IsAssignableFrom(m.ReturnType))
            .OrderBy(m => m.Name, StringComparer.Ordinal)
            .ToArray();

    /// <summary>
    /// Random ids (one per collection) so queries filtered by <c>ANY(@ids)</c> are not skipped for being empty; they
    /// match nothing, which is all that is needed for Postgres to check the SQL.
    /// </summary>
    private static object? ArgumentFor(ParameterInfo parameter, IServiceProvider services)
    {
        var type = parameter.ParameterType;
        if (type == typeof(Guid)) return Guid.NewGuid();
        if (type == typeof(Guid?)) return Guid.NewGuid();
        if (type == typeof(DateTimeOffset)) return DateTimeOffset.UtcNow;
        if (type == typeof(DateTimeOffset?)) return DateTimeOffset.UtcNow;
        if (type == typeof(DateOnly)) return DateOnly.FromDateTime(DateTime.UtcNow);
        if (type == typeof(int)) return 1;
        if (type == typeof(bool)) return false;
        if (type == typeof(CancellationToken)) return CancellationToken.None;
        if (type.IsAssignableFrom(typeof(Guid[]))) return new[] { Guid.NewGuid() };
        if (type == typeof(IReadOnlyList<TeachingSession>)) return Array.Empty<TeachingSession>();
        if (typeof(DbContext).IsAssignableFrom(type)) return services.GetRequiredService(type);
        throw new InvalidOperationException(
            $"No test value for parameter '{parameter.Name}' of type {type.Name}; add one to {nameof(ArgumentFor)}.");
    }

    private static ServiceProvider BuildServices()
    {
        var connectionString = Environment.GetEnvironmentVariable("TM_E2E_CONNECTION_STRING") ??
            new ConfigurationBuilder().AddUserSecrets("TutorManagement.Api-LocalDevelopment").Build()
                .GetConnectionString("MainDatabase") ??
            throw new InvalidOperationException("Configure the local E2E connection string.");
        var services = new ServiceCollection();
        services.AddDbContext<FinanceDbContext>(o => o.UseNpgsql(connectionString));
        services.AddDbContext<AcademicsDbContext>(o => o.UseNpgsql(connectionString));
        services.AddDbContext<OrganizationDbContext>(o => o.UseNpgsql(connectionString));
        services.AddScoped<IStudentTimetableStore, StudentTimetableStore>();
        return services.BuildServiceProvider();
    }
}

/// <summary>The Theory counterpart of <see cref="LocalPostgresFactAttribute"/>.</summary>
public sealed class LocalPostgresTheoryAttribute : TheoryAttribute
{
    public LocalPostgresTheoryAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("TM_E2E_CONNECTION_STRING")) &&
            Environment.GetEnvironmentVariable("TM_RUN_LOCAL_E2E") != "1")
            Skip = "Select AuthE2E.runsettings in Visual Studio, or set TM_E2E_CONNECTION_STRING explicitly.";
    }
}
