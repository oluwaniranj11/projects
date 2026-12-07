using AtelierVerve.Data;
using AtelierVerve.Models;
using AtelierVerve.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace AtelierVerve.Pages.Admin;

public class ProductsModel : PageModel
{
    private readonly ApplicationDbContext _db;
    private readonly PermissionService _permissions;

    public ProductsModel(ApplicationDbContext db, PermissionService permissions)
    {
        _db = db;
        _permissions = permissions;
    }

    public List<Models.Product> Products { get; set; } = new();
    public bool CanCreateEdit { get; set; }
    public bool CanDelete { get; set; }

    public async Task<IActionResult> OnGetAsync()
    {
        var granted = await _permissions.GetGrantedPermissionsAsync(User);
        if (!granted.Contains(AppPermissions.CatalogView))
            return Forbid();

        CanCreateEdit = granted.Contains(AppPermissions.CatalogCreateEdit);
        CanDelete = granted.Contains(AppPermissions.CatalogDelete);

        Products = await _db.Products
            .Include(p => p.Category)
            .OrderByDescending(p => p.CreatedAt)
            .ToListAsync();

        return Page();
    }

    public async Task<IActionResult> OnPostToggleActiveAsync(int id)
    {
        if (!await _permissions.HasPermissionAsync(User, AppPermissions.CatalogCreateEdit))
            return Forbid();

        var prod = await _db.Products.FindAsync(id);
        if (prod is not null)
        {
            prod.IsActive = !prod.IsActive;
            await _db.SaveChangesAsync();
        }
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostDeleteAsync(int id)
    {
        if (!await _permissions.HasPermissionAsync(User, AppPermissions.CatalogDelete))
            return Forbid();

        var prod = await _db.Products.FindAsync(id);
        if (prod is not null)
        {
            _db.Products.Remove(prod);
            await _db.SaveChangesAsync();
        }
        return RedirectToPage();
    }
}
