using System.ComponentModel.DataAnnotations;
using System.Text.RegularExpressions;
using AtelierVerve.Data;
using AtelierVerve.Models;
using AtelierVerve.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace AtelierVerve.Pages.Vendor;

[AllowAnonymous]
public class RegisterModel : PageModel
{
    private readonly ApplicationDbContext _db;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly SignInManager<ApplicationUser> _signInManager;
    private readonly IWebHostEnvironment _env;
    private readonly EmailService _emails;

    public RegisterModel(
        ApplicationDbContext db,
        UserManager<ApplicationUser> userManager,
        SignInManager<ApplicationUser> signInManager,
        IWebHostEnvironment env,
        EmailService emails)
    {
        _db = db;
        _userManager = userManager;
        _signInManager = signInManager;
        _env = env;
        _emails = emails;
    }

    [BindProperty]
    public VendorRegisterInput Input { get; set; } = new();

    [BindProperty]
    public IFormFile? KybDocument { get; set; }

    public class VendorRegisterInput
    {
        [Required, MaxLength(120)]
        [Display(Name = "Representative Full Name")]
        public string FullName { get; set; } = string.Empty;

        [Required, EmailAddress]
        [Display(Name = "Business Email")]
        public string Email { get; set; } = string.Empty;

        [Required, MinLength(8), DataType(DataType.Password)]
        [Display(Name = "Password (min 8 chars, include upper, lower & digit)")]
        public string Password { get; set; } = string.Empty;

        [Required, MaxLength(140)]
        [Display(Name = "Legal Business / Industry Name")]
        public string BusinessName { get; set; } = string.Empty;

        public VendorType VendorType { get; set; } = VendorType.RetailVendor;

        [Required, MaxLength(80)]
        [Display(Name = "Business Reg. No. (CAC / EIN / VAT)")]
        public string RegistrationNumber { get; set; } = string.Empty;

        [MaxLength(60)]
        [Display(Name = "Tax ID (optional)")]
        public string? TaxId { get; set; }

        [Required, MaxLength(40)]
        [Display(Name = "Verified Contact Phone")]
        public string ContactPhone { get; set; } = string.Empty;

        [Required, MaxLength(100)]
        [Display(Name = "Warehouse / Dispatch City")]
        public string WarehouseCity { get; set; } = string.Empty;

        [Required, MaxLength(80)]
        [Display(Name = "Country")]
        public string WarehouseCountry { get; set; } = string.Empty;

        [Required, MaxLength(100)]
        [Display(Name = "Payout Bank Name")]
        public string BankName { get; set; } = string.Empty;

        [Required, MaxLength(140)]
        [Display(Name = "Bank Account Legal Name")]
        public string BankAccountName { get; set; } = string.Empty;

        [Required, StringLength(4, MinimumLength = 4, ErrorMessage = "Enter last 4 digits of bank account.")]
        [Display(Name = "Bank Account Last 4 Digits")]
        public string BankAccountLast4 { get; set; } = string.Empty;
    }

    public async Task<IActionResult> OnGetAsync()
    {
        if (User.Identity?.IsAuthenticated == true && User.IsInRole("Vendor"))
            return RedirectToPage("/Vendor/Index");
        return Page();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        // Strict Vendor Password Rule: min 8, upper, lower, digit
        var pwd = Input.Password ?? string.Empty;
        if (pwd.Length < 8 || !pwd.Any(char.IsUpper) || !pwd.Any(char.IsLower) || !pwd.Any(char.IsDigit))
        {
            ModelState.AddModelError("Input.Password", "Vendor accounts require at least 8 characters with uppercase, lowercase, and a digit.");
        }

        if (KybDocument is null || KybDocument.Length == 0)
        {
            ModelState.AddModelError(string.Empty, "Please upload a Business Registration or Government ID document (PDF, JPG, PNG) for KYB verification.");
        }

        if (!ModelState.IsValid) return Page();

        var email = Input.Email.Trim();
        var existingUser = await _userManager.FindByEmailAsync(email);
        if (existingUser is not null)
        {
            ModelState.AddModelError("Input.Email", "An account with this email already exists. Please sign in or use a dedicated vendor email.");
            return Page();
        }

        // Save KYB Document strictly OUTSIDE wwwroot/
        var ext = Path.GetExtension(KybDocument!.FileName).ToLowerInvariant();
        if (ext is not (".pdf" or ".jpg" or ".jpeg" or ".png" or ".webp"))
        {
            ModelState.AddModelError(string.Empty, "KYB document must be PDF, JPG, PNG, or WEBP.");
            return Page();
        }

        var kybDir = Path.Combine(_env.ContentRootPath, "PrivateKybDocs");
        Directory.CreateDirectory(kybDir);
        var safeFileName = $"kyb-{Guid.NewGuid():N}{ext}";
        var fullPath = Path.Combine(kybDir, safeFileName);
        await using (var stream = System.IO.File.Create(fullPath))
        {
            await KybDocument.CopyToAsync(stream);
        }

        var user = new ApplicationUser
        {
            UserName = email,
            Email = email,
            FullName = Input.FullName.Trim(),
            PhoneNumber = Input.ContactPhone.Trim(),
            Country = Input.WarehouseCountry.Trim(),
            EmailConfirmed = true
        };

        var res = await _userManager.CreateAsync(user, pwd);
        if (!res.Succeeded)
        {
            foreach (var err in res.Errors) ModelState.AddModelError(string.Empty, err.Description);
            return Page();
        }

        await _userManager.AddToRoleAsync(user, "Vendor");

        var baseSlug = Regex.Replace(Input.BusinessName.ToLowerInvariant().Trim(), @"[^a-z0-9\s-]", "");
        baseSlug = Regex.Replace(baseSlug, @"\s+", "-").Trim('-');
        if (string.IsNullOrEmpty(baseSlug)) baseSlug = "vendor";
        if (await _db.VendorProfiles.AnyAsync(v => v.Slug == baseSlug))
            baseSlug = $"{baseSlug}-{Random.Shared.Next(100, 999)}";

        var profile = new VendorProfile
        {
            UserId = user.Id,
            BusinessName = Input.BusinessName.Trim(),
            Slug = baseSlug,
            VendorType = Input.VendorType,
            RegistrationNumber = Input.RegistrationNumber.Trim().ToUpperInvariant(),
            TaxId = Input.TaxId?.Trim(),
            ContactPhone = Input.ContactPhone.Trim(),
            WarehouseCity = Input.WarehouseCity.Trim(),
            WarehouseCountry = Input.WarehouseCountry.Trim(),
            BankName = Input.BankName.Trim(),
            BankAccountName = Input.BankAccountName.Trim(),
            BankAccountLast4 = Input.BankAccountLast4.Trim(),
            KybDocumentPath = safeFileName,
            KybDocumentOriginalName = Path.GetFileName(KybDocument.FileName),
            Status = VendorVerificationStatus.PendingReview
        };

        _db.VendorProfiles.Add(profile);
        await _db.SaveChangesAsync();

        await _emails.SendAsync(
            user.Email!,
            "AtelierVerve Vendor Application Received (KYB Under Review)",
            $"<p>Hello {Input.FullName},</p><p>Your application for <strong>{Input.BusinessName}</strong> (Reg: {profile.RegistrationNumber}) is currently <strong>Pending Compliance Review</strong>. We also recommend enabling 2FA in Account Security.</p>");

        await _signInManager.SignInAsync(user, isPersistent: false);
        return RedirectToPage("/Account/Security", new { returnUrl = "/Vendor", onboarding = true });
    }
}
