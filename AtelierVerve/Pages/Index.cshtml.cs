using AtelierVerve.Data;
using AtelierVerve.Models;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace AtelierVerve.Pages;

public class IndexModel : PageModel
{
    private readonly ApplicationDbContext _db;

    public IndexModel(ApplicationDbContext db)
    {
        _db = db;
    }

    public List<Category> Categories { get; set; } = new();
    public List<Models.Product> FeaturedProducts { get; set; } = new();

    public async Task OnGetAsync()
    {
        Categories = await _db.Categories
            .OrderBy(c => c.DisplayOrder)
            .ToListAsync();

        FeaturedProducts = await _db.Products
            .Include(p => p.Category)
            .Include(p => p.Variants)
            .Where(p => p.IsActive && p.IsFeatured)
            .OrderByDescending(p => p.CreatedAt)
            .Take(8)
            .ToListAsync();
    }
}
