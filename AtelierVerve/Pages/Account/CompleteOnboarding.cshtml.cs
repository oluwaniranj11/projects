using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using System.Text.RegularExpressions;
using AtelierVerve.Data;
using AtelierVerve.Models;
using AtelierVerve.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace AtelierVerve.Pages.Account;

[Authorize]
public class CompleteOnboardingModel : PageModel
{
    private readonly ApplicationDbContext _db;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly IWebHostEnvironment _env;
    private readonly EmailService _emails;

    public CompleteOnboardingModel(
        ApplicationDbContext db,
        UserManager<ApplicationUser> userManager,
        IWebHostEnvironment env,
        EmailService emails)
    {
        _db = db;
        _userManager = userManager;
        _env = env;
        _emails = emails;
    }

    [BindProperty(SupportsGet = true)]
    public string Role { get; set; } = "Customer";

    [BindProperty(SupportsGet = true)]
    public string Provider { get; set; } = "Google";

    [BindProperty]
    public OnboardingInput Input { get; set; } = new();

    [BindProperty]
    public IFormFile? DocumentFile { get; set; }

    public class OnboardingInput
    {
        [Required, MaxLength(120)]
        public string FullName { get; set; } = string.Empty;

        [MaxLength(40)]
        public string? PhoneNumber { get; set; }

        // Customer shipping fields
        [MaxLength(240)]
        public string? ShippingAddress { get; set; }

        [MaxLength(100)]
        public string? City { get; set; }

        [MaxLength(30)]
        public string? PostalCode { get; set; }

        [MaxLength(80)]
        public string? Country { get; set; } = "Nigeria";

        // Vendor / Business KYB fields
        [MaxLength(140)]
        public string? BusinessName { get; set; }

        public VendorType VendorType { get; set; } = VendorType.RetailVendor;

        [MaxLength(80)]
        public string? RegistrationNumber { get; set; }

        [MaxLength(60)]
        public string? TaxId { get; set; }

        // Payout bank fields (Agent & Vendor)
        [MaxLength(100)]
        public string? BankName { get; set; }

        [MaxLength(140)]
        public string? BankAccountName { get; set; }

        [MaxLength(4)]
        public string? BankAccountLast4 { get; set; }
    }

