namespace TutorManagement.Infrastructure.Scheduling;

/// <summary>
/// How long revoked or expired invitations and one-time links stay before the retention jobs delete them
/// (setting <c>LinkRetention:Days</c>, shared by the IdentityAccess and Academics jobs).
/// </summary>
public static class LinkRetention
{
    public const string SettingKey = "LinkRetention:Days";
    public const int DefaultDays = 7;

    public static int EnsureValid(int days) =>
        days is < 1 or > 3650
            ? throw new InvalidOperationException($"{SettingKey} must be between 1 and 3650.")
            : days;
}
