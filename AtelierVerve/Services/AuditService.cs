using System.Security.Claims;
using AtelierVerve.Data;
using AtelierVerve.Models;

namespace AtelierVerve.Services;

public class AuditService
{
    private readonly ApplicationDbContext _db;

    public AuditService(ApplicationDbContext db)
    {
        _db = db;
    }

    public async Task LogAsync(ClaimsPrincipal user, string action, string entityType, string? entityId, string details)
    {
        var email = user.FindFirstValue(ClaimTypes.Email)
            ?? user.Identity?.Name
            ?? "system";

        _db.AdminAuditLogs.Add(new AdminAuditLog
        {
            ActorEmail = email,
            Action = action,
            EntityType = entityType,
            EntityId = entityId,
            Details = details.Length > 580 ? details[..580] : details,
            CreatedAt = DateTime.UtcNow
        });

        await _db.SaveChangesAsync();
    }
}
