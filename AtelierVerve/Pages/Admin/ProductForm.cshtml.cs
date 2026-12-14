using System.ComponentModel.DataAnnotations;
using System.Text.RegularExpressions;
using AtelierVerve.Data;
using AtelierVerve.Models;
using AtelierVerve.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;

namespace AtelierVerve.Pages.Admin;

public class ProductFormModel : PageModel
{
    private readonly ApplicationDbContext _db;
    private readonly IWebHostEnvironment _env;
    private readonly PermissionService _permissions;
    private readonly AuditService _audit;

    public ProductFormModel(ApplicationDbContext db, IWebHostEnvironment env, PermissionService permissions, AuditService audit)
    {
        _db = db;
        _env = env;
        _permissions = permissions;
        _audit = audit;
    }

    [BindProperty]
    public ProductInput Input { get; set; } = new();

    [BindProperty]
    public IFormFile? ImageUpload { get; set; }

    public SelectList CategoryOptions { get; set; } = default!;

    public class ProductInput
    {
        public int Id { get; set; }

        [Required, MaxLength(140)]
        public string Name { get; set; } = string.Empty;

        [MaxLength(160)]
        public string? Slug { get; set; }

        [Required, MaxLength(40)]
        public string Sku { get; set; } = string.Empty;

        [Required]
        [Display(Name = "Category")]
        public int CategoryId { get; set; }

        [Range(0.01, 100000)]
        public decimal Price { get; set; } = 195m;

        [Display(Name = "Compare-At Price")]
        public decimal? CompareAtPrice { get; set; }

        [Range(0, 100000)]
        [Display(Name = "Cost Price (COGS)")]
        public decimal CostPrice { get; set; } = 100m;

        [Range(0, 10000)]
        [Display(Name = "Packaging Cost")]
        public decimal PackagingCost { get; set; } = 4.00m;

        [Range(0, 50)]
        [Display(Name = "Gateway Fee (%)")]
        public decimal PaymentFeePercent { get; set; } = 2.90m;

        [Range(0, 90)]
        [Display(Name = "Target Min Margin (%)")]
        public decimal TargetMinMarginPercent { get; set; } = 20.00m;

        [Range(0, 100000)]
        [Display(Name = "Total Stock Quantity")]
        public int StockQuantity { get; set; } = 15;

        [Display(Name = "Short Summary")]
        public string ShortDescription { get; set; } = string.Empty;

        [Display(Name = "Full Description")]
        public string Description { get; set; } = string.Empty;

        [Display(Name = "Available Sizes (comma separated)")]
        public string AvailableSizes { get; set; } = "XS,S,M,L,XL";

        [Display(Name = "Color Name")]
        public string ColorName { get; set; } = "Obsidian";

        [Display(Name = "Color Hex")]
        public string ColorHex { get; set; } = "#1A1918";

        public string Material { get; set; } = "100% Virgin Wool";

        [Display(Name = "Image URL")]
        public string ImageUrl { get; set; } = "/images/products/placeholder.svg";

        public bool IsFeatured { get; set; }
        public bool IsActive { get; set; } = true;
    }

