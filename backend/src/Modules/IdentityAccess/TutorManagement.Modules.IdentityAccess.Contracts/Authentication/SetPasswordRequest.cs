namespace TutorManagement.Modules.IdentityAccess.Contracts.Authentication;

/// <summary>
/// A backup password for an account that signs in with Google only. <paramref name="IdToken"/> is a fresh Google
/// sign-in (at most 10 minutes old) of the Google account linked to this account. <paramref name="Username"/> is
/// optional and only accepted while the account has none.
/// </summary>
public sealed record SetPasswordRequest(string IdToken, string NewPassword, string ConfirmPassword, string? Username);
