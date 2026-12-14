using System.ComponentModel.DataAnnotations;
using AtelierVerve.Models;
using AtelierVerve.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace AtelierVerve.Pages.Account;

public class LoginWith2faModel : PageModel
{
    private readonly SignInManager<ApplicationUser> _signInManager;
    private readonly CartService _cart;

    public LoginWith2faModel(SignInManager<ApplicationUser> signInManager, CartService cart)
    {
        _signInManager = signInManager;
        _cart = cart;
    }

    [BindProperty]
    [Required]
    public string TwoFactorCode { get; set; } = string.Empty;

    [BindProperty]
    public bool RememberMe { get; set; }

    public string? ReturnUrl { get; set; }

    public async Task<IActionResult> OnGetAsync(bool rememberMe = false, string? returnUrl = null)
    {
        var user = await _signInManager.GetTwoFactorAuthenticationUserAsync();
        if (user is null) return RedirectToPage("./Login");
        RememberMe = rememberMe;
        ReturnUrl = returnUrl ?? Url.Content("~/");
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(string? returnUrl = null)
    {
        ReturnUrl = returnUrl ?? Url.Content("~/");
        if (!ModelState.IsValid) return Page();

        var user = await _signInManager.GetTwoFactorAuthenticationUserAsync();
        if (user is null) return RedirectToPage("./Login");

        var code = TwoFactorCode.Replace(" ", string.Empty).Replace("-", string.Empty);
        var res = await _signInManager.TwoFactorAuthenticatorSignInAsync(code, RememberMe, false);
        if (res.Succeeded)
        {
            await _cart.MergeGuestCartAsync(user.Id);
            if (string.IsNullOrWhiteSpace(returnUrl) || returnUrl == Url.Content("~/"))
            {
                if (User.IsInRole("SuperAdmin") || User.IsInRole("Admin") || User.IsInRole("Manager"))
                    return LocalRedirect("/Admin");
                if (User.IsInRole("Vendor"))
                    return LocalRedirect("/Vendor");
                if (User.IsInRole("Agent"))
                    return LocalRedirect("/Agents");
            }
            return LocalRedirect(ReturnUrl);
        }
        if (res.IsLockedOut)
        {
            ModelState.AddModelError(string.Empty, "Account temporarily locked due to repeated failed attempts.");
            return Page();
        }

        ModelState.AddModelError(string.Empty, "Invalid authenticator code.");
        return Page();
    }
}
