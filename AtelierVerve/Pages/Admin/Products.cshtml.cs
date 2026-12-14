using System.Text;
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
    private readonly AuditService _audit;

    public ProductsModel(ApplicationDbContext db, PermissionService permissions, AuditService audit)
    {
        _db = db;
        _permissions = permissions;
        _audit = audit;
    }

    public List<Models.Product> Products { get; set; } = new();
    public bool CanCreateEdit { get; set; }
    public bool CanDelete { get; set; }

    [TempData]
    public string? StatusMessage { get; set; }

    public async Task<IActionResult> OnGetAsync()
    {
        var granted = await _permissions.GetGrantedPermissionsAsync(User);
        if (!granted.Contains(AppPermissions.CatalogView))
            return Forbid();

        CanCreateEdit = granted.Contains(AppPermissions.CatalogCreateEdit);
        CanDelete = granted.Contains(AppPermissions.CatalogDelete);

        Products = await _db.Products
            .Include(p => p.Category)
            .Include(p => p.Variants)
            .OrderByDescending(p => p.CreatedAt)
            .ToListAsync();

        return Page();
    }

    public async Task<IActionResult> OnPostQuickUpdateAsync(int id, decimal price, int stockQuantity)
    {
        if (!await _permissions.HasPermissionAsync(User, AppPermissions.CatalogCreateEdit))
            return Forbid();

        var prod = await _db.Products.Include(p => p.Variants).FirstOrDefaultAsync(p => p.Id == id);
        if (prod is not null)
        {
            prod.Price = Math.Max(0.01m, price);
            prod.StockQuantity = Math.Max(0, stockQuantity);

            if (prod.Variants.Count > 0)
            {
                var baseQty = prod.StockQuantity / prod.Variants.Count;
                var rem = prod.StockQuantity % prod.Variants.Count;
                for (var i = 0; i < prod.Variants.Count; i++)
                {
                    prod.Variants[i].StockQuantity = baseQty + (i < rem ? 1 : 0);
                    prod.Variants[i].Version++;
                }
            }

            await _db.SaveChangesAsync();
            await _audit.LogAsync(User, "QuickEditProduct", "Product", prod.Sku, $"Price=${prod.Price:N2}, Stock={prod.StockQuantity}");
            StatusMessage = $"Updated {prod.Name} (${prod.Price:N2}, {prod.StockQuantity} units).";
        }
        return RedirectToPage();
    }

    public async Task<IActionResult> OnGetExportCsvAsync()
    {
        if (!await _permissions.HasPermissionAsync(User, AppPermissions.CatalogView))
            return Forbid();

        var products = await _db.Products.Include(p => p.Category).OrderBy(p => p.Sku).ToListAsync();
        var sb = new StringBuilder();
        sb.AppendLine("SKU,Name,Category,Price,StockQuantity,Sizes,Color,Active");
        foreach (var p in products)
        {
            sb.AppendLine($"\"{p.Sku}\",\"{p.Name.Replace("\"", "\"\"")}\",\"{p.Category?.Name}\",{p.Price},{p.StockQuantity},\"{p.AvailableSizes}\",\"{p.ColorName}\",{p.IsActive}");
        }
        return File(Encoding.UTF8.GetBytes(sb.ToString()), "text/csv", "atelier-verve-catalog.csv");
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
            await _audit.LogAsync(User, "ToggleProductActive", "Product", prod.Sku, $"IsActive={prod.IsActive}");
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
            var sku = prod.Sku;
            _db.Products.Remove(prod);
            await _db.SaveChangesAsync();
            await _audit.LogAsync(User, "DeleteProduct", "Product", sku, $"Deleted {prod.Name}");
        }
        return RedirectToPage();
    }
}
