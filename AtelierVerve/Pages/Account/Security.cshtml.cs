using AtelierVerve.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace AtelierVerve.Pages.Account;

[Authorize]
public class SecurityModel : PageModel
{
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly SignInManager<ApplicationUser> _signInManager;

    public SecurityModel(UserManager<ApplicationUser> userManager, SignInManager<ApplicationUser> signInManager)
    {
        _userManager = userManager;
        _signInManager = signInManager;
    }

    public bool IsTwoFactorEnabled { get; set; }
    public string SharedKey { get; set; } = string.Empty;
    public string AuthenticatorUri { get; set; } = string.Empty;
    public string PortalUrl { get; set; } = "/Account/Dashboard";
    public string PortalLabel { get; set; } = "Back to My Dashboard";

    [BindProperty(SupportsGet = true)]
    public string? ReturnUrl { get; set; }

    [BindProperty(SupportsGet = true)]
    public bool Onboarding { get; set; }

    [BindProperty]
    public string? VerificationCode { get; set; }

    [TempData]
    public string? StatusMessage { get; set; }

    public async Task<IActionResult> OnGetAsync()
    {
        var user = await _userManager.GetUserAsync(User);
        if (user is null) return Challenge();
        await LoadKeyAsync(user);
        ResolvePortalTarget();
        return Page();
    }

    public async Task<IActionResult> OnPostEnable2faAsync()
    {
        var user = await _userManager.GetUserAsync(User);
        if (user is null) return Challenge();

        var code = (VerificationCode ?? string.Empty).Replace(" ", string.Empty).Replace("-", string.Empty);
        if (string.IsNullOrWhiteSpace(code))
        {
            ModelState.AddModelError(string.Empty, "Enter the 6-digit code from your authenticator app.");
            await LoadKeyAsync(user);
            ResolvePortalTarget();
            return Page();
        }

        var valid = await _userManager.VerifyTwoFactorTokenAsync(user, _userManager.Options.Tokens.AuthenticatorTokenProvider, code);
        if (!valid)
        {
            ModelState.AddModelError(string.Empty, "Verification code was invalid. Please try again.");
            await LoadKeyAsync(user);
            ResolvePortalTarget();
            return Page();
        }

        await _userManager.SetTwoFactorEnabledAsync(user, true);
        await _signInManager.RefreshSignInAsync(user);
        StatusMessage = "Two-Factor Authentication (TOTP) is now active on your account.";
        return RedirectToPage(new { returnUrl = ReturnUrl, onboarding = Onboarding });
    }

    public async Task<IActionResult> OnPostDisable2faAsync()
    {
        var user = await _userManager.GetUserAsync(User);
        if (user is null) return Challenge();

        await _userManager.SetTwoFactorEnabledAsync(user, false);
        await _userManager.ResetAuthenticatorKeyAsync(user);
        await _signInManager.RefreshSignInAsync(user);
        StatusMessage = "Two-Factor Authentication disabled and authenticator key reset.";
        return RedirectToPage(new { returnUrl = ReturnUrl, onboarding = Onboarding });
    }

    private void ResolvePortalTarget()
    {
        if (!string.IsNullOrWhiteSpace(ReturnUrl) && Url.IsLocalUrl(ReturnUrl))
        {
            PortalUrl = ReturnUrl;
            PortalLabel = ReturnUrl.StartsWith("/Vendor", StringComparison.OrdinalIgnoreCase)
                ? "Continue to Business Seller Center"
                : ReturnUrl.StartsWith("/Agents", StringComparison.OrdinalIgnoreCase)
                    ? "Continue to Sales Agent Hub"
                    : ReturnUrl.StartsWith("/Admin", StringComparison.OrdinalIgnoreCase)
                        ? "Continue to Admin Studio"
                        : "Continue to Dashboard";
            return;
        }

        if (User.IsInRole("SuperAdmin") || User.IsInRole("Admin") || User.IsInRole("Manager"))
        {
            PortalUrl = "/Admin";
            PortalLabel = "Continue to Admin Studio";
        }
        else if (User.IsInRole("Vendor"))
        {
            PortalUrl = "/Vendor";
            PortalLabel = "Continue to Business Seller Center";
        }
        else if (User.IsInRole("Agent"))
        {
            PortalUrl = "/Agents";
            PortalLabel = "Continue to Sales Agent Hub";
        }
        else
        {
            PortalUrl = "/Account/Dashboard";
            PortalLabel = "Continue to My Dashboard";
        }
    }

    private async Task LoadKeyAsync(ApplicationUser user)
    {
        IsTwoFactorEnabled = await _userManager.GetTwoFactorEnabledAsync(user);
        var unformatted = await _userManager.GetAuthenticatorKeyAsync(user);
        if (string.IsNullOrEmpty(unformatted))
        {
            await _userManager.ResetAuthenticatorKeyAsync(user);
            unformatted = await _userManager.GetAuthenticatorKeyAsync(user);
        }
        SharedKey = FormatKey(unformatted ?? string.Empty);
        var email = Uri.EscapeDataString(user.Email ?? user.UserName ?? "user");
        AuthenticatorUri = $"otpauth://totp/AtelierVerve:{email}?secret={unformatted}&issuer=AtelierVerve&digits=6";
    }

    private static string FormatKey(string key)
    {
        var parts = new List<string>();
        for (var i = 0; i < key.Length; i += 4)
            parts.Add(key.Substring(i, Math.Min(4, key.Length - i)));
        return string.Join(" ", parts).ToLowerInvariant();
    }
}
