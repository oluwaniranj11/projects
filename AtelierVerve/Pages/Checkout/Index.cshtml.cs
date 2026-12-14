using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using AtelierVerve.Data;
using AtelierVerve.Models;
using AtelierVerve.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace AtelierVerve.Pages.Checkout;

public class IndexModel : PageModel
{
    private readonly ApplicationDbContext _db;
    private readonly CartService _cart;
    private readonly PaymentService _payments;
    private readonly EmailService _emails;
    private readonly MarginIntelligenceService _margins;
    private readonly VendorEscrowService _escrow;
    private readonly UserManager<ApplicationUser> _userManager;

    public IndexModel(
        ApplicationDbContext db,
        CartService cart,
        PaymentService payments,
        EmailService emails,
        MarginIntelligenceService margins,
        VendorEscrowService escrow,
        UserManager<ApplicationUser> userManager)
    {
        _db = db;
        _cart = cart;
        _payments = payments;
        _emails = emails;
        _margins = margins;
        _escrow = escrow;
        _userManager = userManager;
    }

    public CartSummaryDto Cart { get; set; } = default!;
    public bool IsStripeConfigured => _payments.IsStripeConfigured;
    public bool IsPaystackConfigured => _payments.IsPaystackConfigured;
    public bool HasSavedAddress { get; set; }

    [BindProperty]
    public CheckoutInput Input { get; set; } = new();

    public class CheckoutInput
    {
        [Required, MaxLength(140)]
        [Display(Name = "Full Name")]
        public string CustomerName { get; set; } = string.Empty;

        [Required, EmailAddress, MaxLength(180)]
        [Display(Name = "Email Address")]
        public string CustomerEmail { get; set; } = string.Empty;

        [Required, MaxLength(240)]
        [Display(Name = "Street Address")]
        public string ShippingAddress { get; set; } = string.Empty;

        [Required, MaxLength(100)]
        public string City { get; set; } = string.Empty;

        [Required, MaxLength(30)]
        [Display(Name = "Postal Code")]
        public string PostalCode { get; set; } = string.Empty;

        [Required, MaxLength(80)]
        public string Country { get; set; } = "United States";

        [Required]
        public string PaymentProvider { get; set; } = "DemoCard";

        [Required]
        public string PaymentPlan { get; set; } = "Full";

        public bool SaveAsDefaultAddress { get; set; } = true;
    }

    public async Task<IActionResult> OnGetAsync(bool cancelled = false)
    {
        Cart = await _cart.GetCartAsync();
        if (Cart.Items.Count == 0)
            return RedirectToPage("/Cart/Index");

        if (cancelled)
            ModelState.AddModelError(string.Empty, "Payment was cancelled. You can adjust your bag or try again.");

        if (User.Identity?.IsAuthenticated == true)
        {
            var user = await _userManager.GetUserAsync(User);
            if (user is not null)
            {
                Input.CustomerName = user.FullName;
                Input.CustomerEmail = user.Email ?? string.Empty;
                Input.ShippingAddress = user.DefaultShippingAddress ?? string.Empty;
                Input.City = user.City ?? string.Empty;
                Input.PostalCode = user.PostalCode ?? string.Empty;
                Input.Country = user.Country ?? "United States";
                HasSavedAddress = !string.IsNullOrWhiteSpace(user.DefaultShippingAddress);
            }
        }

        return Page();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        Cart = await _cart.GetCartAsync();
        if (Cart.Items.Count == 0)
            return RedirectToPage("/Cart/Index");

        if (!ModelState.IsValid)
            return Page();

        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);

        if (!string.IsNullOrEmpty(userId) && Input.SaveAsDefaultAddress)
        {
            var user = await _userManager.FindByIdAsync(userId);
            if (user is not null)
            {
                user.DefaultShippingAddress = Input.ShippingAddress.Trim();
                user.City = Input.City.Trim();
                user.PostalCode = Input.PostalCode.Trim();
                user.Country = Input.Country.Trim();
                await _userManager.UpdateAsync(user);
            }
        }

        var orderNumber = $"AV-{DateTime.UtcNow:yyyy}-{Random.Shared.Next(1000, 9999)}";

        var order = new Order
        {
            OrderNumber = orderNumber,
            UserId = userId,
            CustomerName = Input.CustomerName.Trim(),
            CustomerEmail = Input.CustomerEmail.Trim(),
            ShippingAddress = Input.ShippingAddress.Trim(),
            City = Input.City.Trim(),
            PostalCode = Input.PostalCode.Trim(),
            Country = Input.Country.Trim(),
            Subtotal = Cart.Subtotal,
            DiscountCode = Cart.AppliedPromoCode,
            DiscountAmount = Cart.DiscountAmount,
            ShippingCost = Cart.ShippingCost,
            TaxAmount = Cart.TaxAmount,
            TotalAmount = Cart.Total,
            PaymentProvider = Input.PaymentProvider,
            Status = OrderStatus.PendingPayment,
            PaymentStatus = PaymentStatus.Unpaid,
            CreatedAt = DateTime.UtcNow
        };

