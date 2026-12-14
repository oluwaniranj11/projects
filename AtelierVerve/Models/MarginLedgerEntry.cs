using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace AtelierVerve.Models;

public class MarginLedgerEntry
{
    public int Id { get; set; }
    public int OrderId { get; set; }

    [Required, MaxLength(40)]
    public string OrderNumber { get; set; } = string.Empty;

    public int ProductId { get; set; }

    [Required, MaxLength(140)]
    public string ProductName { get; set; } = string.Empty;

    [Required, MaxLength(40)]
    public string Sku { get; set; } = string.Empty;

    public int Quantity { get; set; }

    [Column(TypeName = "decimal(10,2)")]
    public decimal GrossRevenue { get; set; }

    [Column(TypeName = "decimal(10,2)")]
    public decimal PromoDiscountLoss { get; set; }

    [Column(TypeName = "decimal(10,2)")]
    public decimal ShippingSubsidyLoss { get; set; }

    [Column(TypeName = "decimal(10,2)")]
    public decimal GatewayAndPlatformFees { get; set; }

    [Column(TypeName = "decimal(10,2)")]
    public decimal TotalUnitCost { get; set; }

    [Column(TypeName = "decimal(10,2)")]
    public decimal NetProfit { get; set; }

    [Column(TypeName = "decimal(10,2)")]
    public decimal TargetMinProfit { get; set; }

    [Column(TypeName = "decimal(10,2)")]
    public decimal LeakageAmount { get; set; }

    [MaxLength(260)]
    public string DecisionNote { get; set; } = string.Empty;

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
