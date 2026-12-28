using System.Text.Json;
using TutorManagement.Application.Abstractions.Clock;
using TutorManagement.Modules.Finance.Application.Tuition;
using TutorManagement.Modules.Finance.Domain.Payments;
using TutorManagement.Modules.Finance.Domain.Tuition;
using TutorManagement.Modules.IdentityAccess.Contracts.Authentication;
using TutorManagement.Modules.IdentityAccess.Contracts.Members;
using TutorManagement.SharedKernel.Primitives;

namespace TutorManagement.Modules.Finance.Application.Payments;

/// <summary>What the owner and managers see about the bank feed. Secrets are never returned, only whether they are set.</summary>
public sealed class PaymentProviderDto
{
    public bool Configured { get; init; }
    public string Provider { get; init; } = nameof(PaymentProvider.Sepay);
    public string Mode { get; init; } = nameof(PaymentProviderMode.Off);
    public string? BankBin { get; init; }
    public string? AccountNumber { get; init; }

    /// <summary>False when the tuition bank account changed after the feed was set up: save again to follow it.</summary>
    public bool AccountMatchesSettings { get; init; }

    /// <summary>Path to paste into SePay as the webhook URL, after the public API address.</summary>
    public string? WebhookPath { get; init; }

    public bool HasWebhookSecret { get; init; }
    public bool HasApiToken { get; init; }
    public long InvalidSignatureCount { get; init; }
    public DateTimeOffset? LastInvalidSignatureAtUtc { get; init; }
    public DateTimeOffset? LastPulledAtUtc { get; init; }
    public string? LastPullError { get; init; }
    public DateTimeOffset? UpdatedAtUtc { get; init; }
    public int Version { get; init; }
}

/// <summary>The caller's request context, recorded in the security audit when the password is checked.</summary>
public sealed record RequestOrigin(string? ClientIp, string? UserAgent, string? TraceId);

public static class PaymentErrors
{
    public const int MinSecretLength = 16;
    public const int MaxSecretLength = 256;
    public const int MaxTokenLength = 512;

    public static readonly Error InvalidMode = new("validation_error", "mode must be Off, Shadow or Auto.", "mode");
    public static readonly Error AutoNotAvailable = new("payment_auto_not_available",
        "Switch to Shadow first and compare its results with the receipts staff record; Auto can only follow Shadow.", "mode");
    public static readonly Error InvalidWebhookSecret = new("validation_error",
        $"webhookSecret must be {MinSecretLength}–{MaxSecretLength} characters without spaces.", "webhookSecret");
    public static readonly Error InvalidApiToken = new("validation_error",
        $"apiToken must be {MinSecretLength}–{MaxTokenLength} characters without spaces.", "apiToken");
    public static readonly Error SecretsRequired = new("validation_error",
        "webhookSecret and apiToken are required when connecting for the first time.", "webhookSecret");
    public static readonly Error InvalidPassword = new("payment_invalid_password",
        "The password is not correct, or too many attempts were made. Try again later.", "currentPassword");
    public static readonly Error PasswordRequired = new("payment_password_required",
        "This account signs in with Google only. Set a password (Forgot password) before changing payment settings.",
        "currentPassword");
    public static readonly Error TokenInUse = new("payment_token_in_use",
        "This SePay API token is already connected to another center.", "apiToken");
    public static readonly Error InvalidReportRange = new("validation_error", "to must be on or after from, at most 93 days later.", "to");
    public static readonly Error NotPulling = new("payment_not_pulling",
        "SePay is not connected, or it is Off; connect it in Shadow mode first.");
    public static readonly Error ConfigVersion = new("tuition_concurrent_change",
        "The payment settings were changed by another request. Reload and try again.", "expectedVersion");
}

