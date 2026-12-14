using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using AtelierVerve.Data;
using AtelierVerve.Models;
using AtelierVerve.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace AtelierVerve.Pages.Agents;

public class IndexModel : PageModel
{
    private readonly ApplicationDbContext _db;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly MarginIntelligenceService _margins;
    private readonly EmailService _emails;
    private readonly VendorEscrowService _escrow;

    public IndexModel(
        ApplicationDbContext db,
        UserManager<ApplicationUser> userManager,
        MarginIntelligenceService margins,
        EmailService emails,
        VendorEscrowService escrow)
    {
        _db = db;
        _userManager = userManager;
        _margins = margins;
        _emails = emails;
        _escrow = escrow;
    }

    public AgentProfile? Agent { get; set; }
    public bool IsTwoFactorEnabled { get; set; }
    public decimal HeldCommission { get; set; }
    public decimal AvailableCommission { get; set; }
    public List<AgentCommissionOrder> CommissionOrders { get; set; } = new();
    public List<(Models.Product Product, ProductMarginAnalysis Margin, decimal SafeAgentCommission)> SellableProducts { get; set; } = new();

    [BindProperty]
    public AssistedOrderInput Assisted { get; set; } = new();

    [TempData]
    public string? StatusMessage { get; set; }

    [TempData]
    public string? ErrorMessage { get; set; }

    public class AssistedOrderInput
    {
        public int ProductId { get; set; }
        public string Size { get; set; } = "M";
        [Range(1, 50)]
        public int Quantity { get; set; } = 1;
        [Required]
        public string ClientName { get; set; } = string.Empty;
        [Required, EmailAddress]
        public string ClientEmail { get; set; } = string.Empty;
        [Required]
        public string ShippingAddress { get; set; } = string.Empty;
        [Required]
        public string City { get; set; } = string.Empty;
        [Required]
        public string Country { get; set; } = "Nigeria";
    }

    public async Task<IActionResult> OnGetAsync()
    {
        var user = await _userManager.GetUserAsync(User);
        if (user is null) return Challenge();

        IsTwoFactorEnabled = await _userManager.GetTwoFactorEnabledAsync(user);
        Agent = await _db.AgentProfiles.FirstOrDefaultAsync(a => a.UserId == user.Id);
        if (Agent is null) return Page();

        CommissionOrders = await _db.AgentCommissionOrders
            .Where(c => c.AgentId == Agent.Id)
            .OrderByDescending(c => c.CreatedAt)
            .ToListAsync();

        HeldCommission = CommissionOrders.Where(c => c.Status == CommissionStatus.HeldUntilDelivery).Sum(c => c.CommissionAmount);
        AvailableCommission = CommissionOrders.Where(c => c.Status != CommissionStatus.HeldUntilDelivery).Sum(c => c.CommissionAmount);

        var prods = await _db.Products
            .Include(p => p.Category)
            .Include(p => p.Variants)
            .Include(p => p.BulkTiers)
            .Where(p => p.IsActive && p.StockQuantity > 0)
            .OrderByDescending(p => p.IsFeatured)
            .ToListAsync();

        SellableProducts = prods.Select(p =>
        {
            var analysis = _margins.AnalyzeProduct(p);
            var safeComm = analysis.MaxSafeVoucherPercent >= Agent.CommissionRatePercent
                ? Math.Round(p.Price * (Agent.CommissionRatePercent / 100m), 2)
                : 0m;
            return (p, analysis, safeComm);
        }).ToList();

        return Page();
    }

    public async Task<IActionResult> OnPostPlaceAssistedOrderAsync()
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        var agent = await _db.AgentProfiles.FirstOrDefaultAsync(a => a.UserId == userId);
        if (agent is null || agent.Status != AgentVerificationStatus.Approved)
        {
            ErrorMessage = "Your Agent profile must be Approved before placing assisted orders.";
            return RedirectToPage();
        }

        if (!ModelState.IsValid)
        {
            ErrorMessage = "Please fill in all client shipping fields.";
            return RedirectToPage();
        }

        var prod = await _db.Products
            .Include(p => p.Variants)
            .Include(p => p.BulkTiers)
            .FirstOrDefaultAsync(p => p.Id == Assisted.ProductId && p.IsActive);

        if (prod is null)
        {
            ErrorMessage = "Selected product not found.";
            return RedirectToPage();
        }

        var sizes = prod.GetSizeList();
        var size = sizes.FirstOrDefault(s => s.Equals(Assisted.Size, StringComparison.OrdinalIgnoreCase))
            ?? sizes.FirstOrDefault()
            ?? "One Size";

        if (prod.GetStockForSize(size) < Assisted.Quantity)
        {
            ErrorMessage = $"Insufficient stock in size {size}.";
            return RedirectToPage();
        }

        var unitPrice = prod.GetEffectiveUnitPrice(Assisted.Quantity);
        var subtotal = unitPrice * Assisted.Quantity;
        var shipping = subtotal >= CartService.FreeShippingThreshold ? 0m : CartService.StandardShipping;
        var tax = Math.Round(subtotal * CartService.TaxRate, 2);
        var total = subtotal + shipping + tax;

        var analysis = _margins.AnalyzeProduct(prod);
        var commRate = analysis.MaxSafeVoucherPercent >= agent.CommissionRatePercent ? agent.CommissionRatePercent : 0m;
        var commissionAmt = Math.Round(subtotal * (commRate / 100m), 2);

        var order = new Order
        {
            OrderNumber = $"AV-{DateTime.UtcNow:yyyy}-{Random.Shared.Next(1000, 9999)}",
            CustomerName = Assisted.ClientName.Trim(),
            CustomerEmail = Assisted.ClientEmail.Trim(),
            ShippingAddress = Assisted.ShippingAddress.Trim(),
            City = Assisted.City.Trim(),
            PostalCode = "00000",
            Country = Assisted.Country.Trim(),
            Subtotal = subtotal,
            ShippingCost = shipping,
            TaxAmount = tax,
            TotalAmount = total,
            PaymentProvider = "AgentAssisted",
            PaymentReference = $"AGT-{agent.AgentCode}-{Random.Shared.Next(100, 999)}",
            Status = OrderStatus.Paid,
            PaymentStatus = PaymentStatus.Paid,
            Items = new List<OrderItem>
            {
                new()
                {
                    ProductId = prod.Id,
                    ProductName = prod.Name,
                    ProductImageUrl = prod.ImageUrl,
                    SelectedSize = size,
                    UnitPrice = unitPrice,
                    Quantity = Assisted.Quantity
                }
            }
        };

        var variant = prod.Variants.FirstOrDefault(v => v.Size.Equals(size, StringComparison.OrdinalIgnoreCase));
        if (variant is not null)
        {
            variant.StockQuantity = Math.Max(0, variant.StockQuantity - Assisted.Quantity);
            variant.Version++;
            prod.SyncTotalStock();
        }
        else
        {
            prod.StockQuantity = Math.Max(0, prod.StockQuantity - Assisted.Quantity);
        }

        _db.Orders.Add(order);
        await _db.SaveChangesAsync();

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
            IsSafeMarginVerified = commRate > 0
        });
        await _db.SaveChangesAsync();

        await _margins.RecordOrderMarginsAsync(order);
        await _escrow.CreateVendorSubOrdersAsync(order);
        await _emails.SendOrderConfirmationAsync(order);

        StatusMessage = $"Placed assisted order {order.OrderNumber} for {order.CustomerName}! Commission earned: ${commissionAmt:N2}.";
        return RedirectToPage();
    }
}