        foreach (var item in Cart.Items)
        {
            var product = await _db.Products
                .Include(p => p.Variants)
                .FirstOrDefaultAsync(p => p.Id == item.ProductId);

            if (product is null || product.GetStockForSize(item.SelectedSize) < item.Quantity)
            {
                ModelState.AddModelError(string.Empty, $"Insufficient stock for {item.ProductName} (Size {item.SelectedSize}).");
                return Page();
            }

            order.Items.Add(new OrderItem
            {
                ProductId = item.ProductId,
                ProductName = item.ProductName,
                ProductImageUrl = item.ImageUrl,
                SelectedSize = item.SelectedSize,
                UnitPrice = item.UnitPrice,
                Quantity = item.Quantity
            });
        }

        _db.Orders.Add(order);
        await _db.SaveChangesAsync();

        var origin = $"{Request.Scheme}://{Request.Host}";
        var paymentInit = await _payments.InitializePaymentAsync(order, Input.PaymentProvider, origin);

        if (!paymentInit.Success)
        {
            ModelState.AddModelError(string.Empty, paymentInit.ErrorMessage ?? "Payment initialization failed.");
            return Page();
        }

        order.PaymentReference = paymentInit.Reference;

        if (Input.PaymentPlan == "Layaway3" && User.Identity?.IsAuthenticated == true)
        {
            var deposit = Math.Round(order.TotalAmount * 0.40m, 2);
            var plan = new InstallmentPlan
            {
                OrderId = order.Id,
                OrderNumber = order.OrderNumber,
                UserId = userId,
                TotalAmount = order.TotalAmount,
                AmountPaid = deposit,
                TotalInstallments = 3,
                InstallmentsPaid = 1,
                Status = InstallmentStatus.Active,
                NextDueDate = DateTime.UtcNow.AddDays(14),
                Payments = new List<InstallmentPayment>
                {
                    new()
                    {
                        InstallmentNumber = 1,
                        Amount = deposit,
                        PaymentProvider = Input.PaymentProvider,
                        PaymentReference = paymentInit.Reference
                    }
                }
            };
            _db.InstallmentPlans.Add(plan);
            await _db.SaveChangesAsync();
            await _emails.SendAsync(
                order.CustomerEmail,
                $"Safe Layaway Started — {order.OrderNumber}",
                $"<p>Deposit of <strong>${deposit:N2}</strong> (Milestone 1 of 3) received for <strong>{order.OrderNumber}</strong>. Complete the remaining balance in your Atelier Dashboard to trigger dispatch.</p>");
            await _cart.ClearCartAsync();
            return RedirectToPage("/Checkout/Confirmation", new { orderNumber = order.OrderNumber });
        }

        if (paymentInit.RequiresRedirect && !string.IsNullOrEmpty(paymentInit.RedirectUrl))
        {
            await _db.SaveChangesAsync();
            return Redirect(paymentInit.RedirectUrl);
        }

        // Atomic stock decrement & order confirmation for Sandbox DemoCard
        await using var tx = await _db.Database.BeginTransactionAsync();
        order.Status = OrderStatus.Paid;
        order.PaymentStatus = PaymentStatus.Paid;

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

        if (!string.IsNullOrEmpty(order.DiscountCode))
        {
            var disc = await _db.DiscountCodes.FirstOrDefaultAsync(d => d.Code == order.DiscountCode);
            if (disc is not null) disc.TimesUsed++;
        }

        await _db.SaveChangesAsync();
        await tx.CommitAsync();

        await _margins.RecordOrderMarginsAsync(order);
        await _escrow.CreateVendorSubOrdersAsync(order);
        await AttributeReferralAgentAsync(order);
        await _emails.SendOrderConfirmationAsync(order);
        await _cart.ClearCartAsync();

        return RedirectToPage("/Checkout/Confirmation", new { orderNumber = order.OrderNumber });
    }

    private async Task AttributeReferralAgentAsync(Order order)
    {
        if (!Request.Cookies.TryGetValue("atelier_agent_ref", out var refCode) || string.IsNullOrWhiteSpace(refCode))
            return;

        var agent = await _db.AgentProfiles.FirstOrDefaultAsync(a => a.AgentCode == refCode && a.Status == AgentVerificationStatus.Approved);
        if (agent is null || agent.UserId == order.UserId)
            return;

        var commissionAmt = Math.Round(order.Subtotal * (agent.CommissionRatePercent / 100m), 2);
        _db.AgentCommissionOrders.Add(new AgentCommissionOrder
        {
            AgentId = agent.Id,
            OrderId = order.Id,
            OrderNumber = order.OrderNumber,
            ClientName = order.CustomerName,
            ClientEmail = order.CustomerEmail,
            OrderTotal = order.TotalAmount,
            CommissionAmount = commissionAmt,
            Status = CommissionStatus.HeldUntilDelivery,
            IsSafeMarginVerified = true
        });
        await _db.SaveChangesAsync();
    }
}
