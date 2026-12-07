using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using AtelierVerve.Data;
using AtelierVerve.Models;
using AtelierVerve.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace AtelierVerve.Pages.Admin;

public class UsersModel : PageModel
{
    private readonly ApplicationDbContext _db;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly RoleManager<IdentityRole> _roleManager;
    private readonly PermissionService _permissions;

    public UsersModel(
        ApplicationDbContext db,
        UserManager<ApplicationUser> userManager,
        RoleManager<IdentityRole> roleManager,
        PermissionService permissions)
    {
        _db = db;
        _userManager = userManager;
        _roleManager = roleManager;
        _permissions = permissions;
    }

    public record UserRow(
        string Id,
        string FullName,
        string Email,
        string PrimaryRole,
        List<string> Roles,
        int OrderCount,
        DateTime CreatedAt
    );

    public List<UserRow> Users { get; set; } = new();
    public List<string> AvailableRoles { get; set; } = new();
    public Dictionary<string, bool> PermissionMatrix { get; set; } = new();
    public bool CanManageUsers { get; set; }
    public bool CanManagePermissions { get; set; }

    [TempData]
    public string? StatusMessage { get; set; }

    [TempData]
    public string? ErrorMessage { get; set; }

    [BindProperty]
    public NewUserInput NewUser { get; set; } = new();

    public class NewUserInput
    {
        [Required, MaxLength(120)]
        public string FullName { get; set; } = string.Empty;

        [Required, EmailAddress]
        public string Email { get; set; } = string.Empty;

        [Required, MinLength(6)]
        public string Password { get; set; } = string.Empty;

        [Required]
        public string Role { get; set; } = "Manager";
    }

    public async Task<IActionResult> OnGetAsync()
    {
        CanManageUsers = await _permissions.HasPermissionAsync(User, AppPermissions.UsersManage);
        CanManagePermissions = await _permissions.HasPermissionAsync(User, AppPermissions.RolesManagePermissions);

        if (!CanManageUsers && !CanManagePermissions)
            return Forbid();

        await LoadStateAsync();
        return Page();
    }

