using AtelierVerve.Data;
using AtelierVerve.Models;
using AtelierVerve.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace AtelierVerve.Pages.Admin;

public class AuditLogModel : PageModel
{
    private readonly ApplicationDbContext _db;
    private readonly PermissionService _permissions;

    public AuditLogModel(ApplicationDbContext db, PermissionService permissions)
    {
        _db = db;
        _permissions = permissions;
    }

    public List<AdminAuditLog> Logs { get; set; } = new();
    public List<EmailOutbox> Emails { get; set; } = new();

    public async Task<IActionResult> OnGetAsync()
    {
        if (!await _permissions.HasPermissionAsync(User, AppPermissions.AuditLogView))
            return Forbid();

        Logs = await _db.AdminAuditLogs.OrderByDescending(l => l.CreatedAt).Take(50).ToListAsync();
        Emails = await _db.EmailOutbox.OrderByDescending(e => e.CreatedAt).Take(30).ToListAsync();
        return Page();
    }
}
