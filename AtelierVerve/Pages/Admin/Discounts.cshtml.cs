using System.ComponentModel.DataAnnotations;
using AtelierVerve.Data;
using AtelierVerve.Models;
using AtelierVerve.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace AtelierVerve.Pages.Admin;

public class DiscountsModel : PageModel
{
    private readonly ApplicationDbContext _db;
    private readonly PermissionService _permissions;
    private readonly MarginIntelligenceService _margins;
    private readonly AuditService _audit;

    public DiscountsModel(ApplicationDbContext db, PermissionService permissions, MarginIntelligenceService margins, AuditService audit)
    {
        _db = db;
        _permissions = permissions;
        _margins = margins;
        _audit = audit;
    }

    public List<DiscountCode> Discounts { get; set; } = new();
    public PromoSafetyEvaluation? LastEvaluation { get; set; }

    [BindProperty]
    public DiscountInput Input { get; set; } = new();

    [TempData]
    public string? StatusMessage { get; set; }

    public class DiscountInput
    {
        [Required, MaxLength(40)]
        public string Code { get; set; } = string.Empty;

        [MaxLength(180)]
        public string Description { get; set; } = string.Empty;

        public DiscountType Type { get; set; } = DiscountType.Percentage;

        [Range(0, 100000)]
        public decimal Value { get; set; } = 15m;

        [Range(0, 100000)]
        public decimal MinOrderAmount { get; set; }

        public int? MaxUses { get; set; }
        public bool OverrideMarginGuardrail { get; set; }
    }

    public async Task<IActionResult> OnGetAsync()
    {
        if (!await _permissions.HasPermissionAsync(User, AppPermissions.DiscountsManage))
            return Forbid();

        Discounts = await _db.DiscountCodes.OrderByDescending(d => d.CreatedAt).ToListAsync();
        return Page();
    }

    public async Task<IActionResult> OnPostCreateAsync()
    {
        if (!await _permissions.HasPermissionAsync(User, AppPermissions.DiscountsManage))
            return Forbid();

        if (!ModelState.IsValid)
        {
            Discounts = await _db.DiscountCodes.OrderByDescending(d => d.CreatedAt).ToListAsync();
            return Page();
        }

        var code = Input.Code.Trim().ToUpperInvariant();
        if (await _db.DiscountCodes.AnyAsync(d => d.Code == code))
        {
            ModelState.AddModelError(string.Empty, $"Promo code '{code}' already exists.");
            Discounts = await _db.DiscountCodes.OrderByDescending(d => d.CreatedAt).ToListAsync();
            return Page();
        }

        var safety = await _margins.EvaluatePromoSafetyAsync(Input.Type, Input.Value, Input.MinOrderAmount);
        LastEvaluation = safety;

        if (!safety.IsSafeForAllProducts && (!Input.OverrideMarginGuardrail || !User.IsInRole("SuperAdmin")))
        {
            ModelState.AddModelError(string.Empty, $"Margin Guardrail Blocked '{code}': {safety.SummaryMessage} Raise Min Subtotal or have a SuperAdmin override.");
            Discounts = await _db.DiscountCodes.OrderByDescending(d => d.CreatedAt).ToListAsync();
            return Page();
        }

        _db.DiscountCodes.Add(new DiscountCode
        {
            Code = code,
            Description = string.IsNullOrWhiteSpace(Input.Description) ? $"{Input.Type} promo" : Input.Description.Trim(),
            Type = Input.Type,
            Value = Input.Value,
            MinOrderAmount = Input.MinOrderAmount,
            MaxUses = Input.MaxUses,
            IsActive = true
        });
        await _db.SaveChangesAsync();
        await _audit.LogAsync(User, "CreateDiscount", "DiscountCode", code, $"{Input.Type} {Input.Value} (Override={Input.OverrideMarginGuardrail})");
        StatusMessage = $"Created promo code {code}. {safety.SummaryMessage}";
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostToggleAsync(int id)
    {
        if (!await _permissions.HasPermissionAsync(User, AppPermissions.DiscountsManage))
            return Forbid();

        var d = await _db.DiscountCodes.FindAsync(id);
        if (d is not null)
        {
            d.IsActive = !d.IsActive;
            await _db.SaveChangesAsync();
            await _audit.LogAsync(User, "ToggleDiscount", "DiscountCode", d.Code, $"IsActive={d.IsActive}");
        }
        return RedirectToPage();
    }
}
