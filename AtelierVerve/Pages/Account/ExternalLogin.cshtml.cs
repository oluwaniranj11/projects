using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using AtelierVerve.Data;
using AtelierVerve.Models;
using AtelierVerve.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace AtelierVerve.Pages.Account;

[AllowAnonymous]
public class ExternalLoginModel : PageModel
{
    private readonly SignInManager<ApplicationUser> _signInManager;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly ApplicationDbContext _db;
    private readonly IConfiguration _config;
    private readonly CartService _cart;

    private static readonly string[] AdminRoles = { "SuperAdmin", "Admin", "Manager" };
    private static readonly string[] AllowedSocialRoles = { "Customer", "Agent", "Vendor" };

    public ExternalLoginModel(
        SignInManager<ApplicationUser> signInManager,
        UserManager<ApplicationUser> userManager,
        ApplicationDbContext db,
        IConfiguration config,
        CartService cart)
    {
        _signInManager = signInManager;
        _userManager = userManager;
        _db = db;
        _config = config;
        _cart = cart;
    }

    [BindProperty(SupportsGet = true)]
    public string Provider { get; set; } = "Google";

    [BindProperty(SupportsGet = true)]
    public string Role { get; set; } = "Customer";

    [BindProperty(SupportsGet = true)]
    public string? ReturnUrl { get; set; }

    [BindProperty]
    public SandboxInput Input { get; set; } = new();

    public bool IsLiveProviderConfigured { get; set; }

    public class SandboxInput
    {
        [Required, EmailAddress]
        public string Email { get; set; } = string.Empty;

        [Required, MaxLength(120)]
        public string FullName { get; set; } = string.Empty;

        [Required]
        public string Role { get; set; } = "Customer";
    }

    public IActionResult OnGet(string? provider = null, string? role = null, string? returnUrl = null)
    {
        Provider = NormalizeProvider(provider ?? Provider);
        Role = NormalizeRole(role ?? Role);
        ReturnUrl = returnUrl;

        IsLiveProviderConfigured = IsProviderConfigured(Provider);
        if (IsLiveProviderConfigured)
        {
            var redirectUrl = Url.Page("./ExternalLogin", pageHandler: "Callback", values: new { role = Role, returnUrl = ReturnUrl });
            var props = _signInManager.ConfigureExternalAuthenticationProperties(Provider, redirectUrl);
            return new ChallengeResult(Provider, props);
        }

        Input.Role = Role;
        Input.Email = Provider == "Apple" ? "sophia.apple@icloud.com" : "david.google@gmail.com";
        Input.FullName = Provider == "Apple" ? "Sophia Williams" : "David Adeyemi";
        return Page();
    }

    public async Task<IActionResult> OnGetCallbackAsync(string? role = null, string? returnUrl = null, string? remoteError = null)
    {
        if (!string.IsNullOrEmpty(remoteError))
        {
            ModelState.AddModelError(string.Empty, $"External provider error: {remoteError}");
            return Page();
        }

        var info = await _signInManager.GetExternalLoginInfoAsync();
        if (info is null)
            return RedirectToPage("./Login");

        var email = info.Principal.FindFirstValue(ClaimTypes.Email);
        var name = info.Principal.FindFirstValue(ClaimTypes.Name) ?? email ?? "Atelier User";
        if (string.IsNullOrWhiteSpace(email))
        {
            ModelState.AddModelError(string.Empty, "External provider did not return an email address.");
            return Page();
        }

        return await CompleteSocialSignInAsync(info.LoginProvider, info.ProviderKey, email, name, NormalizeRole(role));
    }

    public async Task<IActionResult> OnPostSandboxAsync()
    {
        Provider = NormalizeProvider(Provider);
        Role = NormalizeRole(Input.Role);

        if (!ModelState.IsValid)
            return Page();

        var providerKey = $"sandbox-{Provider.ToLowerInvariant()}-{Input.Email.Trim().ToLowerInvariant()}";
        return await CompleteSocialSignInAsync(Provider, providerKey, Input.Email.Trim(), Input.FullName.Trim(), Role);
    }

