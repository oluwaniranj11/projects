using AtelierVerve.Data;
using AtelierVerve.Models;
using Microsoft.EntityFrameworkCore;

namespace AtelierVerve.Services;

public class VendorEscrowService
{
    private readonly ApplicationDbContext _db;

    public VendorEscrowService(ApplicationDbContext db)
    {
        _db = db;
    }

    public async Task CreateVendorSubOrdersAsync(Order order)
    {
        if (await _db.VendorOrders.AnyAsync(vo => vo.OrderId == order.Id))
            return;

        var productIds = order.Items.Select(i => i.ProductId).Distinct().ToList();
        var products = await _db.Products
            .Include(p => p.Vendor)
            .Where(p => productIds.Contains(p.Id) && p.VendorId != null)
            .ToDictionaryAsync(p => p.Id);

        if (products.Count == 0) return;

        var groupedByVendor = order.Items
            .Where(i => products.ContainsKey(i.ProductId))
            .GroupBy(i => products[i.ProductId].VendorId!.Value);

        foreach (var grp in groupedByVendor)
        {
            var vendor = products[grp.First().ProductId].Vendor;
            var gross = grp.Sum(i => i.UnitPrice * i.Quantity);
            var commRate = vendor?.CommissionRatePercent ?? 8.00m;
            var commission = Math.Round(gross * (commRate / 100m), 2);
            var netPayout = Math.Max(0m, gross - commission);

            _db.VendorOrders.Add(new VendorOrder
            {
                OrderId = order.Id,
                OrderNumber = order.OrderNumber,
                VendorId = grp.Key,
                GrossAmount = gross,
                PlatformCommission = commission,
                NetVendorPayout = netPayout,
                FulfillmentStatus = order.Status,
                EscrowStatus = order.Status == OrderStatus.Delivered ? EscrowStatus.Released : EscrowStatus.HeldInEscrow,
                DeliveredAt = order.DeliveredAt,
                ReleasedAt = order.Status == OrderStatus.Delivered ? order.DeliveredAt : null,
                CreatedAt = order.CreatedAt
            });
        }

        await _db.SaveChangesAsync();
    }
}
