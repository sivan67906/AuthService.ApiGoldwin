using Microsoft.AspNetCore.Identity;

namespace AuthService.Domain.Entities;

public class ApplicationUser : IdentityUser<Guid>
{
    public string? FirstName { get; set; }
    public string? LastName { get; set; }
    public bool IsActive { get; set; } = true;
    
    /// <summary>
    /// Indicates whether authenticator app 2FA is enabled (vs email-based 2FA)
    /// </summary>
    public bool AuthenticatorEnabled { get; set; }
    
    /// <summary>
    /// Secret key for TOTP authenticator app (encrypted/encoded)
    /// </summary>
    public string? AuthenticatorSecretKey { get; set; }

    public ICollection<UserAddress> Addresses { get; set; } = new List<UserAddress>();
    public ICollection<UserRefreshToken> RefreshTokens { get; set; } = new List<UserRefreshToken>();
}
