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
    private readonly CartService _cart;

    public ConfirmationModel(ApplicationDbContext db, PaymentService payments, CartService cart)
    {
        _db = db;
        _payments = payments;
        _cart = cart;
    }

    public Order Order { get; set; } = default!;

    public async Task<IActionResult> OnGetAsync(string orderNumber, string? provider = null, string? session_id = null, string? reference = null)
    {
        var order = await _db.Orders
            .Include(o => o.Items)
            .FirstOrDefaultAsync(o => o.OrderNumber == orderNumber);

        if (order is null)
            return NotFound();

        // Handle return from external Stripe/Paystack Checkout if still unpaid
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
                    var prod = await _db.Products.FindAsync(line.ProductId);
                    if (prod is not null)
                        prod.StockQuantity = Math.Max(0, prod.StockQuantity - line.Quantity);
                }

                await _db.SaveChangesAsync();
                await _cart.ClearCartAsync();
            }
        }

        Order = order;
        return Page();
    }
}