    public async Task<IActionResult> OnPostAssignRoleAsync(string userId, string roleName)
    {
        if (!await _permissions.HasPermissionAsync(User, AppPermissions.UsersManage))
            return Forbid();

        if (!await _roleManager.RoleExistsAsync(roleName))
        {
            ErrorMessage = $"Role '{roleName}' does not exist.";
            return RedirectToPage();
        }

        var target = await _userManager.FindByIdAsync(userId);
        if (target is null)
        {
            ErrorMessage = "User not found.";
            return RedirectToPage();
        }

        var currentUserId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        var currentRoles = await _userManager.GetRolesAsync(target);

        if (target.Id == currentUserId && currentRoles.Contains("SuperAdmin") && roleName != "SuperAdmin")
        {
            ErrorMessage = "You cannot demote your own SuperAdmin account.";
            return RedirectToPage();
        }

        if (currentRoles.Contains("SuperAdmin") && roleName != "SuperAdmin")
        {
            var superAdmins = await _userManager.GetUsersInRoleAsync("SuperAdmin");
            if (superAdmins.Count <= 1)
            {
                ErrorMessage = "At least one SuperAdmin account must remain in the system.";
                return RedirectToPage();
            }
        }

        await _userManager.RemoveFromRolesAsync(target, currentRoles);
        await _userManager.AddToRoleAsync(target, roleName);

        StatusMessage = $"Updated {target.FullName} to role {roleName}.";
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostCreateUserAsync()
    {
        CanManageUsers = await _permissions.HasPermissionAsync(User, AppPermissions.UsersManage);
        CanManagePermissions = await _permissions.HasPermissionAsync(User, AppPermissions.RolesManagePermissions);

        if (!CanManageUsers)
            return Forbid();

        if (!ModelState.IsValid)
        {
            await LoadStateAsync();
            return Page();
        }

        if (!await _roleManager.RoleExistsAsync(NewUser.Role))
        {
            ErrorMessage = $"Role '{NewUser.Role}' does not exist.";
            return RedirectToPage();
        }

        var user = new ApplicationUser
        {
            UserName = NewUser.Email.Trim(),
            Email = NewUser.Email.Trim(),
            FullName = NewUser.FullName.Trim(),
            EmailConfirmed = true
        };

        var result = await _userManager.CreateAsync(user, NewUser.Password);
        if (!result.Succeeded)
        {
            ErrorMessage = string.Join(" ", result.Errors.Select(e => e.Description));
            return RedirectToPage();
        }

        await _userManager.AddToRoleAsync(user, NewUser.Role);
        StatusMessage = $"Created {user.FullName} ({user.Email}) with role {NewUser.Role}.";
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostDeleteUserAsync(string userId)
    {
        if (!await _permissions.HasPermissionAsync(User, AppPermissions.UsersManage))
            return Forbid();

        var currentUserId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (userId == currentUserId)
        {
            ErrorMessage = "You cannot delete your currently signed-in account.";
            return RedirectToPage();
        }

        var target = await _userManager.FindByIdAsync(userId);
        if (target is null)
        {
            ErrorMessage = "User not found.";
            return RedirectToPage();
        }

        if (await _userManager.IsInRoleAsync(target, "SuperAdmin"))
        {
            var superAdmins = await _userManager.GetUsersInRoleAsync("SuperAdmin");
            if (superAdmins.Count <= 1)
            {
                ErrorMessage = "Cannot delete the last remaining SuperAdmin.";
                return RedirectToPage();
            }
        }

        await _userManager.DeleteAsync(target);
        StatusMessage = $"Removed user {target.Email}.";
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostSavePermissionsAsync(List<string>? granted)
    {
        if (!await _permissions.HasPermissionAsync(User, AppPermissions.RolesManagePermissions))
            return Forbid();

        var grantedSet = (granted ?? new List<string>()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var rows = await _db.RolePermissions.ToListAsync();

        foreach (var row in rows)
        {
            if (row.RoleName.Equals("SuperAdmin", StringComparison.OrdinalIgnoreCase))
            {
                row.IsGranted = true; // SuperAdmin always retains all permissions
            }
            else
            {
                row.IsGranted = grantedSet.Contains($"{row.RoleName}|{row.PermissionKey}");
            }
        }

        await _db.SaveChangesAsync();
        StatusMessage = "Role permission matrix saved to database.";
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostResetPermissionsAsync()
    {
        if (!await _permissions.HasPermissionAsync(User, AppPermissions.RolesManagePermissions))
            return Forbid();

        var rows = await _db.RolePermissions.ToListAsync();
        foreach (var row in rows)
        {
            row.IsGranted = AppPermissions.IsDefaultGranted(row.RoleName, row.PermissionKey);
        }

        await _db.SaveChangesAsync();
        StatusMessage = "Restored default permissions for all roles.";
        return RedirectToPage();
    }

    private async Task LoadStateAsync()
    {
        AvailableRoles = AppPermissions.AllRoles.ToList();

        var allUsers = await _userManager.Users
            .OrderByDescending(u => u.CreatedAt)
            .ToListAsync();

        var orderCounts = await _db.Orders
            .Where(o => o.UserId != null)
            .GroupBy(o => o.UserId!)
            .Select(g => new { UserId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.UserId, x => x.Count);

        Users = new List<UserRow>();
        foreach (var u in allUsers)
        {
            var roles = (await _userManager.GetRolesAsync(u)).ToList();
            var primary = AvailableRoles.FirstOrDefault(r => roles.Contains(r)) ?? roles.FirstOrDefault() ?? "Customer";
            Users.Add(new UserRow(
                u.Id,
                u.FullName,
                u.Email ?? string.Empty,
                primary,
                roles,
                orderCounts.GetValueOrDefault(u.Id, 0),
                u.CreatedAt
            ));
        }

        var perms = await _db.RolePermissions.ToListAsync();
        PermissionMatrix = perms.ToDictionary(
            p => $"{p.RoleName}|{p.PermissionKey}",
            p => p.IsGranted,
            StringComparer.OrdinalIgnoreCase);
    }
}
