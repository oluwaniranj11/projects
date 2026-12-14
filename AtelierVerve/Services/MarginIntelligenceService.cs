using AtelierVerve.Data;
using AtelierVerve.Models;
using Microsoft.EntityFrameworkCore;

namespace AtelierVerve.Services;

public record ProductMarginAnalysis(
    int ProductId,
    string Name,
    string Sku,
    string CategoryName,
    decimal SellingPrice,
    decimal CostPrice,
    decimal PackagingCost,
    decimal TotalUnitCost,
    decimal FeePercent,
    decimal TargetMinMarginPercent,
    decimal FullPriceNetProfit,
    decimal FullPriceMarginPercent,
    decimal MaxSafeVoucherPercent,
    decimal BreakEvenVoucherPercent,
    decimal ReturnRatePercent,
    decimal AverageRating,
    string AdvisorStatus,
    string Recommendation
);

public record PromoSafetyEvaluation(
    bool IsSafeForAllProducts,
    List<string> RiskyProducts,
    List<string> LossMakingProducts,
    string SummaryMessage
);

public class MarginIntelligenceService
{
    private readonly ApplicationDbContext _db;

    public MarginIntelligenceService(ApplicationDbContext db)
    {
        _db = db;
    }

    public ProductMarginAnalysis AnalyzeProduct(Product p)
    {
        var price = Math.Max(0.01m, p.Price);
        var costPrice = p.CostPrice > 0 ? p.CostPrice : Math.Round(price * 0.52m, 2);
        var totalCost = costPrice + p.PackagingCost;
        var feePercent = p.PaymentFeePercent + p.PlatformCommissionPercent;
        var f = feePercent / 100m;
        var mTarget = p.TargetMinMarginPercent / 100m;

        var fullPriceFees = Math.Round(price * f, 2);
        var fullPriceNet = Math.Round(price - fullPriceFees - totalCost, 2);
        var fullPriceMarginPct = Math.Round((fullPriceNet / price) * 100m, 1);

        // d_max = 1 - C / (P * (1 - f - m_target))
        decimal maxSafeVoucher = 0m;
        var denomSafe = price * (1m - f - mTarget);
        if (denomSafe > 0m)
        {
            maxSafeVoucher = Math.Max(0m, Math.Round((1m - (totalCost / denomSafe)) * 100m, 1));
        }

        // d_breakeven = 1 - C / (P * (1 - f))
        decimal breakEvenVoucher = 0m;
        var denomBreak = price * (1m - f);
        if (denomBreak > 0m)
        {
            breakEvenVoucher = Math.Max(0m, Math.Round((1m - (totalCost / denomBreak)) * 100m, 1));
        }

        var soldDenominator = Math.Max(1, p.UnitsSold);
        var returnRatePct = p.UnitsSold > 0
            ? Math.Round((decimal)p.ReturnCount / soldDenominator * 100m, 1)
            : 0m;

        string status;
        string advice;

        if ((p.UnitsSold >= 3 && returnRatePct >= 5.0m) || p.DefectCount >= 2 || (p.RatingCount >= 2 && p.AverageRating < 3.5m))
        {
            status = "HoldQualityAudit";
            advice = $"Hold promos & inspect quality ({returnRatePct}% return rate, {p.DefectCount} defects). Discounting amplifies return shipping losses.";
        }
        else if (maxSafeVoucher <= 5.0m)
        {
            status = "ThinMarginUseMinSpend";
            advice = $"Thin margin ({fullPriceMarginPct}%). Avoid % vouchers (safe max {maxSafeVoucher}%). Use min-spend bundles or value-add perks instead.";
        }
        else
        {
            var advisable = Math.Min(maxSafeVoucher, Math.Round(maxSafeVoucher * 0.85m, 1));
            status = "SafeToPromo";
            advice = $"Healthy ({fullPriceMarginPct}% net margin). Advisable voucher up to {advisable}% (hard safety cap {maxSafeVoucher}%, break-even {breakEvenVoucher}%).";
        }

        return new ProductMarginAnalysis(
            p.Id,
            p.Name,
            p.Sku,
            p.Category?.Name ?? "",
            price,
            costPrice,
            p.PackagingCost,
            totalCost,
            feePercent,
            p.TargetMinMarginPercent,
            fullPriceNet,
            fullPriceMarginPct,
            maxSafeVoucher,
            breakEvenVoucher,
            returnRatePct,
            p.AverageRating,
            status,
            advice
        );
    }

