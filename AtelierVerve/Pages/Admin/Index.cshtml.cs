using AtelierVerve.Data;
using AtelierVerve.Models;
using AtelierVerve.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace AtelierVerve.Pages.Admin;

public class IndexModel : PageModel
{
    private readonly ApplicationDbContext _db;
    private readonly PermissionService _permissions;
    private readonly AuditService _audit;
    private readonly EmailService _emails;

    public IndexModel(
        ApplicationDbContext db,
        PermissionService permissions,
        AuditService audit,
        EmailService emails)
    {
        _db = db;
        _permissions = permissions;
        _audit = audit;
        _emails = emails;
    }

    [BindProperty(SupportsGet = true)]
    public string? Q { get; set; }

    [BindProperty(SupportsGet = true)]
    public OrderStatus? StatusFilter { get; set; }

    [TempData]
    public string? StatusMessage { get; set; }

    public decimal TotalRevenue { get; set; }
    public int TotalOrders { get; set; }
    public int ActiveProducts { get; set; }
    public int LowStockCount { get; set; }
    public List<Order> RecentOrders { get; set; } = new();
    public List<Models.Product> LowStockProducts { get; set; } = new();

    public bool CanViewOrders { get; set; }
    public bool CanUpdateOrderStatus { get; set; }
    public bool CanViewCatalog { get; set; }
    public bool CanCreateEditCatalog { get; set; }
    public bool CanManageDiscounts { get; set; }
    public bool CanViewMargins { get; set; }
    public bool CanApproveVendors { get; set; }
    public bool CanViewAuditLog { get; set; }
    public bool CanManageUsersOrRoles { get; set; }

    public async Task<IActionResult> OnGetAsync()
    {
        var granted = await _permissions.GetGrantedPermissionsAsync(User);
        if (!granted.Contains(AppPermissions.DashboardView))
            return Forbid();

        CanViewOrders = granted.Contains(AppPermissions.OrdersViewAll);
        CanUpdateOrderStatus = granted.Contains(AppPermissions.OrdersUpdateStatus);
        CanViewCatalog = granted.Contains(AppPermissions.CatalogView);
        CanCreateEditCatalog = granted.Contains(AppPermissions.CatalogCreateEdit);
        CanManageDiscounts = granted.Contains(AppPermissions.DiscountsManage);
        CanViewMargins = granted.Contains(AppPermissions.MarginsView);
        CanApproveVendors = granted.Contains(AppPermissions.VendorsApprove);
        CanViewAuditLog = granted.Contains(AppPermissions.AuditLogView);
        CanManageUsersOrRoles = granted.Contains(AppPermissions.UsersManage) ||
                                granted.Contains(AppPermissions.RolesManagePermissions);

        var allOrders = await _db.Orders
            .Include(o => o.Items)
            .OrderByDescending(o => o.CreatedAt)
            .ToListAsync();

        TotalOrders = allOrders.Count;
        TotalRevenue = allOrders.Where(o => o.PaymentStatus == PaymentStatus.Paid).Sum(o => o.TotalAmount);

        if (CanViewOrders)
        {
            IEnumerable<Order> filtered = allOrders;
            if (!string.IsNullOrWhiteSpace(Q))
            {
                var term = Q.Trim().ToLowerInvariant();
                filtered = filtered.Where(o =>
                    o.OrderNumber.ToLowerInvariant().Contains(term) ||
                    o.CustomerName.ToLowerInvariant().Contains(term) ||
                    o.CustomerEmail.ToLowerInvariant().Contains(term));
            }
            if (StatusFilter.HasValue)
            {
                filtered = filtered.Where(o => o.Status == StatusFilter.Value);
            }
            RecentOrders = filtered.Take(40).ToList();
        }

        var products = await _db.Products.Include(p => p.Category).ToListAsync();
        ActiveProducts = products.Count(p => p.IsActive);
        LowStockProducts = products.Where(p => p.IsActive && p.StockQuantity <= 10).OrderBy(p => p.StockQuantity).ToList();
        LowStockCount = LowStockProducts.Count;

        return Page();
    }

    public async Task<IActionResult> OnPostUpdateStatusAsync(int orderId, OrderStatus status, string? carrierName, string? trackingNumber)
    {
        if (!await _permissions.HasPermissionAsync(User, AppPermissions.OrdersUpdateStatus))
            return Forbid();

        var order = await _db.Orders.FindAsync(orderId);
        if (order is not null)
        {
            var oldStatus = order.Status;
            order.Status = status;
            if (!string.IsNullOrWhiteSpace(carrierName)) order.CarrierName = carrierName.Trim();
            if (!string.IsNullOrWhiteSpace(trackingNumber)) order.TrackingNumber = trackingNumber.Trim();

            if (status is OrderStatus.Paid or OrderStatus.Processing or OrderStatus.Shipped or OrderStatus.Delivered)
            {
                order.PaymentStatus = PaymentStatus.Paid;
            }
            if (status == OrderStatus.Shipped && order.ShippedAt is null) order.ShippedAt = DateTime.UtcNow;
            if (status == OrderStatus.Delivered && order.DeliveredAt is null) order.DeliveredAt = DateTime.UtcNow;

            await _db.SaveChangesAsync();
            await _audit.LogAsync(User, "UpdateOrderStatus", "Order", order.OrderNumber, $"{oldStatus} -> {status}");

            if (status is OrderStatus.Shipped or OrderStatus.Delivered)
            {
                await _emails.SendShippingNotificationAsync(order);
            }
            StatusMessage = $"Updated {order.OrderNumber} to {status}.";
        }
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostBulkUpdateStatusAsync(List<int> selectedOrderIds, OrderStatus bulkStatus)
    {
        if (!await _permissions.HasPermissionAsync(User, AppPermissions.OrdersUpdateStatus))
            return Forbid();

        if (selectedOrderIds is null || selectedOrderIds.Count == 0)
        {
            StatusMessage = "Select at least one order for bulk update.";
            return RedirectToPage();
        }

        var orders = await _db.Orders.Where(o => selectedOrderIds.Contains(o.Id)).ToListAsync();
        foreach (var order in orders)
        {
            order.Status = bulkStatus;
            if (bulkStatus is OrderStatus.Paid or OrderStatus.Processing or OrderStatus.Shipped or OrderStatus.Delivered)
                order.PaymentStatus = PaymentStatus.Paid;
            if (bulkStatus == OrderStatus.Shipped && order.ShippedAt is null) order.ShippedAt = DateTime.UtcNow;
            if (bulkStatus == OrderStatus.Delivered && order.DeliveredAt is null) order.DeliveredAt = DateTime.UtcNow;
        }

        await _db.SaveChangesAsync();
        await _audit.LogAsync(User, "BulkUpdateOrders", "Order", string.Join(",", orders.Select(o => o.OrderNumber)), $"Updated {orders.Count} orders to {bulkStatus}");
        StatusMessage = $"Bulk updated {orders.Count} order(s) to {bulkStatus}.";
        return RedirectToPage();
    }
}
