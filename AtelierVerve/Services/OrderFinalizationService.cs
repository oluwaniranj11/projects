using AtelierVerve.Data;
using AtelierVerve.Models;
using Microsoft.EntityFrameworkCore;

namespace AtelierVerve.Services;

public class OrderFinalizationService
{
    private readonly ApplicationDbContext _db;
    private readonly MarginIntelligenceService _margins;
    private readonly VendorEscrowService _escrow;
    private readonly EmailService _emails;

    public OrderFinalizationService(
        ApplicationDbContext db,
        MarginIntelligenceService margins,
        VendorEscrowService escrow,
        EmailService emails)
    {
        _db = db;
        _margins = margins;
        _escrow = escrow;
        _emails = emails;
    }

    public async Task FinalizePaidOrderAsync(string orderNumber, string? paymentRef, string? agentReferralCode = null)
    {
        var order = await _db.Orders.Include(o => o.Items).FirstOrDefaultAsync(o => o.OrderNumber == orderNumber);
        if (order is null || order.PaymentStatus == PaymentStatus.Paid) return;

        await using var tx = await _db.Database.BeginTransactionAsync();
        order.PaymentStatus = PaymentStatus.Paid;
        order.Status = OrderStatus.Paid;
        if (!string.IsNullOrWhiteSpace(paymentRef))
            order.PaymentReference = paymentRef;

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
                prod.UnitsSold += line.Quantity;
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

        if (!string.IsNullOrWhiteSpace(agentReferralCode))
        {
            var normalized = agentReferralCode.Trim().ToUpperInvariant();
            var agent = await _db.AgentProfiles.FirstOrDefaultAsync(a => a.AgentCode == normalized && a.Status == AgentVerificationStatus.Approved);
            if (agent is not null && !await _db.AgentCommissionOrders.AnyAsync(c => c.OrderId == order.Id && c.AgentId == agent.Id))
            {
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

        await _emails.SendOrderConfirmationAsync(order);
    }
}
