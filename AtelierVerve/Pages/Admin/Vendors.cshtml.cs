using System.Security.Claims;
using AtelierVerve.Data;
using AtelierVerve.Models;
using AtelierVerve.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace AtelierVerve.Pages.Admin;

public class VendorsModel : PageModel
{
    private readonly ApplicationDbContext _db;
    private readonly PermissionService _permissions;
    private readonly AuditService _audit;
    private readonly EmailService _emails;
    private readonly IWebHostEnvironment _env;

    public VendorsModel(
        ApplicationDbContext db,
        PermissionService permissions,
        AuditService audit,
        EmailService emails,
        IWebHostEnvironment env)
    {
        _db = db;
        _permissions = permissions;
        _audit = audit;
        _emails = emails;
        _env = env;
    }

    public List<VendorProfile> Vendors { get; set; } = new();
    public List<VendorOrder> PendingEscrows { get; set; } = new();
    public List<AgentProfile> Agents { get; set; } = new();
    public List<AgentCommissionOrder> PendingAgentCommissions { get; set; } = new();

    [TempData]
    public string? StatusMessage { get; set; }

    public async Task<IActionResult> OnGetAsync()
    {
        if (!await _permissions.HasPermissionAsync(User, AppPermissions.VendorsApprove))
            return Forbid();

        Vendors = await _db.VendorProfiles
            .Include(v => v.User)
            .Include(v => v.Products)
            .OrderBy(v => v.Status)
            .ThenByDescending(v => v.CreatedAt)
            .ToListAsync();

        PendingEscrows = await _db.VendorOrders
            .Include(vo => vo.Vendor)
            .Where(vo => vo.EscrowStatus == EscrowStatus.HeldInEscrow)
            .OrderByDescending(vo => vo.CreatedAt)
            .Take(30)
            .ToListAsync();

        Agents = await _db.AgentProfiles
            .Include(a => a.User)
            .Include(a => a.CommissionOrders)
            .OrderBy(a => a.Status)
            .ThenByDescending(a => a.CreatedAt)
            .ToListAsync();

        PendingAgentCommissions = await _db.AgentCommissionOrders
            .Include(c => c.Agent)
            .Where(c => c.Status == CommissionStatus.HeldUntilDelivery)
            .OrderByDescending(c => c.CreatedAt)
            .Take(30)
            .ToListAsync();

        return Page();
    }

    public async Task<IActionResult> OnPostReviewAgentAsync(int agentId, AgentVerificationStatus decision)
    {
        if (!await _permissions.HasPermissionAsync(User, AppPermissions.VendorsApprove))
            return Forbid();

        var ag = await _db.AgentProfiles.FindAsync(agentId);
        if (ag is not null)
        {
            ag.Status = decision;
            await _db.SaveChangesAsync();
            await _audit.LogAsync(User, "ReviewAgent", "AgentProfile", ag.AgentCode, $"{ag.FullName} -> {decision}");
            StatusMessage = $"Updated Sales Agent {ag.FullName} ({ag.AgentCode}) to {decision}.";
        }
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostReleaseAgentCommissionAsync(int commissionId)
    {
        if (!await _permissions.HasPermissionAsync(User, AppPermissions.VendorsApprove))
            return Forbid();

        var comm = await _db.AgentCommissionOrders.Include(c => c.Agent).FirstOrDefaultAsync(c => c.Id == commissionId);
        if (comm is not null && comm.Status == CommissionStatus.HeldUntilDelivery)
        {
            comm.Status = CommissionStatus.AvailableForPayout;
            await _db.SaveChangesAsync();
            await _audit.LogAsync(User, "ReleaseAgentCommission", "AgentCommissionOrder", comm.OrderNumber, $"Released ${comm.CommissionAmount:N2} to {comm.Agent?.AgentCode}");
            StatusMessage = $"Released ${comm.CommissionAmount:N2} commission to {comm.Agent?.FullName}.";
        }
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostReviewAsync(int vendorId, VendorVerificationStatus decision, string? reviewNotes)
    {
        if (!await _permissions.HasPermissionAsync(User, AppPermissions.VendorsApprove))
            return Forbid();

        var vendor = await _db.VendorProfiles.Include(v => v.User).FirstOrDefaultAsync(v => v.Id == vendorId);
        if (vendor is null) return NotFound();

        vendor.Status = decision;
        vendor.ReviewNotes = reviewNotes?.Trim();
        vendor.ReviewedByEmail = User.FindFirstValue(ClaimTypes.Email) ?? User.Identity?.Name;
        vendor.ReviewedAt = DateTime.UtcNow;

        await _db.SaveChangesAsync();
        await _audit.LogAsync(User, "ReviewVendorKyb", "VendorProfile", vendor.Slug, $"{vendor.BusinessName} -> {decision}");

        if (!string.IsNullOrEmpty(vendor.User?.Email))
        {
            await _emails.SendAsync(
                vendor.User.Email,
                $"AtelierVerve Vendor Status: {decision}",
                $"<p>Your partner profile <strong>{vendor.BusinessName}</strong> has been updated to <strong>{decision}</strong>.</p><p>{vendor.ReviewNotes}</p>");
        }

        StatusMessage = $"Updated {vendor.BusinessName} KYB status to {decision}.";
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostReleaseEscrowAsync(int subOrderId)
    {
        if (!await _permissions.HasPermissionAsync(User, AppPermissions.VendorsApprove))
            return Forbid();

        var sub = await _db.VendorOrders.Include(vo => vo.Vendor).FirstOrDefaultAsync(vo => vo.Id == subOrderId);
        if (sub is not null && sub.EscrowStatus == EscrowStatus.HeldInEscrow)
        {
            sub.EscrowStatus = EscrowStatus.Released;
            sub.FulfillmentStatus = OrderStatus.Delivered;
            sub.DeliveredAt ??= DateTime.UtcNow;
            sub.ReleasedAt = DateTime.UtcNow;
            await _db.SaveChangesAsync();
            await _audit.LogAsync(User, "ReleaseVendorEscrow", "VendorOrder", sub.OrderNumber, $"Released ${sub.NetVendorPayout:N2} to {sub.Vendor?.BusinessName}");
            StatusMessage = $"Released ${sub.NetVendorPayout:N2} escrow payout to {sub.Vendor?.BusinessName}.";
        }
        return RedirectToPage();
    }

    public async Task<IActionResult> OnGetDownloadDocAsync(int vendorId)
    {
        if (!await _permissions.HasPermissionAsync(User, AppPermissions.VendorsApprove))
            return Forbid();

        var vendor = await _db.VendorProfiles.FindAsync(vendorId);
        if (vendor is null || string.IsNullOrEmpty(vendor.KybDocumentPath))
            return NotFound();

        var path = Path.Combine(_env.ContentRootPath, "PrivateKybDocs", Path.GetFileName(vendor.KybDocumentPath));
        if (!System.IO.File.Exists(path)) return NotFound();

        var bytes = await System.IO.File.ReadAllBytesAsync(path);
        return File(bytes, "application/octet-stream", vendor.KybDocumentOriginalName ?? vendor.KybDocumentPath);
    }
}
