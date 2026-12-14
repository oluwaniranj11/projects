using System.Security.Claims;
using AtelierVerve.Data;
using AtelierVerve.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace AtelierVerve.Pages.Wishlist;

[Authorize]
public class IndexModel : PageModel
{
    private readonly ApplicationDbContext _db;

    public IndexModel(ApplicationDbContext db)
    {
        _db = db;
    }

    public List<Models.Product> SavedProducts { get; set; } = new();

    public async Task OnGetAsync()
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        SavedProducts = await _db.WishlistItems
            .Include(w => w.Product)
            .ThenInclude(p => p!.Category)
            .Include(w => w.Product)
            .ThenInclude(p => p!.Variants)
            .Where(w => w.UserId == userId && w.Product != null && w.Product.IsActive)
            .OrderByDescending(w => w.CreatedAt)
            .Select(w => w.Product!)
            .ToListAsync();
    }

    public async Task<IActionResult> OnPostRemoveAsync(int productId)
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        var item = await _db.WishlistItems.FirstOrDefaultAsync(w => w.UserId == userId && w.ProductId == productId);
        if (item is not null)
        {
            _db.WishlistItems.Remove(item);
            await _db.SaveChangesAsync();
        }
        return RedirectToPage();
    }
}
