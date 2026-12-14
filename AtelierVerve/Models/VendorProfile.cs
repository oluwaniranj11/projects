using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace AtelierVerve.Models;

public enum VendorType
{
    RetailVendor,
    Manufacturer,
    Distributor,
    FieldAgent
}

public enum VendorVerificationStatus
{
    PendingReview,
    Approved,
    Rejected,
    Suspended
}

public enum EscrowStatus
{
    HeldInEscrow,
    Released,
    Disputed
}

public class VendorProfile
{
    public int Id { get; set; }

    [Required]
    public string UserId { get; set; } = string.Empty;
    public ApplicationUser? User { get; set; }

    [Required, MaxLength(140)]
    public string BusinessName { get; set; } = string.Empty;

    [Required, MaxLength(160)]
    public string Slug { get; set; } = string.Empty;

    public VendorType VendorType { get; set; } = VendorType.RetailVendor;

    [Required, MaxLength(80)]
    public string RegistrationNumber { get; set; } = string.Empty;

    [MaxLength(60)]
    public string? TaxId { get; set; }

    [Required, MaxLength(40)]
    public string ContactPhone { get; set; } = string.Empty;

    [Required, MaxLength(100)]
    public string WarehouseCity { get; set; } = string.Empty;

    [Required, MaxLength(80)]
    public string WarehouseCountry { get; set; } = string.Empty;

    [Required, MaxLength(100)]
    public string BankName { get; set; } = string.Empty;

    [Required, MaxLength(140)]
    public string BankAccountName { get; set; } = string.Empty;

    [Required, MaxLength(10)]
    public string BankAccountLast4 { get; set; } = string.Empty;

    [MaxLength(300)]
    public string? KybDocumentPath { get; set; }

    [MaxLength(160)]
    public string? KybDocumentOriginalName { get; set; }

    [Column(TypeName = "decimal(5,2)")]
    public decimal CommissionRatePercent { get; set; } = 8.00m;

    public VendorVerificationStatus Status { get; set; } = VendorVerificationStatus.PendingReview;

    [MaxLength(400)]
    public string? ReviewNotes { get; set; }

    [MaxLength(180)]
    public string? ReviewedByEmail { get; set; }

    public DateTime? ReviewedAt { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public ICollection<Product> Products { get; set; } = new List<Product>();
    public ICollection<VendorOrder> SubOrders { get; set; } = new List<VendorOrder>();
}

public class VendorOrder
{
    public int Id { get; set; }
    public int OrderId { get; set; }
    public Order? Order { get; set; }

    [Required, MaxLength(40)]
    public string OrderNumber { get; set; } = string.Empty;

    public int VendorId { get; set; }
    public VendorProfile? Vendor { get; set; }

    [Column(TypeName = "decimal(10,2)")]
    public decimal GrossAmount { get; set; }

    [Column(TypeName = "decimal(10,2)")]
    public decimal PlatformCommission { get; set; }

    [Column(TypeName = "decimal(10,2)")]
    public decimal NetVendorPayout { get; set; }

    public OrderStatus FulfillmentStatus { get; set; } = OrderStatus.Paid;
    public EscrowStatus EscrowStatus { get; set; } = EscrowStatus.HeldInEscrow;

    [MaxLength(80)]
    public string? CarrierName { get; set; }

    [MaxLength(120)]
    public string? TrackingNumber { get; set; }

    public DateTime? DeliveredAt { get; set; }
    public DateTime? ReleasedAt { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
