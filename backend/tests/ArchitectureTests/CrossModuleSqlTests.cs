using System.Text.RegularExpressions;

namespace TutorManagement.ArchitectureTests;

/// <summary>
/// Hand-written SQL that touches another module's schema compiles even after that module renames a column, and only
/// fails at run time. Every such place is listed here (and in docs/DOC-CHEO-GIUA-CAC-KHOI.md); SQL that reaches into
/// another schema from anywhere else fails this test. Columns are checked by
/// IntegrationTests/RealPostgresCrossModuleReaderTests on a migrated database.
/// </summary>
public sealed partial class CrossModuleSqlTests
{
    private static readonly Dictionary<string, string> SchemaOwners = new Dictionary<string, string>
    {
        ["iam"] = "IdentityAccess",
        ["organization"] = "Organizations",
        ["academics"] = "Academics",
        ["finance"] = "Finance",
        ["ops"] = "BuildingBlocks"
    };

    /// <summary>File (relative to src/, forward slashes) → the other modules' tables its SQL touches.</summary>
    private static readonly Dictionary<string, string[]> Registered = new Dictionary<string, string[]>
    {
        ["Modules/Organizations/TutorManagement.Modules.Organizations.Infrastructure/Persistence/Repositories/CenterApplicationStore.cs"] =
            ["iam.email_outbox_messages"],
        ["Modules/Organizations/TutorManagement.Modules.Organizations.Infrastructure/Persistence/Repositories/RoomArchiveGuard.cs"] =
            ["academics.teaching_sessions"],
        ["Modules/Academics/TutorManagement.Modules.Academics.Infrastructure/Persistence/Repositories/ClassRegistrationStore.cs"] =
            ["organization.centers"],
        ["Modules/Academics/TutorManagement.Modules.Academics.Infrastructure/Persistence/Repositories/CourseDirectoryStore.cs"] =
            ["organization.centers"],
        ["Modules/Academics/TutorManagement.Modules.Academics.Infrastructure/Persistence/Repositories/ScheduleChangeStores.cs"] =
            ["iam.email_outbox_messages", "iam.users"],
        ["Modules/Academics/TutorManagement.Modules.Academics.Infrastructure/Persistence/Repositories/ScheduleReadStores.cs"] =
            ["organization.centers", "organization.rooms"],
        ["Modules/Academics/TutorManagement.Modules.Academics.Infrastructure/Persistence/Repositories/StudentLinkStore.cs"] =
            ["organization.centers"],
        ["Modules/Academics/TutorManagement.Modules.Academics.Infrastructure/Persistence/Repositories/TeachingNameReader.cs"] =
            ["organization.rooms"],
        ["Modules/Academics/TutorManagement.Modules.Academics.Infrastructure/Persistence/Repositories/TeachingStore.cs"] =
            ["organization.rooms"],
        ["Modules/Finance/TutorManagement.Modules.Finance.Infrastructure/Persistence/Repositories/PaymentOpsStore.cs"] =
            ["academics.students"],
        ["Modules/Finance/TutorManagement.Modules.Finance.Infrastructure/Persistence/Repositories/PayrollAcademicsReader.cs"] =
            ["academics.attendance_sheets", "academics.classes", "academics.teachers", "academics.teaching_sessions",
             "organization.centers"],
        ["Modules/Finance/TutorManagement.Modules.Finance.Infrastructure/Persistence/Repositories/TuitionAcademicsReader.cs"] =
            ["academics.attendance_entries", "academics.attendance_sheets", "academics.classes", "academics.enrollments",
             "academics.students", "academics.teaching_sessions", "organization.centers"],
        ["Modules/Finance/TutorManagement.Modules.Finance.Infrastructure/Persistence/Repositories/TuitionStore.cs"] =
            ["iam.email_outbox_messages", "iam.users"]
    };

    [Fact]
    public void Sql_reaches_into_another_modules_schema_only_from_registered_files()
    {
        var found = ScanModules();

        var unregistered = found
            .SelectMany(pair => pair.Value
                .Where(table => !Registered.TryGetValue(pair.Key, out var allowed) || !allowed.Contains(table))
                .Select(table => $"{pair.Key} -> {table}"))
            .ToArray();
        var stale = Registered
            .SelectMany(pair => pair.Value
                .Where(table => !found.TryGetValue(pair.Key, out var used) || !used.Contains(table))
                .Select(table => $"{pair.Key} -> {table}"))
            .ToArray();

        Assert.True(unregistered.Length == 0,
            "New SQL reads another module's tables. Prefer going through that module's Contracts; if a direct read is " +
            "really needed, register it in CrossModuleSqlTests and docs/DOC-CHEO-GIUA-CAC-KHOI.md, and cover it in " +
            "RealPostgresCrossModuleReaderTests:" + Environment.NewLine + string.Join(Environment.NewLine, unregistered));
        Assert.True(stale.Length == 0,
            "These registered cross-module reads no longer exist; remove them from CrossModuleSqlTests and " +
            "docs/DOC-CHEO-GIUA-CAC-KHOI.md:" + Environment.NewLine + string.Join(Environment.NewLine, stale));
    }

    private static Dictionary<string, HashSet<string>> ScanModules()
    {
        var src = Path.Combine(ArchitectureTestPaths.BackendRoot, "src");
        var result = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        foreach (var file in Directory.EnumerateFiles(Path.Combine(src, "Modules"), "*.cs", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(src, file).Replace('\\', '/');
            if (relative.Contains("/Migrations/", StringComparison.Ordinal) ||
                relative.Contains("/bin/", StringComparison.Ordinal) ||
                relative.Contains("/obj/", StringComparison.Ordinal))
                continue;

            var owner = relative.Split('/')[1];
            foreach (Match match in QualifiedTable().Matches(File.ReadAllText(file)))
            {
                var schema = match.Groups["schema"].Value;
                if (SchemaOwners[schema] == owner)
                    continue;
                if (!result.TryGetValue(relative, out var tables))
                    result[relative] = tables = new HashSet<string>(StringComparer.Ordinal);
                tables.Add($"{schema}.{match.Groups["table"].Value}");
            }
        }

        return result;
    }

    [GeneratedRegex(@"\b(?<schema>iam|organization|academics|finance|ops)\.(?<table>[a-z_][a-z0-9_]*)\b")]
    private static partial Regex QualifiedTable();
}
