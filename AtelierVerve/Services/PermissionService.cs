using System.Security.Claims;
using AtelierVerve.Data;
using AtelierVerve.Models;
using Microsoft.EntityFrameworkCore;

namespace AtelierVerve.Services;

public class PermissionService
{
    private readonly ApplicationDbContext _db;

    public PermissionService(ApplicationDbContext db)
    {
        _db = db;
    }

    public async Task<HashSet<string>> GetGrantedPermissionsAsync(ClaimsPrincipal user)
    {
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (user.Identity?.IsAuthenticated != true)
            return result;

        if (user.IsInRole("SuperAdmin"))
        {
            foreach (var p in AppPermissions.All)
                result.Add(p.Key);
            return result;
        }

        var userRoles = user.Claims
            .Where(c => c.Type == ClaimTypes.Role)
            .Select(c => c.Value)
            .ToList();

        if (userRoles.Count == 0)
            return result;

        var granted = await _db.RolePermissions
            .Where(rp => userRoles.Contains(rp.RoleName) && rp.IsGranted)
            .Select(rp => rp.PermissionKey)
            .ToListAsync();

        foreach (var key in granted)
            result.Add(key);

        return result;
    }

    public async Task<bool> HasPermissionAsync(ClaimsPrincipal user, string permissionKey)
    {
        if (user.Identity?.IsAuthenticated != true)
            return false;

        if (user.IsInRole("SuperAdmin"))
            return true;

        var granted = await GetGrantedPermissionsAsync(user);
        return granted.Contains(permissionKey);
    }
}
