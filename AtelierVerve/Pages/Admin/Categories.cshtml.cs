using System.ComponentModel.DataAnnotations;
using System.Text.RegularExpressions;
using AtelierVerve.Data;
using AtelierVerve.Models;
using AtelierVerve.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace AtelierVerve.Pages.Admin;

public class CategoriesModel : PageModel
{
    private readonly ApplicationDbContext _db;
    private readonly PermissionService _permissions;
    private readonly AuditService _audit;

    public CategoriesModel(ApplicationDbContext db, PermissionService permissions, AuditService audit)
    {
        _db = db;
        _permissions = permissions;
        _audit = audit;
    }

    public List<Category> Categories { get; set; } = new();
    public bool CanEdit { get; set; }
    public bool CanDelete { get; set; }

    [TempData]
    public string? StatusMessage { get; set; }

    [TempData]
    public string? ErrorMessage { get; set; }

    [BindProperty]
    public CategoryInput Input { get; set; } = new();

    public class CategoryInput
    {
        [Required, MaxLength(80)]
        public string Name { get; set; } = string.Empty;

        [MaxLength(100)]
        public string? Slug { get; set; }

        [MaxLength(260)]
        public string Description { get; set; } = string.Empty;

        public int DisplayOrder { get; set; } = 6;
    }

    public async Task<IActionResult> OnGetAsync()
    {
        var granted = await _permissions.GetGrantedPermissionsAsync(User);
        if (!granted.Contains(AppPermissions.CatalogView))
            return Forbid();

        CanEdit = granted.Contains(AppPermissions.CatalogCreateEdit);
        CanDelete = granted.Contains(AppPermissions.CatalogDelete);

        Categories = await _db.Categories
            .Include(c => c.Products)
            .OrderBy(c => c.DisplayOrder)
            .ToListAsync();

        return Page();
    }

    public async Task<IActionResult> OnPostCreateAsync()
    {
        if (!await _permissions.HasPermissionAsync(User, AppPermissions.CatalogCreateEdit))
            return Forbid();

        if (!ModelState.IsValid)
        {
            Categories = await _db.Categories.Include(c => c.Products).OrderBy(c => c.DisplayOrder).ToListAsync();
            return Page();
        }

        var slug = string.IsNullOrWhiteSpace(Input.Slug) ? Input.Name : Input.Slug;
        slug = Regex.Replace(slug.ToLowerInvariant().Trim(), @"[^a-z0-9\s-]", "");
        slug = Regex.Replace(slug, @"\s+", "-").Trim('-');

        _db.Categories.Add(new Category
        {
            Name = Input.Name.Trim(),
            Slug = slug,
            Description = Input.Description.Trim(),
            DisplayOrder = Input.DisplayOrder
        });
        await _db.SaveChangesAsync();
        await _audit.LogAsync(User, "CreateCategory", "Category", slug, $"Created category {Input.Name}");
        StatusMessage = $"Created category {Input.Name}.";
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostDeleteAsync(int id)
    {
        if (!await _permissions.HasPermissionAsync(User, AppPermissions.CatalogDelete))
            return Forbid();

        var cat = await _db.Categories.Include(c => c.Products).FirstOrDefaultAsync(c => c.Id == id);
        if (cat is null) return RedirectToPage();

        if (cat.Products.Count > 0)
        {
            ErrorMessage = $"Cannot delete '{cat.Name}' because {cat.Products.Count} product(s) belong to it.";
            return RedirectToPage();
        }

        _db.Categories.Remove(cat);
        await _db.SaveChangesAsync();
        await _audit.LogAsync(User, "DeleteCategory", "Category", cat.Slug, $"Deleted category {cat.Name}");
        StatusMessage = $"Deleted category {cat.Name}.";
        return RedirectToPage();
    }
}
