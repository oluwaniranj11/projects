using AtelierVerve.Data;
using AtelierVerve.Models;
using AtelierVerve.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace AtelierVerve.Pages.Checkout;

public class ConfirmationModel : PageModel
{
    private readonly ApplicationDbContext _db;
    private readonly PaymentService _payments;
    private readonly EmailService _emails;
    private readonly MarginIntelligenceService _margins;
    private readonly VendorEscrowService _escrow;
    private readonly CartService _cart;

    public ConfirmationModel(ApplicationDbContext db, PaymentService payments, EmailService emails, MarginIntelligenceService margins, VendorEscrowService escrow, CartService cart)
    {
        _db = db;
        _payments = payments;
        _emails = emails;
        _margins = margins;
        _escrow = escrow;
        _cart = cart;
    }

    public Order Order { get; set; } = default!;
    public InstallmentPlan? LayawayPlan { get; set; }

    public async Task<IActionResult> OnGetAsync(string orderNumber, string? provider = null, string? session_id = null, string? reference = null)
    {
        var order = await _db.Orders
            .Include(o => o.Items)
            .FirstOrDefaultAsync(o => o.OrderNumber == orderNumber);

        if (order is null)
            return NotFound();

        LayawayPlan = await _db.InstallmentPlans.FirstOrDefaultAsync(p => p.OrderId == order.Id);

        if (order.PaymentStatus == PaymentStatus.Unpaid && !string.IsNullOrWhiteSpace(provider))
        {
            var token = session_id ?? reference ?? order.PaymentReference ?? string.Empty;
            var verified = await _payments.VerifyExternalPaymentAsync(provider, token);
            if (verified)
            {
                order.PaymentStatus = PaymentStatus.Paid;
                order.Status = OrderStatus.Paid;
                order.PaymentReference = token;

                foreach (var line in order.Items)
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
                await _margins.RecordOrderMarginsAsync(order);
                await _escrow.CreateVendorSubOrdersAsync(order);
                await _emails.SendOrderConfirmationAsync(order);
                await _cart.ClearCartAsync();
            }
        }

        Order = order;
        return Page();
    }
}
