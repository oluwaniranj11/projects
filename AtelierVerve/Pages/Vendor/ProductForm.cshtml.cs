using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using System.Text.RegularExpressions;
using AtelierVerve.Data;
using AtelierVerve.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;

namespace AtelierVerve.Pages.Vendor;

public class ProductFormModel : PageModel
{
    private readonly ApplicationDbContext _db;
    private readonly IWebHostEnvironment _env;

    public ProductFormModel(ApplicationDbContext db, IWebHostEnvironment env)
    {
        _db = db;
        _env = env;
    }

    [BindProperty]
    public VendorProductInput Input { get; set; } = new();

    [BindProperty]
    public IFormFile? ImageUpload { get; set; }

    public SelectList CategoryOptions { get; set; } = default!;

    public class VendorProductInput
    {
        public int Id { get; set; }

        [Required, MaxLength(140)]
        public string Name { get; set; } = string.Empty;

        [Required, MaxLength(40)]
        public string Sku { get; set; } = string.Empty;

        [Required]
        public int CategoryId { get; set; }

        [Range(0.01, 100000)]
        public decimal Price { get; set; } = 150m;

        [Range(0, 100000)]
        public decimal CostPrice { get; set; } = 75m;

        [Range(0, 90)]
        public decimal TargetMinMarginPercent { get; set; } = 20m;

        [Range(0, 100000)]
        public int StockQuantity { get; set; } = 20;

        public string AvailableSizes { get; set; } = "S,M,L,XL";
        public string ColorName { get; set; } = "Obsidian";
        public string ColorHex { get; set; } = "#1A1918";
        public string Material { get; set; } = "100% Organic Cotton";
        public string ShortDescription { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
        public string ImageUrl { get; set; } = "/images/products/placeholder.svg";
    }

    public async Task<IActionResult> OnGetAsync(int? id)
    {
        var vendor = await GetApprovedVendorAsync();
        if (vendor is null) return Forbid();

        await LoadCategoriesAsync();

        if (id.HasValue)
        {
            var prod = await _db.Products.FirstOrDefaultAsync(p => p.Id == id.Value && p.VendorId == vendor.Id);
            if (prod is null) return Forbid();

            Input = new VendorProductInput
            {
                Id = prod.Id,
                Name = prod.Name,
                Sku = prod.Sku,
                CategoryId = prod.CategoryId,
                Price = prod.Price,
                CostPrice = prod.CostPrice,
                TargetMinMarginPercent = prod.TargetMinMarginPercent,
                StockQuantity = prod.StockQuantity,
                AvailableSizes = prod.AvailableSizes,
                ColorName = prod.ColorName,
                ColorHex = prod.ColorHex,
                Material = prod.Material,
                ShortDescription = prod.ShortDescription,
                Description = prod.Description,
                ImageUrl = prod.ImageUrl
            };
        }

        return Page();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        var vendor = await GetApprovedVendorAsync();
        if (vendor is null) return Forbid();

        await LoadCategoriesAsync();
        if (!ModelState.IsValid) return Page();

        var imageUrl = string.IsNullOrWhiteSpace(Input.ImageUrl) ? "/images/products/placeholder.svg" : Input.ImageUrl.Trim();
        if (ImageUpload is not null && ImageUpload.Length > 0)
        {
            var ext = Path.GetExtension(ImageUpload.FileName).ToLowerInvariant();
            if (ext is ".jpg" or ".jpeg" or ".png" or ".webp" or ".svg")
            {
                var dir = Path.Combine(_env.WebRootPath, "images", "products");
                Directory.CreateDirectory(dir);
                var fileName = $"vendor-{vendor.Id}-{Guid.NewGuid():N}{ext}";
                await using var stream = System.IO.File.Create(Path.Combine(dir, fileName));
                await ImageUpload.CopyToAsync(stream);
                imageUrl = $"/images/products/{fileName}";
            }
        }

        var slug = Regex.Replace(Input.Name.ToLowerInvariant().Trim(), @"[^a-z0-9\s-]", "");
        slug = Regex.Replace(slug, @"\s+", "-").Trim('-');
        if (string.IsNullOrEmpty(slug)) slug = $"piece-{Guid.NewGuid():N}"[..12];

        Models.Product entity;
        if (Input.Id == 0)
        {
            if (await _db.Products.AnyAsync(p => p.Slug == slug))
                slug = $"{slug}-{Random.Shared.Next(100, 999)}";

            entity = new Models.Product
            {
                VendorId = vendor.Id,
                PlatformCommissionPercent = vendor.CommissionRatePercent,
                Name = Input.Name.Trim(),
                Slug = slug,
                Sku = Input.Sku.Trim().ToUpperInvariant(),
                CategoryId = Input.CategoryId,
                Price = Input.Price,
                CostPrice = Input.CostPrice,
                TargetMinMarginPercent = Input.TargetMinMarginPercent,
                StockQuantity = Input.StockQuantity,
                AvailableSizes = Input.AvailableSizes.Trim(),
                ColorName = Input.ColorName.Trim(),
                ColorHex = Input.ColorHex.Trim(),
                Material = Input.Material.Trim(),
                ShortDescription = Input.ShortDescription.Trim(),
                Description = Input.Description.Trim(),
                ImageUrl = imageUrl,
                IsActive = true
            };
            SyncVariants(entity, Input.AvailableSizes, Input.StockQuantity);
            _db.Products.Add(entity);
        }
        else
        {
            entity = await _db.Products.Include(p => p.Variants).FirstOrDefaultAsync(p => p.Id == Input.Id && p.VendorId == vendor.Id)
                ?? throw new UnauthorizedAccessException("Cannot edit product outside your vendor account.");

            entity.Name = Input.Name.Trim();
            entity.Sku = Input.Sku.Trim().ToUpperInvariant();
            entity.CategoryId = Input.CategoryId;
            entity.Price = Input.Price;
            entity.CostPrice = Input.CostPrice;
            entity.TargetMinMarginPercent = Input.TargetMinMarginPercent;
            entity.StockQuantity = Input.StockQuantity;
            entity.AvailableSizes = Input.AvailableSizes.Trim();
            entity.ColorName = Input.ColorName.Trim();
            entity.ColorHex = Input.ColorHex.Trim();
            entity.Material = Input.Material.Trim();
            entity.ShortDescription = Input.ShortDescription.Trim();
            entity.Description = Input.Description.Trim();
            entity.ImageUrl = imageUrl;
            SyncVariants(entity, Input.AvailableSizes, Input.StockQuantity);
        }

        await _db.SaveChangesAsync();
        return RedirectToPage("/Vendor/Index");
    }

    private async Task<VendorProfile?> GetApprovedVendorAsync()
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        return await _db.VendorProfiles.FirstOrDefaultAsync(v => v.UserId == userId && v.Status == VendorVerificationStatus.Approved);
    }

    private async Task LoadCategoriesAsync()
    {
        var cats = await _db.Categories.OrderBy(c => c.DisplayOrder).ToListAsync();
        CategoryOptions = new SelectList(cats, nameof(Category.Id), nameof(Category.Name));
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
}
