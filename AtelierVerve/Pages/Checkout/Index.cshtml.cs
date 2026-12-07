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
    private readonly UserManager<ApplicationUser> _userManager;

    public IndexModel(
        ApplicationDbContext db,
        CartService cart,
        PaymentService payments,
        UserManager<ApplicationUser> userManager)
    {
        _db = db;
        _cart = cart;
        _payments = payments;
        _userManager = userManager;
    }

    public CartSummaryDto Cart { get; set; } = default!;
    public bool IsStripeConfigured => _payments.IsStripeConfigured;
    public bool IsPaystackConfigured => _payments.IsPaystackConfigured;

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
            var product = await _db.Products.FirstOrDefaultAsync(p => p.Id == item.ProductId);
            if (product is null || product.StockQuantity < item.Quantity)
            {
                ModelState.AddModelError(string.Empty, $"Insufficient stock for {item.ProductName}.");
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

        if (paymentInit.RequiresRedirect && !string.IsNullOrEmpty(paymentInit.RedirectUrl))
        {
            await _db.SaveChangesAsync();
            return Redirect(paymentInit.RedirectUrl);
        }

        // Built-in DemoCard immediate confirmation
        order.Status = OrderStatus.Paid;
        order.PaymentStatus = PaymentStatus.Paid;
        foreach (var line in order.Items)
        {
            var prod = await _db.Products.FindAsync(line.ProductId);
            if (prod is not null)
                prod.StockQuantity = Math.Max(0, prod.StockQuantity - line.Quantity);
        }
        await _db.SaveChangesAsync();
        await _cart.ClearCartAsync();

        return RedirectToPage("/Checkout/Confirmation", new { orderNumber = order.OrderNumber });
    }
}
