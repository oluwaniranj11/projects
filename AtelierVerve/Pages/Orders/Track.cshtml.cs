using AtelierVerve.Data;
using AtelierVerve.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace AtelierVerve.Pages.Orders;

[AllowAnonymous]
public class TrackModel : PageModel
{
    private readonly ApplicationDbContext _db;

    public TrackModel(ApplicationDbContext db)
    {
        _db = db;
    }

    [BindProperty(SupportsGet = true)]
    public string? OrderNumber { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? Email { get; set; }

    public Order? FoundOrder { get; set; }
    public bool Searched { get; set; }

    public async Task OnGetAsync()
    {
        if (string.IsNullOrWhiteSpace(OrderNumber) || string.IsNullOrWhiteSpace(Email))
            return;

        Searched = true;
        var num = OrderNumber.Trim().ToUpperInvariant();
        var em = Email.Trim().ToLowerInvariant();

        FoundOrder = await _db.Orders
            .Include(o => o.Items)
            .FirstOrDefaultAsync(o => o.OrderNumber.ToUpper() == num && o.CustomerEmail.ToLower() == em);
    }
}
