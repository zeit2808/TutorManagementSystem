using System.ComponentModel.DataAnnotations;

namespace TutorManagement.Modules.IdentityAccess.Contracts.Authentication;

public sealed class LoginRequest
{
    /// <summary>The username, or the account's email (accounts created with Google have no username).</summary>
    [Required]
    [StringLength(254, MinimumLength = 3)]
    public string Username { get; set; } = string.Empty;

    [Required]
    [StringLength(128, MinimumLength = 8)]
    public string Password { get; set; } = string.Empty;
}
