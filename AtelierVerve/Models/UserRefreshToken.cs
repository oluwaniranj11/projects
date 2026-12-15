using System.ComponentModel.DataAnnotations;

namespace AtelierVerve.Models;

public class UserRefreshToken
{
    public int Id { get; set; }

    [Required]
    public string UserId { get; set; } = string.Empty;
    public ApplicationUser? User { get; set; }

    [Required, MaxLength(128)]
    public string TokenHash { get; set; } = string.Empty;

    [MaxLength(120)]
    public string DeviceName { get; set; } = "API Client";

    [MaxLength(64)]
    public string IpAddress { get; set; } = string.Empty;

    public DateTime IssuedAt { get; set; } = DateTime.UtcNow;
    public DateTime ExpiresAt { get; set; }
    public DateTime? RevokedAt { get; set; }

    public bool IsActive => RevokedAt is null && ExpiresAt > DateTime.UtcNow;
}
