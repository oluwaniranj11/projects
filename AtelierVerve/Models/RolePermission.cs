using System.ComponentModel.DataAnnotations;

namespace AtelierVerve.Models;

public class RolePermission
{
    public int Id { get; set; }

    [Required, MaxLength(60)]
    public string RoleName { get; set; } = string.Empty;

    [Required, MaxLength(80)]
    public string PermissionKey { get; set; } = string.Empty;

    public bool IsGranted { get; set; }
}

public static class AppPermissions
{
    public const string DashboardView = "Dashboard.View";
    public const string OrdersViewAll = "Orders.ViewAll";
    public const string OrdersUpdateStatus = "Orders.UpdateStatus";
    public const string CatalogView = "Catalog.View";
    public const string CatalogCreateEdit = "Catalog.CreateEdit";
    public const string CatalogDelete = "Catalog.Delete";
    public const string UsersManage = "Users.Manage";
    public const string RolesManagePermissions = "Roles.ManagePermissions";

    public static readonly IReadOnlyList<(string Key, string Label, string Description)> All = new[]
    {
        (DashboardView, "View Admin Studio", "Access the Admin Studio overview and revenue KPIs."),
        (OrdersViewAll, "View All Orders", "Inspect customer orders, addresses, and payment references."),
        (OrdersUpdateStatus, "Update Order Status", "Advance or cancel order fulfillment statuses."),
        (CatalogView, "View Catalog Admin", "Open the internal catalog and inventory management table."),
        (CatalogCreateEdit, "Create & Edit Products", "Add new products, upload images, and restock inventory."),
        (CatalogDelete, "Delete Products", "Permanently remove products from the catalog."),
        (UsersManage, "Manage Users & Roles", "View registered accounts, create staff users, and assign roles."),
        (RolesManagePermissions, "Manage Role Permissions", "Configure granular permissions for each role.")
    };

    public static readonly IReadOnlyList<string> AllRoles = new[]
    {
        "SuperAdmin",
        "Admin",
        "Manager",
        "Customer"
    };

    public static bool IsDefaultGranted(string role, string permissionKey) => role switch
    {
        "SuperAdmin" => true,
        "Admin" => permissionKey is DashboardView or OrdersViewAll or OrdersUpdateStatus or CatalogView or CatalogCreateEdit or CatalogDelete,
        "Manager" => permissionKey is DashboardView or OrdersViewAll or OrdersUpdateStatus or CatalogView or CatalogCreateEdit,
        _ => false
    };
}
