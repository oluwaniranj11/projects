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

    public async Task<IActionResult> OnGetAsync(string slug)
    {
        var product = await _db.Products
            .Include(p => p.Category)
            .FirstOrDefaultAsync(p => p.Slug == slug && p.IsActive);

        if (product is null)
            return NotFound();

        Item = product;
        Related = await _db.Products
            .Include(p => p.Category)
            .Where(p => p.IsActive && p.Id != product.Id && p.CategoryId == product.CategoryId)
            .Take(4)
            .ToListAsync();

        if (Related.Count < 4)
        {
            var existingIds = Related.Select(r => r.Id).Append(product.Id).ToList();
            var more = await _db.Products
                .Include(p => p.Category)
                .Where(p => p.IsActive && !existingIds.Contains(p.Id))
                .Take(4 - Related.Count)
                .ToListAsync();
            Related.AddRange(more);
        }

        return Page();
    }
}
