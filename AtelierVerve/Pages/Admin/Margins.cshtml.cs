using AtelierVerve.Data;
using AtelierVerve.Models;
using AtelierVerve.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace AtelierVerve.Pages.Admin;

public class MarginsModel : PageModel
{
    private readonly ApplicationDbContext _db;
    private readonly PermissionService _permissions;
    private readonly MarginIntelligenceService _margins;
    private readonly AuditService _audit;

    public MarginsModel(
        ApplicationDbContext db,
        PermissionService permissions,
        MarginIntelligenceService margins,
        AuditService audit)
    {
        _db = db;
        _permissions = permissions;
        _margins = margins;
        _audit = audit;
    }

    public decimal TotalNetProfit { get; set; }
    public decimal TotalPromoLeakage { get; set; }
    public decimal TotalShippingSubsidy { get; set; }
    public decimal TotalLeakageBelowTarget { get; set; }
    public int QualityFlagCount { get; set; }
    public List<ProductMarginAnalysis> ProductAnalyses { get; set; } = new();
    public List<MarginLedgerEntry> RecentLedger { get; set; } = new();

    [TempData]
    public string? StatusMessage { get; set; }

    public async Task<IActionResult> OnGetAsync()
    {
        if (!await _permissions.HasPermissionAsync(User, AppPermissions.MarginsView))
            return Forbid();

        var products = await _db.Products
            .Include(p => p.Category)
            .Where(p => p.IsActive)
            .OrderBy(p => p.Name)
            .ToListAsync();

        ProductAnalyses = products.Select(p => _margins.AnalyzeProduct(p)).ToList();
        QualityFlagCount = ProductAnalyses.Count(a => a.AdvisorStatus == "HoldQualityAudit");

        RecentLedger = await _db.MarginLedgerEntries
            .OrderByDescending(m => m.CreatedAt)
            .Take(50)
            .ToListAsync();

        TotalNetProfit = RecentLedger.Sum(m => m.NetProfit);
        TotalPromoLeakage = RecentLedger.Sum(m => m.PromoDiscountLoss);
        TotalShippingSubsidy = RecentLedger.Sum(m => m.ShippingSubsidyLoss);
        TotalLeakageBelowTarget = RecentLedger.Sum(m => m.LeakageAmount);

        return Page();
    }

    public async Task<IActionResult> OnPostLogReturnOrDefectAsync(int productId, bool isDefect)
    {
        if (!await _permissions.HasPermissionAsync(User, AppPermissions.CatalogCreateEdit))
            return Forbid();

        var product = await _db.Products.FindAsync(productId);
        if (product is not null)
        {
            product.ReturnCount++;
            if (isDefect) product.DefectCount++;
            if (product.UnitsSold == 0) product.UnitsSold = 1;
            await _db.SaveChangesAsync();
            await _audit.LogAsync(User, "LogQualityReturn", "Product", product.Sku, $"ReturnCount={product.ReturnCount}, DefectCount={product.DefectCount}");
            StatusMessage = $"Logged {(isDefect ? "defect return" : "return")} for {product.Name}. Advisor recalculated safe promo threshold.";
        }
        return RedirectToPage();
    }
}