    public async Task<PromoSafetyEvaluation> EvaluatePromoSafetyAsync(DiscountType type, decimal value, decimal minOrderAmount)
    {
        var products = await _db.Products.Include(p => p.Category).Where(p => p.IsActive).ToListAsync();
        var risky = new List<string>();
        var losses = new List<string>();

        foreach (var p in products)
        {
            var a = AnalyzeProduct(p);
            decimal effectiveDiscountPct = type switch
            {
                DiscountType.Percentage => value,
                DiscountType.FixedAmount => minOrderAmount > 0
                    ? Math.Round((value / Math.Max(minOrderAmount, a.SellingPrice)) * 100m, 1)
                    : Math.Round((value / a.SellingPrice) * 100m, 1),
                DiscountType.FreeShipping => Math.Round((CartService.StandardShipping / Math.Max(minOrderAmount, a.SellingPrice)) * 100m, 1),
                _ => 0m
            };

            if (effectiveDiscountPct > a.BreakEvenVoucherPercent)
            {
                losses.Add($"{a.Name} ({a.Sku}): ~{effectiveDiscountPct}% exceeds break-even {a.BreakEvenVoucherPercent}%");
            }
            else if (effectiveDiscountPct > a.MaxSafeVoucherPercent || a.AdvisorStatus == "HoldQualityAudit")
            {
                risky.Add($"{a.Name} ({a.Sku}): ~{effectiveDiscountPct}% vs safe max {a.MaxSafeVoucherPercent}% ({a.AdvisorStatus})");
            }
        }

        var isSafe = risky.Count == 0 && losses.Count == 0;
        var summary = isSafe
            ? $"Safe across all {products.Count} active SKUs while preserving target profit margins."
            : $"{losses.Count} SKU(s) would incur a cash loss and {risky.Count} SKU(s) would breach target margin or quality guardrails.";

        return new PromoSafetyEvaluation(isSafe, risky, losses, summary);
    }

    public async Task RecordOrderMarginsAsync(Order order)
    {
        if (await _db.MarginLedgerEntries.AnyAsync(m => m.OrderId == order.Id))
            return;

        var subtotal = Math.Max(0.01m, order.Subtotal);
        // If order got free shipping (either threshold >= 250 or FREESHIP promo), track absorbed standard courier cost ($15)
        var absorbedShipping = order.ShippingCost == 0m ? CartService.StandardShipping : 0m;

        foreach (var item in order.Items)
        {
            var product = await _db.Products.FindAsync(item.ProductId);
            if (product is null) continue;

            var lineGross = item.UnitPrice * item.Quantity;
            var share = lineGross / subtotal;
            var promoLoss = Math.Round(order.DiscountAmount * share, 2);
            var shipLoss = Math.Round(absorbedShipping * share, 2);

            var realizedLineRevenue = Math.Max(0m, lineGross - promoLoss);
            var feeRate = (product.PaymentFeePercent + product.PlatformCommissionPercent) / 100m;
            var fees = Math.Round(realizedLineRevenue * feeRate, 2);
            var effectiveUnitCost = (product.CostPrice > 0 ? product.CostPrice : Math.Round(product.Price * 0.52m, 2)) + product.PackagingCost;
            var totalCost = Math.Round(effectiveUnitCost * item.Quantity, 2);

            var netProfit = Math.Round(realizedLineRevenue - shipLoss - fees - totalCost, 2);
            var targetMinProfit = Math.Round(lineGross * (product.TargetMinMarginPercent / 100m), 2);
            var leakage = Math.Max(0m, Math.Round(targetMinProfit - netProfit, 2));

            var note = netProfit < 0
                ? "CASH LOSS: Promo + shipping subsidy exceeded product margin."
                : leakage > 0
                    ? $"Below target margin by ${leakage:N2} due to promo/shipping micro-decisions."
                    : "Healthy margin preserved.";

            _db.MarginLedgerEntries.Add(new MarginLedgerEntry
            {
                OrderId = order.Id,
                OrderNumber = order.OrderNumber,
                ProductId = product.Id,
                ProductName = product.Name,
                Sku = product.Sku,
                Quantity = item.Quantity,
                GrossRevenue = lineGross,
                PromoDiscountLoss = promoLoss,
                ShippingSubsidyLoss = shipLoss,
                GatewayAndPlatformFees = fees,
                TotalUnitCost = totalCost,
                NetProfit = netProfit,
                TargetMinProfit = targetMinProfit,
                LeakageAmount = leakage,
                DecisionNote = note,
                CreatedAt = order.CreatedAt
            });

            product.UnitsSold += item.Quantity;
        }

        await _db.SaveChangesAsync();
    }
}
