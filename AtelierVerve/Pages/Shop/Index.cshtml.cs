using AtelierVerve.Data;
using AtelierVerve.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace AtelierVerve.Pages.Shop;

public class IndexModel : PageModel
{
    private readonly ApplicationDbContext _db;

    public IndexModel(ApplicationDbContext db)
    {
        _db = db;
    }

    [BindProperty(SupportsGet = true)]
    public string? Category { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? Q { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? Sort { get; set; } = "featured";

    [BindProperty(SupportsGet = true)]
    public decimal? MaxPrice { get; set; }

    [BindProperty(SupportsGet = true)]
    public bool InStockOnly { get; set; }

    public List<Category> Categories { get; set; } = new();
    public List<Models.Product> Products { get; set; } = new();
    public Category? ActiveCategory { get; set; }

    public async Task OnGetAsync()
    {
        Categories = await _db.Categories.OrderBy(c => c.DisplayOrder).ToListAsync();

        var query = _db.Products
            .Include(p => p.Category)
            .Include(p => p.Variants)
            .Where(p => p.IsActive);

        if (!string.IsNullOrWhiteSpace(Category))
        {
            var slug = Category.Trim().ToLower();
            ActiveCategory = Categories.FirstOrDefault(c => c.Slug == slug);
            if (ActiveCategory is not null)
            {
                query = query.Where(p => p.CategoryId == ActiveCategory.Id);
            }
        }

        if (!string.IsNullOrWhiteSpace(Q))
        {
            var term = Q.Trim().ToLower();
            query = query.Where(p =>
                p.Name.ToLower().Contains(term) ||
                p.ShortDescription.ToLower().Contains(term) ||
                p.Material.ToLower().Contains(term) ||
                p.ColorName.ToLower().Contains(term));
        }

        if (MaxPrice.HasValue && MaxPrice.Value > 0)
        {
            query = query.Where(p => (double)p.Price <= (double)MaxPrice.Value);
        }

        if (InStockOnly)
        {
            query = query.Where(p => p.StockQuantity > 0);
        }

        var list = await query.ToListAsync();

        Products = Sort switch
        {
            "price_asc" => list.OrderBy(p => p.Price).ToList(),
            "price_desc" => list.OrderByDescending(p => p.Price).ToList(),
            "newest" => list.OrderByDescending(p => p.CreatedAt).ToList(),
            _ => list.OrderByDescending(p => p.IsFeatured).ThenBy(p => p.Name).ToList()
        };
    }
}