    public async Task<IActionResult> OnGetAsync()
    {
        if (User.IsInRole("SuperAdmin") || User.IsInRole("Admin") || User.IsInRole("Manager"))
            return RedirectToPage("/Admin/Index");

        var user = await _userManager.GetUserAsync(User);
        if (user is null) return Challenge();

        if (User.IsInRole("Vendor")) Role = "Vendor";
        else if (User.IsInRole("Agent")) Role = "Agent";
        else Role = "Customer";

        Input.FullName = user.FullName;
        Input.PhoneNumber = user.PhoneNumber;
        Input.ShippingAddress = user.DefaultShippingAddress;
        Input.City = user.City;
        Input.PostalCode = user.PostalCode;
        Input.Country = user.Country ?? "Nigeria";

        return Page();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        var user = await _userManager.GetUserAsync(User);
        if (user is null) return Challenge();

        if (User.IsInRole("Vendor")) Role = "Vendor";
        else if (User.IsInRole("Agent")) Role = "Agent";
        else Role = "Customer";

        // Severity-based validation per role
        if (Role == "Agent")
        {
            if (string.IsNullOrWhiteSpace(Input.PhoneNumber)) ModelState.AddModelError("Input.PhoneNumber", "WhatsApp/Phone number is required for Sales Agents.");
            if (string.IsNullOrWhiteSpace(Input.City)) ModelState.AddModelError("Input.City", "City is required for Sales Agents.");
            if (string.IsNullOrWhiteSpace(Input.BankName)) ModelState.AddModelError("Input.BankName", "Payout bank name is required.");
            if (string.IsNullOrWhiteSpace(Input.BankAccountName)) ModelState.AddModelError("Input.BankAccountName", "Bank account holder name is required.");
            if (string.IsNullOrWhiteSpace(Input.BankAccountLast4) || Input.BankAccountLast4.Trim().Length != 4) ModelState.AddModelError("Input.BankAccountLast4", "Enter last 4 digits of payout bank account.");
        }
        else if (Role == "Vendor")
        {
            if (string.IsNullOrWhiteSpace(Input.BusinessName)) ModelState.AddModelError("Input.BusinessName", "Legal Business / Industry name is required.");
            if (string.IsNullOrWhiteSpace(Input.RegistrationNumber)) ModelState.AddModelError("Input.RegistrationNumber", "Business Registration No. (CAC/EIN/VAT) is required.");
            if (string.IsNullOrWhiteSpace(Input.PhoneNumber)) ModelState.AddModelError("Input.PhoneNumber", "Verified contact phone is required.");
            if (string.IsNullOrWhiteSpace(Input.City)) ModelState.AddModelError("Input.City", "Warehouse city is required.");
            if (string.IsNullOrWhiteSpace(Input.BankName)) ModelState.AddModelError("Input.BankName", "Payout bank name is required.");
            if (string.IsNullOrWhiteSpace(Input.BankAccountName)) ModelState.AddModelError("Input.BankAccountName", "Bank account legal name is required.");
            if (string.IsNullOrWhiteSpace(Input.BankAccountLast4) || Input.BankAccountLast4.Trim().Length != 4) ModelState.AddModelError("Input.BankAccountLast4", "Enter last 4 digits of bank account.");
            if (DocumentFile is null || DocumentFile.Length == 0) ModelState.AddModelError(string.Empty, "Business Certificate or Govt ID upload is mandatory for Vendor KYB.");
        }

        if (!ModelState.IsValid) return Page();

        user.FullName = Input.FullName.Trim();
        user.PhoneNumber = Input.PhoneNumber?.Trim();
        user.DefaultShippingAddress = Input.ShippingAddress?.Trim();
        user.City = Input.City?.Trim();
        user.PostalCode = Input.PostalCode?.Trim();
        user.Country = Input.Country?.Trim() ?? "Nigeria";
        await _userManager.UpdateAsync(user);

        string? savedDoc = null;
        string? origName = null;
        if (DocumentFile is not null && DocumentFile.Length > 0)
        {
            var ext = Path.GetExtension(DocumentFile.FileName).ToLowerInvariant();
            if (ext is not (".pdf" or ".jpg" or ".jpeg" or ".png" or ".webp"))
            {
                ModelState.AddModelError(string.Empty, "Uploaded document must be PDF, JPG, PNG, or WEBP.");
                return Page();
            }
            var dir = Path.Combine(_env.ContentRootPath, "PrivateKybDocs");
            Directory.CreateDirectory(dir);
            savedDoc = $"oauth-doc-{Guid.NewGuid():N}{ext}";
            origName = Path.GetFileName(DocumentFile.FileName);
            await using var stream = System.IO.File.Create(Path.Combine(dir, savedDoc));
            await DocumentFile.CopyToAsync(stream);
        }

        if (Role == "Agent")
        {
            if (!await _db.AgentProfiles.AnyAsync(a => a.UserId == user.Id))
            {
                var prefix = new string(user.FullName.Where(char.IsLetter).Take(4).ToArray()).ToUpperInvariant();
                if (string.IsNullOrEmpty(prefix)) prefix = "AGNT";
                var code = $"AGT-{prefix}{Random.Shared.Next(10, 99)}";
                while (await _db.AgentProfiles.AnyAsync(a => a.AgentCode == code))
                    code = $"AGT-{prefix}{Random.Shared.Next(100, 999)}";

                _db.AgentProfiles.Add(new AgentProfile
                {
                    UserId = user.Id,
                    AgentCode = code,
                    FullName = user.FullName,
                    PhoneNumber = Input.PhoneNumber!.Trim(),
                    City = Input.City!.Trim(),
                    Country = Input.Country?.Trim() ?? "Nigeria",
                    BankName = Input.BankName!.Trim(),
                    BankAccountName = Input.BankAccountName!.Trim(),
                    BankAccountLast4 = Input.BankAccountLast4!.Trim(),
                    IdDocumentPath = savedDoc,
                    IdDocumentOriginalName = origName,
                    Status = AgentVerificationStatus.PendingReview
                });
                await _db.SaveChangesAsync();
                await _emails.SendAsync(user.Email!, $"AtelierVerve Sales Agent Profile Created ({code})", $"<p>Your Sales Agent referral code is <strong>{code}</strong>.</p>");
            }
            return RedirectToPage("/Account/Security", new { returnUrl = "/Agents", onboarding = true });
        }

        if (Role == "Vendor")
        {
            if (!await _db.VendorProfiles.AnyAsync(v => v.UserId == user.Id))
            {
                var slug = Regex.Replace(Input.BusinessName!.ToLowerInvariant().Trim(), @"[^a-z0-9\s-]", "");
                slug = Regex.Replace(slug, @"\s+", "-").Trim('-');
                if (string.IsNullOrEmpty(slug)) slug = "vendor";
                if (await _db.VendorProfiles.AnyAsync(v => v.Slug == slug))
                    slug = $"{slug}-{Random.Shared.Next(100, 999)}";

                _db.VendorProfiles.Add(new VendorProfile
                {
                    UserId = user.Id,
                    BusinessName = Input.BusinessName!.Trim(),
                    Slug = slug,
                    VendorType = Input.VendorType,
                    RegistrationNumber = Input.RegistrationNumber!.Trim().ToUpperInvariant(),
                    TaxId = Input.TaxId?.Trim(),
                    ContactPhone = Input.PhoneNumber!.Trim(),
                    WarehouseCity = Input.City!.Trim(),
                    WarehouseCountry = Input.Country?.Trim() ?? "Nigeria",
                    BankName = Input.BankName!.Trim(),
                    BankAccountName = Input.BankAccountName!.Trim(),
                    BankAccountLast4 = Input.BankAccountLast4!.Trim(),
                    KybDocumentPath = savedDoc,
                    KybDocumentOriginalName = origName,
                    Status = VendorVerificationStatus.PendingReview
                });
                await _db.SaveChangesAsync();
                await _emails.SendAsync(user.Email!, "AtelierVerve Business KYB Received", $"<p>Your KYB application for <strong>{Input.BusinessName}</strong> is under review.</p>");
            }
            return RedirectToPage("/Account/Security", new { returnUrl = "/Vendor", onboarding = true });
        }

        return RedirectToPage("/Account/Dashboard");
    }
}
