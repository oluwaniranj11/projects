using AtelierVerve.Data;
using AtelierVerve.Models;
using AtelierVerve.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace AtelierVerve.Pages.Admin;

public class PackingSlipModel : PageModel
{
    private readonly ApplicationDbContext _db;
    private readonly PermissionService _permissions;

    public PackingSlipModel(ApplicationDbContext db, PermissionService permissions)
    {
        _db = db;
        _permissions = permissions;
    }

    public Order Order { get; set; } = default!;

    public async Task<IActionResult> OnGetAsync(string orderNumber)
    {
        if (!await _permissions.HasPermissionAsync(User, AppPermissions.OrdersViewAll))
            return Forbid();

        var order = await _db.Orders
            .Include(o => o.Items)
            .FirstOrDefaultAsync(o => o.OrderNumber == orderNumber);

        if (order is null) return NotFound();
        Order = order;
        return Page();
    }
}