/// <summary>
/// The owner connects the center's SePay account (docs/THANH-TOAN-QR-KE-HOACH.md, Round 2c, D7):
/// password asked again, every change audited and emailed to all owners, secrets stored encrypted and never shown.
/// Auto can only follow Shadow (Round 3b).
/// </summary>
public sealed class PaymentProviderWorkflow(
    ITuitionStore store,
    ISecretProtector protector,
    IPasswordReauthenticator reauthenticator,
    ICenterMemberDirectory members,
    IClock clock)
{
    private const PaymentProvider Provider = PaymentProvider.Sepay;
    private static readonly string ProviderName = Provider.ToString();
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<PaymentProviderDto> GetAsync(Guid centerId, CancellationToken token)
    {
        var config = await store.FindProviderConfigAsync(centerId, Provider, token);
        var settings = await store.FindSettingsAsync(centerId, token);
        return View(config, settings);
    }

    public async Task<Result<PaymentProviderDto>> SaveAsync(Guid centerId, Guid actorId, string currentPassword, string? mode,
        string? webhookSecret, string? apiToken, int expectedVersion, RequestOrigin origin, CancellationToken token)
    {
        PaymentProviderMode wanted;
        switch (mode)
        {
            case nameof(PaymentProviderMode.Off): wanted = PaymentProviderMode.Off; break;
            case nameof(PaymentProviderMode.Shadow): wanted = PaymentProviderMode.Shadow; break;
            case nameof(PaymentProviderMode.Auto): wanted = PaymentProviderMode.Auto; break;
            default: return Result<PaymentProviderDto>.Failure(PaymentErrors.InvalidMode);
        }
        var secret = Clean(webhookSecret);
        var apiKey = Clean(apiToken);
        if (secret is not null && !IsValid(secret, PaymentErrors.MaxSecretLength))
            return Result<PaymentProviderDto>.Failure(PaymentErrors.InvalidWebhookSecret);
        if (apiKey is not null && !IsValid(apiKey, PaymentErrors.MaxTokenLength))
            return Result<PaymentProviderDto>.Failure(PaymentErrors.InvalidApiToken);

        // Checked before anything is read or locked, so a wrong password reveals nothing about the settings.
        var rejected = OwnerAlerts.Reject(await reauthenticator.VerifyAsync(actorId, currentPassword, origin.ClientIp,
            origin.UserAgent, origin.TraceId, token));
        if (rejected is not null) return Result<PaymentProviderDto>.Failure(rejected);

        await using var guard = await store.BeginCenterGuardAsync(centerId, token);
        var settings = await store.FindSettingsAsync(centerId, token);
        if (settings is null || !settings.HasBankAccount) return Result<PaymentProviderDto>.Failure(TuitionErrors.BankNotConfigured);
        var config = await store.FindProviderConfigAsync(centerId, Provider, token);
        if ((config?.Version ?? 0) != expectedVersion) return Result<PaymentProviderDto>.Failure(PaymentErrors.ConfigVersion);
        // K18/K21: Auto only after a Shadow period; switching on records auto_since, earlier transfers never book.
        if (wanted == PaymentProviderMode.Auto && config?.Mode is not (PaymentProviderMode.Shadow or PaymentProviderMode.Auto))
            return Result<PaymentProviderDto>.Failure(PaymentErrors.AutoNotAvailable);

        var now = clock.UtcNow;
        var changes = new List<string>();
        string? before = null;
        if (config is null)
        {
            if (secret is null || apiKey is null) return Result<PaymentProviderDto>.Failure(PaymentErrors.SecretsRequired);
            config = PaymentProviderConfig.Create(centerId, Provider, settings.BankBin!, settings.BankAccountNumber!,
                Protect(centerId, secret, apiKey), actorId, now);
            config.ChangeMode(wanted, actorId, now);
            await store.AddAsync(config, token);
            changes.Add("Kết nối SePay lần đầu");
            changes.Add($"Chế độ: {wanted}");
        }
        else
        {
            before = Snapshot(config);
            if (secret is not null || apiKey is not null || config.KeyId != protector.ActiveKeyId)
            {
                var keepSecret = secret ?? protector.Unprotect(config.WebhookSecret, config.KeyId,
                    SecretPurposes.WebhookSecret(centerId, ProviderName));
                var keepToken = apiKey ?? protector.Unprotect(config.ApiToken, config.KeyId,
                    SecretPurposes.ApiToken(centerId, ProviderName));
                config.ReplaceSecrets(Protect(centerId, keepSecret, keepToken), actorId, now);
                if (secret is not null) changes.Add("Đổi Secret Key webhook");
                if (apiKey is not null) changes.Add("Đổi API token");
            }
            if (config.BankBin != settings.BankBin || config.AccountNumber != settings.BankAccountNumber)
            {
                changes.Add($"Tài khoản nhận: {OwnerAlerts.Mask(config.AccountNumber)} → {OwnerAlerts.Mask(settings.BankAccountNumber)}");
                config.ChangeAccount(settings.BankBin!, settings.BankAccountNumber!, actorId, now);
            }
            if (config.Mode != wanted)
            {
                changes.Add($"Chế độ: {config.Mode} → {wanted}");
                config.ChangeMode(wanted, actorId, now);
            }
            if (changes.Count == 0)
            {
                await guard.CommitAsync(token);
                return Result<PaymentProviderDto>.Success(View(config, settings));
            }
        }

        await store.AddAsync(PaymentAuditEvent.Record(centerId, actorId,
            before is null ? "provider_connected" : "provider_changed", "payment_provider_config", config.Id,
            before, Snapshot(config), now), token);
        await OwnerAlerts.QueueAsync(store, members, centerId, actorId, "Cấu hình thanh toán SePay vừa thay đổi",
            "Cấu hình nhận tiền qua SePay của trung tâm vừa được thay đổi.", changes,
            "đổi mật khẩu ngay, kiểm tra lại cấu hình thanh toán và tạo lại API token, Secret Key trên my.sepay.vn.", now, token);
        try { await store.SaveAsync(token); }
        catch (TuitionPersistenceException error) when (error.ConstraintName == "ux_payment_provider_configs_token")
        { return Result<PaymentProviderDto>.Failure(PaymentErrors.TokenInUse); }
        catch (TuitionPersistenceException)
        { return Result<PaymentProviderDto>.Failure(PaymentErrors.ConfigVersion); }
        await guard.CommitAsync(token);
        return Result<PaymentProviderDto>.Success(View(config, settings));
    }

    /// <summary>K18: Shadow next to hand-written receipts for Vietnam dates [from, to], at most 93 days.</summary>
    public async Task<Result<ShadowReportDto>> ShadowReportAsync(Guid centerId, DateOnly from, DateOnly to,
        ITuitionAcademicsReader academics, CancellationToken token)
    {
        // Left out of the query string they arrive as year 1, which no time zone can shift.
        if (from.Year < 2000 || to.Year > 2100 || to < from || to.DayNumber - from.DayNumber > ShadowReport.MaxDays)
            return Result<ShadowReportDto>.Failure(PaymentErrors.InvalidReportRange);
        var start = new DateTimeOffset(from.ToDateTime(TimeOnly.MinValue), FinanceTime.Zone.GetUtcOffset(from.ToDateTime(TimeOnly.MinValue)));
        var endLocal = to.AddDays(1).ToDateTime(TimeOnly.MinValue);
        var end = new DateTimeOffset(endLocal, FinanceTime.Zone.GetUtcOffset(endLocal));
        var transfers = await store.ListBankTransactionsAsync(centerId, start.ToUniversalTime(), end.ToUniversalTime(), token);
        var receipts = await store.ListReceiptsAsync(centerId, token);
        store.Detach();
        return Result<ShadowReportDto>.Success(ShadowReport.Build(from, to,
            transfers.Where(x => x.Status != BankTransactionStatus.Held).ToArray(), receipts,
            await academics.ListStudentsAsync(centerId, token)));
    }

    /// <summary>Asks the Worker to pull now instead of waiting for the next doorbell or the 5-minute cycle.</summary>
    public async Task<Result<PaymentProviderDto>> RequestPullAsync(Guid centerId, CancellationToken token)
    {
        var config = await store.FindProviderConfigAsync(centerId, Provider, token);
        if (config is null || config.Mode == PaymentProviderMode.Off)
            return Result<PaymentProviderDto>.Failure(PaymentErrors.NotPulling);
        config.RequestPull(clock.UtcNow);
        try { await store.SaveAsync(token); }
        catch (TuitionPersistenceException) { return Result<PaymentProviderDto>.Failure(PaymentErrors.ConfigVersion); }
        return Result<PaymentProviderDto>.Success(View(config, await store.FindSettingsAsync(centerId, token)));
    }

    private ProtectedSecrets Protect(Guid centerId, string secret, string apiToken) => new(
        protector.Protect(secret, SecretPurposes.WebhookSecret(centerId, ProviderName)),
        protector.Protect(apiToken, SecretPurposes.ApiToken(centerId, ProviderName)),
        protector.Fingerprint(apiToken, SecretPurposes.ApiTokenFingerprint(ProviderName)),
        protector.ActiveKeyId);

    private static PaymentProviderDto View(PaymentProviderConfig? config, FinanceSettings? settings) =>
        config is null
            ? new PaymentProviderDto { AccountMatchesSettings = false }
            : new PaymentProviderDto
            {
                Configured = true,
                Provider = config.Provider.ToString(),
                Mode = config.Mode.ToString(),
                BankBin = config.BankBin,
                AccountNumber = config.AccountNumber,
                AccountMatchesSettings = settings is not null && settings.BankBin == config.BankBin &&
                                         settings.BankAccountNumber == config.AccountNumber,
                WebhookPath = $"/api/v1/payments/webhooks/sepay/{config.EndpointKey}",
                HasWebhookSecret = config.WebhookSecret.Length > 0,
                HasApiToken = config.ApiToken.Length > 0,
                InvalidSignatureCount = config.InvalidSignatureCount,
                LastInvalidSignatureAtUtc = config.LastInvalidSignatureAtUtc,
                LastPulledAtUtc = config.LastPulledAtUtc,
                LastPullError = config.LastPullError,
                UpdatedAtUtc = config.UpdatedAtUtc,
                Version = config.Version
            };

    /// <summary>Audit snapshot: what changed, never a secret (the fingerprint shows the token changed without revealing it).</summary>
    private static string Snapshot(PaymentProviderConfig config) => JsonSerializer.Serialize(new
    {
        mode = config.Mode.ToString(),
        bankBin = config.BankBin,
        accountNumber = config.AccountNumber,
        keyId = config.KeyId,
        apiTokenFingerprint = config.ApiTokenFingerprint[..12]
    }, Json);

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static bool IsValid(string value, int max) =>
        value.Length >= PaymentErrors.MinSecretLength && value.Length <= max && !value.Any(char.IsWhiteSpace) &&
        !value.Any(char.IsControl);
}