    private async Task<IActionResult> CompleteSocialSignInAsync(string provider, string providerKey, string email, string fullName, string intendedRole)
    {
        var user = await _userManager.FindByEmailAsync(email);
        if (user is not null)
        {
            var roles = await _userManager.GetRolesAsync(user);
            if (roles.Any(r => AdminRoles.Contains(r, StringComparer.OrdinalIgnoreCase)))
            {
                ModelState.AddModelError(string.Empty, "Administrator accounts (SuperAdmin, Admin, Manager) are blocked from Google/Apple social login. Please sign in with email, password, and 2FA.");
                return Page();
            }

            // Ensure external login mapping exists
            var existingLogins = await _userManager.GetLoginsAsync(user);
            if (!existingLogins.Any(l => l.LoginProvider == provider && l.ProviderKey == providerKey))
            {
                await _userManager.AddLoginAsync(user, new UserLoginInfo(provider, providerKey, provider));
            }

            if (!user.EmailConfirmed)
            {
                user.EmailConfirmed = true;
                await _userManager.UpdateAsync(user);
            }

            await _signInManager.SignInAsync(user, isPersistent: true);
            await _cart.MergeGuestCartAsync(user.Id);

            // Check if onboarding for their role is complete
            return await RedirectAfterSocialLoginAsync(user, roles.FirstOrDefault() ?? intendedRole);
        }

        // Create new user with verified email from Google/Apple
        user = new ApplicationUser
        {
            UserName = email,
            Email = email,
            FullName = fullName,
            EmailConfirmed = true
        };

        var createRes = await _userManager.CreateAsync(user);
        if (!createRes.Succeeded)
        {
            foreach (var err in createRes.Errors) ModelState.AddModelError(string.Empty, err.Description);
            return Page();
        }

        await _userManager.AddToRoleAsync(user, intendedRole);
        await _userManager.AddLoginAsync(user, new UserLoginInfo(provider, providerKey, provider));
        await _signInManager.SignInAsync(user, isPersistent: true);
        await _cart.MergeGuestCartAsync(user.Id);

        // Always send newly signed-up social users to progressive severity-based onboarding!
        return RedirectToPage("/Account/CompleteOnboarding", new { role = intendedRole, provider });
    }

    private async Task<IActionResult> RedirectAfterSocialLoginAsync(ApplicationUser user, string role)
    {
        if (role.Equals("Vendor", StringComparison.OrdinalIgnoreCase))
        {
            var hasVendor = await _db.VendorProfiles.AnyAsync(v => v.UserId == user.Id);
            return hasVendor ? RedirectToPage("/Vendor/Index") : RedirectToPage("/Account/CompleteOnboarding", new { role = "Vendor", provider = Provider });
        }
        if (role.Equals("Agent", StringComparison.OrdinalIgnoreCase))
        {
            var hasAgent = await _db.AgentProfiles.AnyAsync(a => a.UserId == user.Id);
            return hasAgent ? RedirectToPage("/Agents/Index") : RedirectToPage("/Account/CompleteOnboarding", new { role = "Agent", provider = Provider });
        }

        if (string.IsNullOrWhiteSpace(user.DefaultShippingAddress))
        {
            return RedirectToPage("/Account/CompleteOnboarding", new { role = "Customer", provider = Provider });
        }
        return RedirectToPage("/Account/Dashboard");
    }

    private bool IsProviderConfigured(string provider) => provider switch
    {
        "Google" => !string.IsNullOrWhiteSpace(_config["Authentication:Google:ClientId"]) && !string.IsNullOrWhiteSpace(_config["Authentication:Google:ClientSecret"]),
        "Apple" => !string.IsNullOrWhiteSpace(_config["Authentication:Apple:ClientId"]) && !string.IsNullOrWhiteSpace(_config["Authentication:Apple:ClientSecret"]),
        _ => false
    };

    private static string NormalizeProvider(string? p) =>
        p?.Trim().Equals("Apple", StringComparison.OrdinalIgnoreCase) == true ? "Apple" : "Google";

    private static string NormalizeRole(string? r) =>
        AllowedSocialRoles.FirstOrDefault(x => x.Equals(r?.Trim(), StringComparison.OrdinalIgnoreCase)) ?? "Customer";
}
