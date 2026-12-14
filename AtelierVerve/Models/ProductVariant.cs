using System.ComponentModel.DataAnnotations;

namespace AtelierVerve.Models;

public class ProductVariant
{
    public int Id { get; set; }
    public int ProductId { get; set; }
    public Product? Product { get; set; }

    [Required, MaxLength(30)]
    public string Size { get; set; } = "M";

    [MaxLength(60)]
    public string Sku { get; set; } = string.Empty;

    [Range(0, 100000)]
    public int StockQuantity { get; set; }

    [ConcurrencyCheck]
    public int Version { get; set; } = 1;
}

public class ProductImage
{
    public int Id { get; set; }
    public int ProductId { get; set; }
    public Product? Product { get; set; }

    [Required, MaxLength(400)]
    public string ImageUrl { get; set; } = string.Empty;

    [MaxLength(160)]
    public string? AltText { get; set; }

    public int SortOrder { get; set; }
}
