using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace AtelierVerve.Models;

public class ProductBulkTier
{
    public int Id { get; set; }
    public int ProductId { get; set; }
    public Product? Product { get; set; }

    [Range(2, 100000)]
    public int MinQuantity { get; set; }

    [Column(TypeName = "decimal(10,2)")]
    [Range(0.01, 100000)]
    public decimal UnitPrice { get; set; }
}

public enum InstallmentStatus
{
    Active,
    Completed,
    Cancelled
}

public class InstallmentPlan
{
    public int Id { get; set; }
    public int OrderId { get; set; }
    public Order? Order { get; set; }

    [Required, MaxLength(40)]
    public string OrderNumber { get; set; } = string.Empty;

    public string? UserId { get; set; }

    [Column(TypeName = "decimal(10,2)")]
    public decimal TotalAmount { get; set; }

    [Column(TypeName = "decimal(10,2)")]
    public decimal AmountPaid { get; set; }

    public int TotalInstallments { get; set; } = 3;
    public int InstallmentsPaid { get; set; }
    public InstallmentStatus Status { get; set; } = InstallmentStatus.Active;
    public DateTime NextDueDate { get; set; } = DateTime.UtcNow.AddDays(14);
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public List<InstallmentPayment> Payments { get; set; } = new();
}

public class InstallmentPayment
{
    public int Id { get; set; }
    public int InstallmentPlanId { get; set; }
    public InstallmentPlan? Plan { get; set; }

    public int InstallmentNumber { get; set; }

    [Column(TypeName = "decimal(10,2)")]
    public decimal Amount { get; set; }

    [MaxLength(40)]
    public string PaymentProvider { get; set; } = "DemoCard";

    [MaxLength(160)]
    public string? PaymentReference { get; set; }

    public DateTime PaidAt { get; set; } = DateTime.UtcNow;
}

public class ProductFeedback
{
    public int Id { get; set; }
    public int ProductId { get; set; }
    public Product? Product { get; set; }

    public string? UserId { get; set; }

    [Required, MaxLength(120)]
    public string AuthorName { get; set; } = string.Empty;

    [Range(1, 5)]
    public int Rating { get; set; } = 5;

    [MaxLength(500)]
    public string Comment { get; set; } = string.Empty;

    public bool HasQualityIssue { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
