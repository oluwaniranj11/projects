using System.ComponentModel.DataAnnotations;
using AtelierVerve.Data;
using AtelierVerve.Models;
using AtelierVerve.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace AtelierVerve.Pages.Agents;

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
    public AgentRegisterInput Input { get; set; } = new();

    [BindProperty]
    public IFormFile? IdDocument { get; set; }

    public class AgentRegisterInput
    {
        [Required, MaxLength(120)]
        [Display(Name = "Full Name")]
        public string FullName { get; set; } = string.Empty;

        [Required, EmailAddress]
        public string Email { get; set; } = string.Empty;

        [Required, MinLength(8), DataType(DataType.Password)]
        [Display(Name = "Password (min 8 chars, upper, lower & digit)")]
        public string Password { get; set; } = string.Empty;

        [Required, MaxLength(40)]
        [Display(Name = "WhatsApp / Phone Number")]
        public string PhoneNumber { get; set; } = string.Empty;

        [Required, MaxLength(100)]
        public string City { get; set; } = string.Empty;

        [Required, MaxLength(80)]
        public string Country { get; set; } = "Nigeria";

        [Required, MaxLength(100)]
        [Display(Name = "Payout Bank Name")]
        public string BankName { get; set; } = string.Empty;

        [Required, MaxLength(140)]
        [Display(Name = "Account Holder Name")]
        public string BankAccountName { get; set; } = string.Empty;

        [Required, StringLength(4, MinimumLength = 4)]
        [Display(Name = "Account Last 4 Digits")]
        public string BankAccountLast4 { get; set; } = string.Empty;
    }

    public IActionResult OnGet()
    {
        if (User.Identity?.IsAuthenticated == true && User.IsInRole("Agent"))
            return RedirectToPage("/Agents/Index");
        return Page();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        var pwd = Input.Password ?? string.Empty;
        if (pwd.Length < 8 || !pwd.Any(char.IsUpper) || !pwd.Any(char.IsLower) || !pwd.Any(char.IsDigit))
        {
            ModelState.AddModelError("Input.Password", "Password must be 8+ characters with uppercase, lowercase, and a number.");
        }

        if (!ModelState.IsValid) return Page();

        var email = Input.Email.Trim();
        if (await _userManager.FindByEmailAsync(email) is not null)
        {
            ModelState.AddModelError("Input.Email", "An account with this email already exists.");
            return Page();
        }

        string? savedDoc = null;
        string? origName = null;
        if (IdDocument is not null && IdDocument.Length > 0)
        {
            var ext = Path.GetExtension(IdDocument.FileName).ToLowerInvariant();
            if (ext is ".pdf" or ".jpg" or ".jpeg" or ".png" or ".webp")
            {
                var dir = Path.Combine(_env.ContentRootPath, "PrivateKybDocs");
                Directory.CreateDirectory(dir);
                savedDoc = $"agent-id-{Guid.NewGuid():N}{ext}";
                origName = Path.GetFileName(IdDocument.FileName);
                await using var stream = System.IO.File.Create(Path.Combine(dir, savedDoc));
                await IdDocument.CopyToAsync(stream);
            }
        }

        var user = new ApplicationUser
        {
            UserName = email,
            Email = email,
            FullName = Input.FullName.Trim(),
            PhoneNumber = Input.PhoneNumber.Trim(),
            City = Input.City.Trim(),
            Country = Input.Country.Trim(),
            EmailConfirmed = true
        };

        var res = await _userManager.CreateAsync(user, pwd);
        if (!res.Succeeded)
        {
            foreach (var err in res.Errors) ModelState.AddModelError(string.Empty, err.Description);
            return Page();
        }

        await _userManager.AddToRoleAsync(user, "Agent");

        var firstWord = new string(Input.FullName.Where(char.IsLetter).Take(4).ToArray()).ToUpperInvariant();
        if (string.IsNullOrEmpty(firstWord)) firstWord = "AGNT";
        var code = $"AGT-{firstWord}{Random.Shared.Next(10, 99)}";
        while (await _db.AgentProfiles.AnyAsync(a => a.AgentCode == code))
        {
            code = $"AGT-{firstWord}{Random.Shared.Next(100, 999)}";
        }

        var profile = new AgentProfile
        {
            UserId = user.Id,
            AgentCode = code,
            FullName = Input.FullName.Trim(),
            PhoneNumber = Input.PhoneNumber.Trim(),
            City = Input.City.Trim(),
            Country = Input.Country.Trim(),
            BankName = Input.BankName.Trim(),
            BankAccountName = Input.BankAccountName.Trim(),
            BankAccountLast4 = Input.BankAccountLast4.Trim(),
            IdDocumentPath = savedDoc,
            IdDocumentOriginalName = origName,
            CommissionRatePercent = 5.00m,
            Status = AgentVerificationStatus.PendingReview
        };

        _db.AgentProfiles.Add(profile);
        await _db.SaveChangesAsync();

        await _emails.SendAsync(
            user.Email!,
            $"Welcome to AtelierVerve Agents — Code {code}",
            $"<p>Hello {Input.FullName},</p><p>Your Sales Agent referral code is <strong>{code}</strong>. Complete 2FA setup to unlock your Sales Agent Hub.</p>");

        await _signInManager.SignInAsync(user, isPersistent: false);
        return RedirectToPage("/Account/Security", new { returnUrl = "/Agents", onboarding = true });
    }
}
