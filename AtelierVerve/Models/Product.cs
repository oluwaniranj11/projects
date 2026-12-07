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

    public bool IsFeatured { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public List<string> GetSizeList() =>
        AvailableSizes.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToList();
}
