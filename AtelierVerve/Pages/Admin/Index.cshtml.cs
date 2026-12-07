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

    public IndexModel(ApplicationDbContext db, PermissionService permissions)
    {
        _db = db;
        _permissions = permissions;
    }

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
        CanManageUsersOrRoles = granted.Contains(AppPermissions.UsersManage) ||
                                granted.Contains(AppPermissions.RolesManagePermissions);

        var orders = await _db.Orders
            .Include(o => o.Items)
            .OrderByDescending(o => o.CreatedAt)
            .ToListAsync();

        TotalOrders = orders.Count;
        TotalRevenue = orders.Where(o => o.PaymentStatus == PaymentStatus.Paid).Sum(o => o.TotalAmount);
        RecentOrders = CanViewOrders ? orders.Take(20).ToList() : new List<Order>();

        var products = await _db.Products.Include(p => p.Category).ToListAsync();
        ActiveProducts = products.Count(p => p.IsActive);
        LowStockProducts = products.Where(p => p.IsActive && p.StockQuantity <= 10).OrderBy(p => p.StockQuantity).ToList();
        LowStockCount = LowStockProducts.Count;

        return Page();
    }

    public async Task<IActionResult> OnPostUpdateStatusAsync(int orderId, OrderStatus status)
    {
        if (!await _permissions.HasPermissionAsync(User, AppPermissions.OrdersUpdateStatus))
            return Forbid();

        var order = await _db.Orders.FindAsync(orderId);
        if (order is not null)
        {
            order.Status = status;
            if (status is OrderStatus.Paid or OrderStatus.Processing or OrderStatus.Shipped or OrderStatus.Delivered)
            {
                order.PaymentStatus = PaymentStatus.Paid;
            }
            await _db.SaveChangesAsync();
        }
        return RedirectToPage();
    }
}
