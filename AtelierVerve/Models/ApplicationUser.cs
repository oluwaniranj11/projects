using Microsoft.AspNetCore.Identity;

namespace AtelierVerve.Models;

public class ApplicationUser : IdentityUser
{
    public string FullName { get; set; } = string.Empty;
    public string? DefaultShippingAddress { get; set; }
    public string? City { get; set; }
    public string? PostalCode { get; set; }
    public string? Country { get; set; }
    public string? EmailOtpCode { get; set; }
    public DateTime? EmailOtpExpiresAt { get; set; }
    public int EmailOtpAttempts { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public ICollection<Order> Orders { get; set; } = new List<Order>();
}
