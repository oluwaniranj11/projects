using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace AtelierVerve.Models;

public class Product
{
    public int Id { get; set; }

    [Required, MaxLength(140)]
    public string Name { get; set; } = string.Empty;

    [Required, MaxLength(160)]
    public string Slug { get; set; } = string.Empty;

    [Required, MaxLength(40)]
    public string Sku { get; set; } = string.Empty;

    [MaxLength(260)]
    public string ShortDescription { get; set; } = string.Empty;

    public string Description { get; set; } = string.Empty;

    [Column(TypeName = "decimal(10,2)")]
    [Range(0.01, 100000)]
    public decimal Price { get; set; }

    [Column(TypeName = "decimal(10,2)")]
    public decimal? CompareAtPrice { get; set; }

    public int CategoryId { get; set; }
    public Category? Category { get; set; }

    public int? VendorId { get; set; }
    public VendorProfile? Vendor { get; set; }

    [Required]
    public string ImageUrl { get; set; } = "/images/products/placeholder.png";

    public string? SecondaryImageUrl { get; set; }

    [MaxLength(100)]
    public string AvailableSizes { get; set; } = "XS,S,M,L,XL";

    [MaxLength(60)]
    public string ColorName { get; set; } = "Obsidian";

    [MaxLength(20)]
    public string ColorHex { get; set; } = "#1A1918";

    [MaxLength(140)]
    public string Material { get; set; } = "100% Organic Cotton";

    [Range(0, 100000)]
    public int StockQuantity { get; set; }

    // Unit Economics & Quality Signals (Profit & Voucher Agent)
    [Column(TypeName = "decimal(10,2)")]
    [Range(0, 100000)]
    public decimal CostPrice { get; set; }

    [Column(TypeName = "decimal(10,2)")]
    [Range(0, 10000)]
    public decimal PackagingCost { get; set; } = 4.00m;

    [Column(TypeName = "decimal(5,2)")]
    [Range(0, 50)]
    public decimal PaymentFeePercent { get; set; } = 2.90m;

    [Column(TypeName = "decimal(5,2)")]
    [Range(0, 50)]
    public decimal PlatformCommissionPercent { get; set; } = 0m;

    [Column(TypeName = "decimal(5,2)")]
    [Range(0, 90)]
    public decimal TargetMinMarginPercent { get; set; } = 20.00m;

    [Column(TypeName = "decimal(3,2)")]
    public decimal AverageRating { get; set; } = 4.80m;

    public int RatingCount { get; set; }
    public int UnitsSold { get; set; }
    public int ReturnCount { get; set; }
    public int DefectCount { get; set; }

    public bool IsFeatured { get; set; }
    public bool IsActive { get; set; } = true;
    public int MinOrderQuantity { get; set; } = 1;
    public bool AllowInstallments { get; set; } = true;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public List<ProductVariant> Variants { get; set; } = new();
    public List<ProductImage> Images { get; set; } = new();
    public List<ProductBulkTier> BulkTiers { get; set; } = new();
    public List<ProductFeedback> Feedbacks { get; set; } = new();

    public decimal GetEffectiveUnitPrice(int quantity)
    {
        if (BulkTiers.Count == 0) return Price;
        var matched = BulkTiers
            .Where(t => quantity >= t.MinQuantity)
            .OrderByDescending(t => t.MinQuantity)
            .FirstOrDefault();
        return matched?.UnitPrice ?? Price;
    }

    public List<string> GetSizeList() =>
        Variants.Count > 0
            ? Variants.Select(v => v.Size).ToList()
            : AvailableSizes.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();

    public int GetStockForSize(string? size)
    {
        if (Variants.Count == 0) return StockQuantity;
        if (string.IsNullOrWhiteSpace(size)) return Variants.Sum(v => v.StockQuantity);
        var match = Variants.FirstOrDefault(v => v.Size.Equals(size.Trim(), StringComparison.OrdinalIgnoreCase));
        return match?.StockQuantity ?? 0;
    }

    public void SyncTotalStock()
    {
        if (Variants.Count > 0)
        {
            StockQuantity = Variants.Sum(v => v.StockQuantity);
            AvailableSizes = string.Join(",", Variants.Select(v => v.Size));
        }
    }
}