    public async Task<IActionResult> OnGetAsync(int? id)
    {
        if (!await _permissions.HasPermissionAsync(User, AppPermissions.CatalogCreateEdit))
            return Forbid();

        await LoadCategoriesAsync();

        if (id.HasValue)
        {
            var prod = await _db.Products.Include(p => p.Variants).FirstOrDefaultAsync(p => p.Id == id.Value);
            if (prod is null) return NotFound();

            Input = new ProductInput
            {
                Id = prod.Id,
                Name = prod.Name,
                Slug = prod.Slug,
                Sku = prod.Sku,
                CategoryId = prod.CategoryId,
                Price = prod.Price,
                CompareAtPrice = prod.CompareAtPrice,
                CostPrice = prod.CostPrice,
                PackagingCost = prod.PackagingCost,
                PaymentFeePercent = prod.PaymentFeePercent,
                TargetMinMarginPercent = prod.TargetMinMarginPercent,
                StockQuantity = prod.StockQuantity,
                ShortDescription = prod.ShortDescription,
                Description = prod.Description,
                AvailableSizes = prod.AvailableSizes,
                ColorName = prod.ColorName,
                ColorHex = prod.ColorHex,
                Material = prod.Material,
                ImageUrl = prod.ImageUrl,
                IsFeatured = prod.IsFeatured,
                IsActive = prod.IsActive
            };
        }

        return Page();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        if (!await _permissions.HasPermissionAsync(User, AppPermissions.CatalogCreateEdit))
            return Forbid();

        await LoadCategoriesAsync();
        if (!ModelState.IsValid) return Page();

        var imageUrl = string.IsNullOrWhiteSpace(Input.ImageUrl)
            ? "/images/products/placeholder.svg"
            : Input.ImageUrl.Trim();

        if (ImageUpload is not null && ImageUpload.Length > 0)
        {
            var ext = Path.GetExtension(ImageUpload.FileName).ToLowerInvariant();
            if (ext is ".jpg" or ".jpeg" or ".png" or ".webp" or ".svg")
            {
                var dir = Path.Combine(_env.WebRootPath, "images", "products");
                Directory.CreateDirectory(dir);
                var fileName = $"upload-{Guid.NewGuid():N}{ext}";
                var filePath = Path.Combine(dir, fileName);
                await using var stream = System.IO.File.Create(filePath);
                await ImageUpload.CopyToAsync(stream);
                imageUrl = $"/images/products/{fileName}";
            }
        }

        var slug = string.IsNullOrWhiteSpace(Input.Slug)
            ? Slugify(Input.Name)
            : Slugify(Input.Slug);

        Models.Product entity;
        if (Input.Id == 0)
        {
            entity = new Models.Product
            {
                Name = Input.Name.Trim(),
                Slug = slug,
                Sku = Input.Sku.Trim().ToUpperInvariant(),
                CategoryId = Input.CategoryId,
                Price = Input.Price,
                CompareAtPrice = Input.CompareAtPrice,
                CostPrice = Input.CostPrice,
                PackagingCost = Input.PackagingCost,
                PaymentFeePercent = Input.PaymentFeePercent,
                TargetMinMarginPercent = Input.TargetMinMarginPercent,
                StockQuantity = Input.StockQuantity,
                ShortDescription = Input.ShortDescription.Trim(),
                Description = Input.Description.Trim(),
                AvailableSizes = Input.AvailableSizes.Trim(),
                ColorName = Input.ColorName.Trim(),
                ColorHex = Input.ColorHex.Trim(),
                Material = Input.Material.Trim(),
                ImageUrl = imageUrl,
                IsFeatured = Input.IsFeatured,
                IsActive = Input.IsActive
            };
            SyncVariants(entity, Input.AvailableSizes, Input.StockQuantity);
            _db.Products.Add(entity);
            await _db.SaveChangesAsync();
            await _audit.LogAsync(User, "CreateProduct", "Product", entity.Sku, $"Created {entity.Name} (${entity.Price:N2})");
        }
        else
        {
            entity = await _db.Products.Include(p => p.Variants).FirstOrDefaultAsync(p => p.Id == Input.Id)
                ?? throw new InvalidOperationException("Product not found.");

            entity.Name = Input.Name.Trim();
            entity.Slug = slug;
            entity.Sku = Input.Sku.Trim().ToUpperInvariant();
            entity.CategoryId = Input.CategoryId;
            entity.Price = Input.Price;
            entity.CompareAtPrice = Input.CompareAtPrice;
            entity.CostPrice = Input.CostPrice;
            entity.PackagingCost = Input.PackagingCost;
            entity.PaymentFeePercent = Input.PaymentFeePercent;
            entity.TargetMinMarginPercent = Input.TargetMinMarginPercent;
            entity.StockQuantity = Input.StockQuantity;
            entity.ShortDescription = Input.ShortDescription.Trim();
            entity.Description = Input.Description.Trim();
            entity.AvailableSizes = Input.AvailableSizes.Trim();
            entity.ColorName = Input.ColorName.Trim();
            entity.ColorHex = Input.ColorHex.Trim();
            entity.Material = Input.Material.Trim();
            entity.ImageUrl = imageUrl;
            entity.IsFeatured = Input.IsFeatured;
            entity.IsActive = Input.IsActive;

            SyncVariants(entity, Input.AvailableSizes, Input.StockQuantity);
            await _db.SaveChangesAsync();
            await _audit.LogAsync(User, "EditProduct", "Product", entity.Sku, $"Updated {entity.Name} (${entity.Price:N2}, Stock={entity.StockQuantity})");
        }

        return RedirectToPage("/Admin/Products");
    }

    private static void SyncVariants(Models.Product entity, string rawSizes, int totalStock)
    {
        var sizes = rawSizes.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (sizes.Length == 0) sizes = new[] { "One Size" };

        entity.Variants.RemoveAll(v => !sizes.Contains(v.Size, StringComparer.OrdinalIgnoreCase));

        var baseQty = totalStock / sizes.Length;
        var rem = totalStock % sizes.Length;

        for (var i = 0; i < sizes.Length; i++)
        {
            var qty = baseQty + (i < rem ? 1 : 0);
            var existing = entity.Variants.FirstOrDefault(v => v.Size.Equals(sizes[i], StringComparison.OrdinalIgnoreCase));
            if (existing is null)
            {
                entity.Variants.Add(new ProductVariant
                {
                    Size = sizes[i],
                    Sku = $"{entity.Sku}-{sizes[i].Replace(" ", "").ToUpperInvariant()}",
                    StockQuantity = qty
                });
            }
            else
            {
                existing.StockQuantity = qty;
                existing.Version++;
            }
        }
    }

    private async Task LoadCategoriesAsync()
    {
        var cats = await _db.Categories.OrderBy(c => c.DisplayOrder).ToListAsync();
        CategoryOptions = new SelectList(cats, nameof(Category.Id), nameof(Category.Name));
    }

    private static string Slugify(string value)
    {
        var s = value.ToLowerInvariant().Trim();
        s = Regex.Replace(s, @"[^a-z0-9\s-]", "");
        s = Regex.Replace(s, @"\s+", "-").Trim('-');
        return string.IsNullOrEmpty(s) ? $"item-{Guid.NewGuid():N}"[..12] : s;
    }
}
