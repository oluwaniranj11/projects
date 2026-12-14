using System.Security.Claims;
using AtelierVerve.Data;
using AtelierVerve.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace AtelierVerve.Pages.Product;

public class DetailModel : PageModel
{
    private readonly ApplicationDbContext _db;

    public DetailModel(ApplicationDbContext db)
    {
        _db = db;
    }

    public Models.Product Item { get; set; } = default!;
    public List<Models.Product> Related { get; set; } = new();
    public bool IsWishlisted { get; set; }
    public Dictionary<string, int> SizeStocks { get; set; } = new();

    [TempData]
    public string? FeedbackMessage { get; set; }

    public async Task<IActionResult> OnGetAsync(string slug)
    {
        var product = await _db.Products
            .Include(p => p.Category)
            .Include(p => p.Vendor)
            .Include(p => p.Variants)
            .Include(p => p.BulkTiers.OrderBy(t => t.MinQuantity))
            .Include(p => p.Feedbacks.OrderByDescending(f => f.CreatedAt))
            .Include(p => p.Images.OrderBy(i => i.SortOrder))
            .FirstOrDefaultAsync(p => p.Slug == slug && p.IsActive);

        if (product is null)
            return NotFound();

        Item = product;

        foreach (var size in product.GetSizeList())
        {
            SizeStocks[size] = product.GetStockForSize(size);
        }

        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!string.IsNullOrEmpty(userId))
        {
            IsWishlisted = await _db.WishlistItems.AnyAsync(w => w.UserId == userId && w.ProductId == product.Id);
        }

        Related = await _db.Products
            .Include(p => p.Category)
            .Include(p => p.Variants)
            .Where(p => p.IsActive && p.Id != product.Id && p.CategoryId == product.CategoryId)
            .Take(4)
            .ToListAsync();

        if (Related.Count < 4)
        {
            var existingIds = Related.Select(r => r.Id).Append(product.Id).ToList();
            var more = await _db.Products
                .Include(p => p.Category)
                .Include(p => p.Variants)
                .Where(p => p.IsActive && !existingIds.Contains(p.Id))
                .Take(4 - Related.Count)
                .ToListAsync();
            Related.AddRange(more);
        }

        return Page();
    }

    public async Task<IActionResult> OnPostSubmitFeedbackAsync(string slug, int rating, string comment, bool hasQualityIssue)
    {
        var product = await _db.Products.Include(p => p.Feedbacks).FirstOrDefaultAsync(p => p.Slug == slug && p.IsActive);
        if (product is null) return NotFound();

        var author = User.Identity?.IsAuthenticated == true
            ? (User.Identity.Name ?? "Verified Client")
            : "Guest Client";

        var clampedRating = Math.Clamp(rating, 1, 5);
        var fb = new ProductFeedback
        {
            ProductId = product.Id,
            UserId = User.FindFirstValue(ClaimTypes.NameIdentifier),
            AuthorName = author,
            Rating = clampedRating,
            Comment = string.IsNullOrWhiteSpace(comment) ? "Rated this piece." : comment.Trim(),
            HasQualityIssue = hasQualityIssue
        };
        _db.ProductFeedbacks.Add(fb);

        var totalRatings = product.Feedbacks.Sum(f => f.Rating) + clampedRating;
        var count = product.Feedbacks.Count + 1;
        product.AverageRating = Math.Round((decimal)totalRatings / count, 2);
        product.RatingCount = count;
        if (hasQualityIssue) product.DefectCount++;

        await _db.SaveChangesAsync();
        FeedbackMessage = "Thank you for your feedback—it helps shoppers and updates our quality monitor.";
        return RedirectToPage(new { slug });
    }
}
