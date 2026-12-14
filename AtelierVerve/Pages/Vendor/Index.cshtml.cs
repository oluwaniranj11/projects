using System.Security.Claims;
using AtelierVerve.Data;
using AtelierVerve.Models;
using AtelierVerve.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace AtelierVerve.Pages.Vendor;

public class IndexModel : PageModel
{
    private readonly ApplicationDbContext _db;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly MarginIntelligenceService _margins;

    public IndexModel(ApplicationDbContext db, UserManager<ApplicationUser> userManager, MarginIntelligenceService margins)
    {
        _db = db;
        _userManager = userManager;
        _margins = margins;
    }

    public VendorProfile? Vendor { get; set; }
    public bool IsTwoFactorEnabled { get; set; }
    public decimal HeldEscrow { get; set; }
    public decimal ReleasedPayouts { get; set; }
    public List<(Models.Product Product, ProductMarginAnalysis Margin)> MyProducts { get; set; } = new();
    public List<VendorOrder> MySubOrders { get; set; } = new();

    [TempData]
    public string? StatusMessage { get; set; }

    public async Task<IActionResult> OnGetAsync()
    {
        var user = await _userManager.GetUserAsync(User);
        if (user is null) return Challenge();

        IsTwoFactorEnabled = await _userManager.GetTwoFactorEnabledAsync(user);
        Vendor = await _db.VendorProfiles.FirstOrDefaultAsync(v => v.UserId == user.Id);

        if (Vendor is null)
            return Page();

        var prods = await _db.Products
            .Include(p => p.Category)
            .Include(p => p.Variants)
            .Where(p => p.VendorId == Vendor.Id)
            .OrderByDescending(p => p.CreatedAt)
            .ToListAsync();

        MyProducts = prods.Select(p => (p, _margins.AnalyzeProduct(p))).ToList();

        MySubOrders = await _db.VendorOrders
            .Where(vo => vo.VendorId == Vendor.Id)
            .OrderByDescending(vo => vo.CreatedAt)
            .ToListAsync();

        HeldEscrow = MySubOrders.Where(vo => vo.EscrowStatus == EscrowStatus.HeldInEscrow).Sum(vo => vo.NetVendorPayout);
        ReleasedPayouts = MySubOrders.Where(vo => vo.EscrowStatus == EscrowStatus.Released).Sum(vo => vo.NetVendorPayout);

        return Page();
    }

    public async Task<IActionResult> OnPostFulfillSubOrderAsync(int subOrderId, OrderStatus status, string? trackingNumber, string? carrierName)
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        var vendor = await _db.VendorProfiles.FirstOrDefaultAsync(v => v.UserId == userId);
        if (vendor is null || vendor.Status != VendorVerificationStatus.Approved)
            return Forbid();

        // Strict Tenant Isolation: must match VendorId == vendor.Id
        var sub = await _db.VendorOrders.FirstOrDefaultAsync(vo => vo.Id == subOrderId && vo.VendorId == vendor.Id);
        if (sub is null) return NotFound();

        if (status is OrderStatus.Processing or OrderStatus.Shipped or OrderStatus.Delivered)
        {
            sub.FulfillmentStatus = status;
            if (!string.IsNullOrWhiteSpace(trackingNumber)) sub.TrackingNumber = trackingNumber.Trim();
            if (!string.IsNullOrWhiteSpace(carrierName)) sub.CarrierName = carrierName.Trim();
            if (status == OrderStatus.Delivered && sub.DeliveredAt is null) sub.DeliveredAt = DateTime.UtcNow;
            await _db.SaveChangesAsync();
            StatusMessage = $"Updated sub-order {sub.OrderNumber} to {status}.";
        }
        return RedirectToPage();
    }
}
