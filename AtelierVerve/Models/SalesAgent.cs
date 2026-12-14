using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace AtelierVerve.Models;

public enum AgentVerificationStatus
{
    PendingReview,
    Approved,
    Suspended
}

public enum CommissionStatus
{
    HeldUntilDelivery,
    AvailableForPayout,
    PaidOut
}

public class AgentProfile
{
    public int Id { get; set; }

    [Required]
    public string UserId { get; set; } = string.Empty;
    public ApplicationUser? User { get; set; }

    [Required, MaxLength(40)]
    public string AgentCode { get; set; } = string.Empty;

    [Required, MaxLength(120)]
    public string FullName { get; set; } = string.Empty;

    [Required, MaxLength(40)]
    public string PhoneNumber { get; set; } = string.Empty;

    [Required, MaxLength(100)]
    public string City { get; set; } = string.Empty;

    [Required, MaxLength(80)]
    public string Country { get; set; } = string.Empty;

    [Required, MaxLength(100)]
    public string BankName { get; set; } = string.Empty;

    [Required, MaxLength(140)]
    public string BankAccountName { get; set; } = string.Empty;

    [Required, MaxLength(10)]
    public string BankAccountLast4 { get; set; } = string.Empty;

    [MaxLength(300)]
    public string? IdDocumentPath { get; set; }

    [MaxLength(160)]
    public string? IdDocumentOriginalName { get; set; }

    [Column(TypeName = "decimal(5,2)")]
    public decimal CommissionRatePercent { get; set; } = 5.00m;

    public AgentVerificationStatus Status { get; set; } = AgentVerificationStatus.PendingReview;
    public int TotalClicks { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public List<AgentCommissionOrder> CommissionOrders { get; set; } = new();
}

public class AgentCommissionOrder
{
    public int Id { get; set; }
    public int AgentId { get; set; }
    public AgentProfile? Agent { get; set; }

    public int OrderId { get; set; }

    [Required, MaxLength(40)]
    public string OrderNumber { get; set; } = string.Empty;

    [Required, MaxLength(140)]
    public string ClientName { get; set; } = string.Empty;

    [Required, MaxLength(180)]
    public string ClientEmail { get; set; } = string.Empty;

    [Column(TypeName = "decimal(10,2)")]
    public decimal OrderTotal { get; set; }

    [Column(TypeName = "decimal(10,2)")]
    public decimal CommissionAmount { get; set; }

    public CommissionStatus Status { get; set; } = CommissionStatus.HeldUntilDelivery;
    public bool IsSafeMarginVerified { get; set; } = true;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public class SystemSetting
{
    public int Id { get; set; }

    [Required, MaxLength(100)]
    public string Key { get; set; } = string.Empty;

    [MaxLength(1000)]
    public string Value { get; set; } = string.Empty;

    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}
