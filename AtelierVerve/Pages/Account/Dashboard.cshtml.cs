using System.Security.Claims;
using AtelierVerve.Data;
using AtelierVerve.Models;
using AtelierVerve.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace AtelierVerve.Pages.Account;

[Authorize]
public class DashboardModel : PageModel
{
    private readonly ApplicationDbContext _db;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly MarginIntelligenceService _margins;
    private readonly VendorEscrowService _escrow;
    private readonly EmailService _emails;

    public DashboardModel(
        ApplicationDbContext db,
        UserManager<ApplicationUser> userManager,
        MarginIntelligenceService margins,
        VendorEscrowService escrow,
        EmailService emails)
    {
        _db = db;
        _userManager = userManager;
        _margins = margins;
        _escrow = escrow;
        _emails = emails;
    }

    public ApplicationUser Profile { get; set; } = default!;
    public List<InstallmentPlan> ActivePlans { get; set; } = new();
    public List<Order> RecentOrders { get; set; } = new();
    public int WishlistCount { get; set; }

    [TempData]
    public string? StatusMessage { get; set; }

    public async Task<IActionResult> OnGetAsync()
    {
        var user = await _userManager.GetUserAsync(User);
        if (user is null) return Challenge();
        Profile = user;

        ActivePlans = await _db.InstallmentPlans
            .Include(p => p.Payments)
            .Include(p => p.Order)
            .Where(p => p.UserId == user.Id)
            .OrderByDescending(p => p.CreatedAt)
            .ToListAsync();

        RecentOrders = await _db.Orders
            .Include(o => o.Items)
            .Where(o => o.UserId == user.Id)
            .OrderByDescending(o => o.CreatedAt)
            .Take(10)
            .ToListAsync();

        WishlistCount = await _db.WishlistItems.CountAsync(w => w.UserId == user.Id);
        return Page();
    }

    public async Task<IActionResult> OnPostPayInstallmentAsync(int planId)
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        var plan = await _db.InstallmentPlans
            .Include(p => p.Payments)
            .Include(p => p.Order)
            .ThenInclude(o => o!.Items)
            .FirstOrDefaultAsync(p => p.Id == planId && p.UserId == userId);

        if (plan is null || plan.Status != InstallmentStatus.Active)
            return RedirectToPage();

        var remaining = Math.Max(0m, plan.TotalAmount - plan.AmountPaid);
        var remainingSteps = Math.Max(1, plan.TotalInstallments - plan.InstallmentsPaid);
        var paymentAmount = remainingSteps == 1
            ? remaining
            : Math.Round(remaining / remainingSteps, 2);

        plan.InstallmentsPaid++;
        plan.AmountPaid = Math.Min(plan.TotalAmount, plan.AmountPaid + paymentAmount);
        plan.NextDueDate = DateTime.UtcNow.AddDays(14);

        plan.Payments.Add(new InstallmentPayment
        {
            InstallmentNumber = plan.InstallmentsPaid,
            Amount = paymentAmount,
            PaymentProvider = "DemoCard",
            PaymentReference = $"LAY-{Guid.NewGuid().ToString("N")[..8].ToUpperInvariant()}"
        });

        if (plan.AmountPaid >= plan.TotalAmount || plan.InstallmentsPaid >= plan.TotalInstallments)
        {
            plan.AmountPaid = plan.TotalAmount;
            plan.Status = InstallmentStatus.Completed;

            if (plan.Order is not null && plan.Order.PaymentStatus != PaymentStatus.Paid)
            {
                plan.Order.PaymentStatus = PaymentStatus.Paid;
                plan.Order.Status = OrderStatus.Paid;

                foreach (var line in plan.Order.Items)
                {
                    var prod = await _db.Products.Include(p => p.Variants).FirstOrDefaultAsync(p => p.Id == line.ProductId);
                    if (prod is not null)
                    {
                        var variant = prod.Variants.FirstOrDefault(v => v.Size.Equals(line.SelectedSize, StringComparison.OrdinalIgnoreCase));
                        if (variant is not null)
                        {
                            variant.StockQuantity = Math.Max(0, variant.StockQuantity - line.Quantity);
                            variant.Version++;
                            prod.SyncTotalStock();
                        }
                        else
                        {
                            prod.StockQuantity = Math.Max(0, prod.StockQuantity - line.Quantity);
                        }
                    }
                }

                await _db.SaveChangesAsync();
                await _margins.RecordOrderMarginsAsync(plan.Order);
                await _escrow.CreateVendorSubOrdersAsync(plan.Order);
                await _emails.SendOrderConfirmationAsync(plan.Order);
                StatusMessage = $"Final milestone (${paymentAmount:N2}) paid! Order {plan.OrderNumber} is now 100% funded and ready for dispatch.";
                return RedirectToPage();
            }
        }

        await _db.SaveChangesAsync();
        StatusMessage = $"Installment #{plan.InstallmentsPaid} (${paymentAmount:N2}) received for {plan.OrderNumber}.";
        return RedirectToPage();
    }
}
