using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using TutorManagement.Modules.IdentityAccess.Application.Authentication.Abstractions;
using TutorManagement.Modules.IdentityAccess.Domain.Authentication;
using TutorManagement.Modules.IdentityAccess.Infrastructure.Persistence;

namespace TutorManagement.IntegrationTests;

/// <summary>
/// Center owners apply to use the platform (docs/KE-HOACH-KIEN-TRUC-VA-VAN-HANH.md, mục 5, phương án A): public
/// form → email confirmation → a platform administrator approves (center + owner invitation) or rejects with a
/// reason; unconfirmed applications expire after 7 days.
/// </summary>
public sealed partial class RealPostgresCenterApplicationTests
{
    private const string AdminPassword = "Quan-Tri-Vien!2026";

    [LocalPostgresFact]
    public async Task An_application_is_confirmed_by_email_then_approved_or_rejected_by_a_platform_admin()
    {
        var connectionString = Environment.GetEnvironmentVariable("TM_E2E_CONNECTION_STRING") ??
            new ConfigurationBuilder().AddUserSecrets("TutorManagement.Api-LocalDevelopment").Build()
                .GetConnectionString("MainDatabase") ??
            throw new InvalidOperationException("Configure a local test database.");
        var parsed = new NpgsqlConnectionStringBuilder(connectionString);
        if (!new[] { "localhost", "127.0.0.1", "::1" }.Contains(parsed.Host, StringComparer.OrdinalIgnoreCase) ||
            parsed.Database != "tutor_management")
            throw new InvalidOperationException("This opt-in test only runs on local tutor_management.");

        var suffix = Guid.NewGuid().ToString("N")[..12];
        var adminEmail = $"admin_{suffix}@example.com";
        var approvedEmail = $"chu_{suffix}@example.com";
        var rejectedEmail = $"tu_choi_{suffix}@example.com";
        // 12 digits: a center registered as a household business uses its owner's citizen ID number.
        var taxCode = string.Concat(RandomNumberGenerator.GetInt32(100_000, 999_999).ToString(System.Globalization.CultureInfo.InvariantCulture),
            RandomNumberGenerator.GetInt32(100_000, 999_999).ToString(System.Globalization.CultureInfo.InvariantCulture));
        var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Testing");
            builder.UseSetting("ConnectionStrings:MainDatabase", connectionString);
            builder.UseSetting("Jwt:Issuer", "TutorManagement.CenterApplicationE2E");
            builder.UseSetting("Jwt:Audience", "TutorManagement.CenterApplicationE2E");
            builder.UseSetting("Jwt:SigningKey", Convert.ToBase64String(RandomNumberGenerator.GetBytes(64)));
            builder.UseSetting("Authentication:RefreshCookie:Secure", "false");
            builder.UseSetting("RateLimit:CenterApplicationPermitLimit", "100");
        });

        try
        {
            await using (var scope = factory.Services.CreateAsyncScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
                var hash = scope.ServiceProvider.GetRequiredService<IPasswordService>().Hash(AdminPassword);
                var admin = User.Create($"admin_{suffix}", adminEmail, "0912345678", hash, DateTimeOffset.UtcNow);
                admin.VerifyEmail(DateTimeOffset.UtcNow);
                admin.AssignRole(SystemRoles.PlatformAdminId);
                db.Users.Add(admin);
                await db.SaveChangesAsync();
            }

            using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });
            using var login = await client.PostAsJsonAsync("/api/v1/auth/login",
                new { username = $"admin_{suffix}", password = AdminPassword });
            Assert.Equal(HttpStatusCode.OK, login.StatusCode);
            using var loginJson = JsonDocument.Parse(await login.Content.ReadAsStringAsync());
            var access = loginJson.RootElement.GetProperty("data").GetProperty("accessToken").GetString();

            async Task<HttpResponseMessage> AdminAsync(HttpMethod method, string path, object? body = null)
            {
                using var request = new HttpRequestMessage(method, path)
                {
                    Content = body is null ? null : JsonContent.Create(body)
                };
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", access);
                return await client.SendAsync(request);
            }

            object Form(string email, string center) => new
            {
                centerName = center, province = "TP. Hồ Chí Minh", contactName = "Nguyễn Văn A", email,
                phone = "0987654321", scale = "From30To100", note = "Cần quản lý học phí", captchaToken = "test"
            };

            // 1. Submit: answered 202, a confirmation email goes out. A quick second submission sends nothing more.
            using (var submit = await client.PostAsJsonAsync("/api/v1/center-applications", Form(approvedEmail, "Ánh Sao")))
                Assert.Equal(HttpStatusCode.Accepted, submit.StatusCode);
            using (var again = await client.PostAsJsonAsync("/api/v1/center-applications", Form(approvedEmail, "Ánh Sao 2")))
                Assert.Equal(HttpStatusCode.Accepted, again.StatusCode);
            Assert.Equal(1L, await CountEmailsAsync(connectionString, approvedEmail, "Xác nhận email%"));
            using (var invalid = await client.PostAsJsonAsync("/api/v1/center-applications",
                       new { centerName = "", province = "", contactName = "", email = "x", phone = "1", scale = "Big" }))
                Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);

            // Not confirmed yet: not in the review queue.
            Assert.DoesNotContain(approvedEmail, await ListAsync(AdminAsync, "Submitted"), StringComparison.Ordinal);
            Assert.Contains(approvedEmail, await ListAsync(AdminAsync, "EmailPending"), StringComparison.Ordinal);

            // 2. Confirm: the applicant gets the private status link, the admin gets a "new application" email.
            using (var wrong = await client.PostAsJsonAsync("/api/v1/center-applications/confirm",
                       new { token = "khong-phai-ma-xac-nhan-that" }))
                Assert.Equal(HttpStatusCode.BadRequest, wrong.StatusCode);
            var confirmToken = await ReadCodeAsync(connectionString, approvedEmail, "Xác nhận email%");
            string statusToken;
            using (var confirm = await client.PostAsJsonAsync("/api/v1/center-applications/confirm", new { token = confirmToken }))
            {
                Assert.Equal(HttpStatusCode.OK, confirm.StatusCode);
                using var json = JsonDocument.Parse(await confirm.Content.ReadAsStringAsync());
                var data = json.RootElement.GetProperty("data");
                Assert.Equal("Submitted", data.GetProperty("status").GetString());
                // The quick second submission changed nothing: no email went out to confirm its answers.
                Assert.Equal("Ánh Sao", data.GetProperty("centerName").GetString());
                statusToken = data.GetProperty("statusToken").GetString()!;
            }
            using (var twice = await client.PostAsJsonAsync("/api/v1/center-applications/confirm", new { token = confirmToken }))
            {
                Assert.Equal(HttpStatusCode.OK, twice.StatusCode);
                using var json = JsonDocument.Parse(await twice.Content.ReadAsStringAsync());
                Assert.False(json.RootElement.GetProperty("data").TryGetProperty("statusToken", out var token) &&
                    token.ValueKind == JsonValueKind.String);
            }
            Assert.Equal(1L, await CountEmailsAsync(connectionString, approvedEmail, "Đã nhận đơn%"));
            Assert.Equal(1L, await CountEmailsAsync(connectionString, adminEmail, "Đơn xin dùng mới%"));
            Assert.Equal("Submitted", await StatusAsync(client, statusToken));

            // 3. Approve with the legal details staff checked: the center exists, approved, and the owner is invited.
            var applicationId = await FindIdAsync(AdminAsync, approvedEmail);
            using (var approve = await AdminAsync(HttpMethod.Post, $"/api/v1/platform/center-applications/{applicationId}/approve",
                       new { legalName = "Hộ kinh doanh Trung tâm Ánh Sao", taxCode, address = "1 Lê Lợi, Quận 1, TP.HCM" }))
            {
                Assert.Equal(HttpStatusCode.OK, approve.StatusCode);
                using var json = JsonDocument.Parse(await approve.Content.ReadAsStringAsync());
                var data = json.RootElement.GetProperty("data");
                Assert.True(data.GetProperty("invitationSent").GetBoolean());
                Assert.Equal("Approved", data.GetProperty("application").GetProperty("status").GetString());
                Assert.Equal($"admin_{suffix}", data.GetProperty("application").GetProperty("reviewedByName").GetString());
            }
            using (var twice = await AdminAsync(HttpMethod.Post, $"/api/v1/platform/center-applications/{applicationId}/approve",
                       new { legalName = "Công ty TNHH Ánh Sao", taxCode, address = "1 Lê Lợi" }))
                Assert.Equal(HttpStatusCode.Conflict, twice.StatusCode);
            Assert.Equal("Approved", await StatusAsync(client, statusToken));
            await using (var connection = new NpgsqlConnection(connectionString))
            {
                await connection.OpenAsync();
                await using var center = new NpgsqlCommand("""
                    SELECT c.status, c.display_name, c.contact_email,
                           (SELECT count(*) FROM iam.center_invitations i WHERE i.center_id = c.id AND i.email = @email)
                    FROM organization.centers c WHERE c.tax_code = @tax
                    """, connection);
                center.Parameters.AddWithValue("tax", taxCode);
                center.Parameters.AddWithValue("email", approvedEmail);
                await using var reader = await center.ExecuteReaderAsync();
                Assert.True(await reader.ReadAsync());
                Assert.Equal("Approved", reader.GetString(0));
                Assert.Equal("Ánh Sao", reader.GetString(1));
                Assert.Equal(approvedEmail, reader.GetString(2));
                Assert.Equal(1L, reader.GetInt64(3));
            }
            Assert.Equal(1L, await CountEmailsAsync(connectionString, approvedEmail, "Đơn xin dùng % đã được duyệt"));
            // One email after approval: it carries the owner invitation, no separate "Lời mời tham gia" message.
            Assert.Equal(0L, await CountEmailsAsync(connectionString, approvedEmail, "Lời mời tham gia%"));
            await using (var connection = new NpgsqlConnection(connectionString))
            {
                await connection.OpenAsync();
                await using var body = new NpgsqlCommand("""
                    SELECT body FROM iam.email_outbox_messages WHERE recipient = @r AND subject LIKE 'Đơn xin dùng % đã được duyệt'
                    """, connection);
                body.Parameters.AddWithValue("r", approvedEmail);
                var text = (string)(await body.ExecuteScalarAsync())!;
                Assert.Contains("Mã lời mời:", text, StringComparison.Ordinal);
            }

            // 4. Reject with a reason: the applicant sees it on the status page and by email.
            using (await client.PostAsJsonAsync("/api/v1/center-applications", Form(rejectedEmail, "Bình Minh"))) { }
            using (var confirm = await client.PostAsJsonAsync("/api/v1/center-applications/confirm",
                       new { token = await ReadCodeAsync(connectionString, rejectedEmail, "Xác nhận email%") }))
                Assert.Equal(HttpStatusCode.OK, confirm.StatusCode);
            var rejectedId = await FindIdAsync(AdminAsync, rejectedEmail);
            using (var reject = await AdminAsync(HttpMethod.Post, $"/api/v1/platform/center-applications/{rejectedId}/reject",
                       new { reason = "Không liên lạc được qua số điện thoại đã đăng ký." }))
                Assert.Equal(HttpStatusCode.OK, reject.StatusCode);
            var rejectedStatus = await ReadCodeAsync(connectionString, rejectedEmail, "Đã nhận đơn%");
            using (var status = await client.PostAsJsonAsync("/api/v1/center-applications/status", new { token = rejectedStatus }))
            {
                using var json = JsonDocument.Parse(await status.Content.ReadAsStringAsync());
                var data = json.RootElement.GetProperty("data");
                Assert.Equal("Rejected", data.GetProperty("status").GetString());
                Assert.Contains("Không liên lạc được", data.GetProperty("rejectionReason").GetString(), StringComparison.Ordinal);
            }
            Assert.Equal(1L, await CountEmailsAsync(connectionString, rejectedEmail, "Đơn xin dùng % chưa được chấp nhận"));

            // 5. After a rejection the same email may apply again; an unconfirmed one expires after 7 days and
            //    frees the slot for a new application.
            using (var reapply = await client.PostAsJsonAsync("/api/v1/center-applications", Form(rejectedEmail, "Bình Minh")))
                Assert.Equal(HttpStatusCode.Accepted, reapply.StatusCode);
            await ExecuteAsync(connectionString, """
                UPDATE organization.center_applications SET expires_at_utc = now() - interval '1 minute',
                       last_email_sent_at_utc = now() - interval '1 hour'
                WHERE normalized_email = upper(@email) AND status = 'EmailPending'
                """, rejectedEmail);
            Assert.Contains(rejectedEmail, await ListAsync(AdminAsync, "Expired"), StringComparison.Ordinal);
            using (var fresh = await client.PostAsJsonAsync("/api/v1/center-applications", Form(rejectedEmail, "Bình Minh")))
                Assert.Equal(HttpStatusCode.Accepted, fresh.StatusCode);
            await using (var connection = new NpgsqlConnection(connectionString))
            {
                await connection.OpenAsync();
                await using var statuses = new NpgsqlCommand("""
                    SELECT string_agg(status, ',' ORDER BY created_at_utc) FROM organization.center_applications
                    WHERE normalized_email = upper(@email)
                    """, connection);
                statuses.Parameters.AddWithValue("email", rejectedEmail);
                Assert.Equal("Rejected,Expired,EmailPending", (string)(await statuses.ExecuteScalarAsync())!);
            }

            // Only platform administrators see the queue.
            using (var anonymous = await client.GetAsync("/api/v1/platform/center-applications"))
                Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        }
        finally
        {
            factory.Dispose();
            await ExecuteAsync(connectionString, """
                DELETE FROM iam.center_invitations WHERE normalized_email = upper(@email);
                DELETE FROM organization.center_applications WHERE email LIKE '%' || @suffix || '@example.com';
                DELETE FROM organization.centers WHERE contact_email = @email;
                DELETE FROM iam.email_outbox_messages WHERE recipient LIKE '%' || @suffix || '@example.com';
                DELETE FROM iam.security_audit_events WHERE user_id IN (SELECT id FROM iam.users WHERE normalized_email = upper(@admin));
                DELETE FROM iam.user_roles WHERE user_id IN (SELECT id FROM iam.users WHERE normalized_email = upper(@admin));
                DELETE FROM iam.users WHERE normalized_email = upper(@admin);
                """, approvedEmail, suffix, adminEmail);
        }
    }

    private static async Task<string> ListAsync(Func<HttpMethod, string, object?, Task<HttpResponseMessage>> admin,
        string status)
    {
        using var response = await admin(HttpMethod.Get, $"/api/v1/platform/center-applications?status={status}&pageSize=100", null);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadAsStringAsync();
    }

    private static async Task<Guid> FindIdAsync(Func<HttpMethod, string, object?, Task<HttpResponseMessage>> admin,
        string email)
    {
        using var response = await admin(HttpMethod.Get,
            $"/api/v1/platform/center-applications?status=Submitted&search={Uri.EscapeDataString(email)}", null);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var item = Assert.Single(json.RootElement.GetProperty("data").GetProperty("items").EnumerateArray());
        return item.GetProperty("id").GetGuid();
    }

    private static async Task<string> StatusAsync(HttpClient client, string token)
    {
        using var response = await client.PostAsJsonAsync("/api/v1/center-applications/status", new { token });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return json.RootElement.GetProperty("data").GetProperty("status").GetString()!;
    }

    private static async Task<long> CountEmailsAsync(string connectionString, string recipient, string subjectLike)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(
            "SELECT count(*) FROM iam.email_outbox_messages WHERE recipient = @r AND subject LIKE @s", connection);
        command.Parameters.AddWithValue("r", recipient);
        command.Parameters.AddWithValue("s", subjectLike);
        return (long)(await command.ExecuteScalarAsync())!;
    }

    /// <summary>Without Frontend:BaseUrl the emails carry the bare code ("Mã: …").</summary>
    private static async Task<string> ReadCodeAsync(string connectionString, string recipient, string subjectLike)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand("""
            SELECT body FROM iam.email_outbox_messages WHERE recipient = @r AND subject LIKE @s
            ORDER BY created_at_utc DESC LIMIT 1
            """, connection);
        command.Parameters.AddWithValue("r", recipient);
        command.Parameters.AddWithValue("s", subjectLike);
        var body = (string)(await command.ExecuteScalarAsync())!;
        return CodePattern().Match(body).Groups[1].Value;
    }

    private static async Task ExecuteAsync(string connectionString, string sql, string email, string? suffix = null,
        string? admin = null)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.AddWithValue("email", email);
        if (suffix is not null) command.Parameters.AddWithValue("suffix", suffix);
        if (admin is not null) command.Parameters.AddWithValue("admin", admin);
        await command.ExecuteNonQueryAsync();
    }

    [GeneratedRegex(@"Mã: (\S+)")]
    private static partial Regex CodePattern();
}
