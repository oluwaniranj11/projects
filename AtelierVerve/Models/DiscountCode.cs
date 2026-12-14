using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace AtelierVerve.Models;

public enum DiscountType
{
    Percentage,
    FixedAmount,
    FreeShipping
}

public class DiscountCode
{
    public int Id { get; set; }

    [Required, MaxLength(40)]
    public string Code { get; set; } = string.Empty;

    [MaxLength(180)]
    public string Description { get; set; } = string.Empty;

    public DiscountType Type { get; set; } = DiscountType.Percentage;

    [Column(TypeName = "decimal(10,2)")]
    [Range(0, 100000)]
    public decimal Value { get; set; }

    [Column(TypeName = "decimal(10,2)")]
    public decimal MinOrderAmount { get; set; }

    public int? MaxUses { get; set; }
    public int TimesUsed { get; set; }
    public DateTime? ExpiresAt { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
