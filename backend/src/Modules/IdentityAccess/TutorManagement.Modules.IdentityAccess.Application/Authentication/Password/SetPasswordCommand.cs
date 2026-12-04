using System.Text.RegularExpressions;
using TutorManagement.Application.Abstractions.Clock;
using TutorManagement.Application.Abstractions.Messaging;
using TutorManagement.Modules.IdentityAccess.Application.Authentication.Abstractions;
using TutorManagement.Modules.IdentityAccess.Application.Authentication.Google;
using TutorManagement.Modules.IdentityAccess.Domain.Authentication;
using TutorManagement.SharedKernel.Primitives;

namespace TutorManagement.Modules.IdentityAccess.Application.Authentication.Password;

/// <summary>
/// A backup password for an account that signs in with Google only (docs/KE-HOACH-KIEN-TRUC-VA-VAN-HANH.md, mục 6,
/// phương án a): afterwards the same account also opens with its email (or the optional username) and this password,
/// so a Google outage or misconfiguration does not lock students out. No new account or profile is created.
/// </summary>
public sealed record SetPasswordCommand(Guid UserId, string GoogleIdToken, string NewPassword, string? Username,
    string? ClientIp, string? UserAgent, string? TraceId) : ICommand;

public static partial class SetPasswordPolicy
{
    /// <summary>The Google sign-in that proves who is at the keyboard must be this recent.</summary>
    public static readonly TimeSpan GoogleFreshness = TimeSpan.FromMinutes(10);

    public static bool IsValidUsername(string username) => UsernamePattern().IsMatch(username);

    [GeneratedRegex("^[a-zA-Z0-9._-]{3,50}$")]
    private static partial Regex UsernamePattern();
}

public sealed class SetPasswordCommandHandler(
    IGoogleIdentityVerifier verifier,
    IExternalLoginRepository externalLogins,
    IUserRepository users,
    ILoginSecurityRepository loginSecurity,
    IPasswordService passwords,
    IEmailOutboxRepository outbox,
    ISecurityAuditRepository audit,
    IIdentityUnitOfWork unitOfWork,
    IClock clock) : ICommandHandler<SetPasswordCommand>
{
    public async Task<Result> HandleAsync(SetPasswordCommand command, CancellationToken cancellationToken)
    {
        if (!PasswordPolicy.IsValid(command.NewPassword)) return Result.Failure(IdentityErrors.WeakPassword);
        var username = string.IsNullOrWhiteSpace(command.Username) ? null : command.Username.Trim();
        if (username is not null && !SetPasswordPolicy.IsValidUsername(username))
            return Result.Failure(IdentityErrors.InvalidUsername);

        // Whoever holds an open session must also be able to sign in to the linked Google account right now:
        // a borrowed, still signed-in device is not enough to add a password.
        var google = await verifier.VerifyAsync(command.GoogleIdToken, cancellationToken);
        var now = clock.UtcNow;
        if (google is null || google.IssuedAtUtc is not { } issued || issued < now - SetPasswordPolicy.GoogleFreshness ||
            issued > now + TimeSpan.FromMinutes(5))
            return Result.Failure(IdentityErrors.GoogleReauthenticationRequired);

        await using var transaction = await unitOfWork.BeginLoginTransactionAsync(cancellationToken);
        if (await externalLogins.FindUserIdAsync(google.Subject, cancellationToken) != command.UserId)
            return Result.Failure(IdentityErrors.GoogleReauthenticationRequired);
        await loginSecurity.AcquireAsync(command.UserId, cancellationToken);
        var user = await users.FindByIdAsync(command.UserId, cancellationToken);
        if (user is null || !user.IsActive) return Result.Failure(IdentityErrors.InvalidCredentials);
        if (user.HasLocalPassword) return Result.Failure(IdentityErrors.PasswordAlreadySet);
        // A password login requires a verified email, so a password here would only lock the account out differently.
        if (!user.IsEmailVerified) return Result.Failure(IdentityErrors.EmailNotVerified);
        if (username is not null)
        {
            if (user.Username is not null) return Result.Failure(IdentityErrors.InvalidUsername);
            if (await users.ExistsByNormalizedUsernameAsync(RegistrationInput.NormalizeUsername(username), cancellationToken))
                return Result.Failure(IdentityErrors.UsernameAlreadyExists);
            user.SetUsername(username);
        }

        user.ChangePasswordHash(passwords.Hash(command.NewPassword));
        await outbox.AddAsync(PasswordSecurityMessageFactory.CreatePasswordSet(user, now), cancellationToken);
        await audit.AddAsync(SecurityAuditEvent.Create(user.Id, SecurityAuditEventTypes.PasswordSet, now,
            command.TraceId, command.ClientIp, command.UserAgent), cancellationToken);
        try { await unitOfWork.SaveChangesAsync(cancellationToken); }
        catch (IdentityDuplicateException) { return Result.Failure(IdentityErrors.UsernameAlreadyExists); }
        catch (IdentityConcurrencyException) { return Result.Failure(IdentityErrors.PasswordAlreadySet); }
        await transaction.CommitAsync(cancellationToken);
        return Result.Success();
    }
}
