using System.ComponentModel.DataAnnotations;
using System.Security.Cryptography;
using AtelierVerve.Models;
using AtelierVerve.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace AtelierVerve.Pages.Account;

public class LoginModel : PageModel
{
    private readonly SignInManager<ApplicationUser> _signInManager;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly CartService _cart;
    private readonly EmailService _emails;

    public LoginModel(SignInManager<ApplicationUser> signInManager, UserManager<ApplicationUser> userManager, CartService cart, EmailService emails)
    {
        _signInManager = signInManager;
        _userManager = userManager;
        _cart = cart;
        _emails = emails;
    }

    [BindProperty]
    public InputModel Input { get; set; } = new();

    public string? ReturnUrl { get; set; }

    public class InputModel
    {
        [Required, EmailAddress]
        public string Email { get; set; } = string.Empty;

        [Required, DataType(DataType.Password)]
        public string Password { get; set; } = string.Empty;

        public bool RememberMe { get; set; } = true;
    }

    public void OnGet(string? returnUrl = null)
    {
        ReturnUrl = returnUrl ?? Url.Content("~/");
    }

    public async Task<IActionResult> OnPostAsync(string? returnUrl = null)
    {
        ReturnUrl = returnUrl ?? Url.Content("~/");
        if (!ModelState.IsValid)
            return Page();

        var existingUser = await _userManager.FindByEmailAsync(Input.Email.Trim());
        if (existingUser is not null && !existingUser.EmailConfirmed)
        {
            var pwdCheck = await _signInManager.CheckPasswordSignInAsync(existingUser, Input.Password, lockoutOnFailure: true);
            if (pwdCheck.IsLockedOut)
            {
                ModelState.AddModelError(string.Empty, "Account temporarily locked for 15 minutes due to multiple failed sign-in attempts.");
                return Page();
            }
            if (pwdCheck.Succeeded)
            {
                var otp = RandomNumberGenerator.GetInt32(100000, 1000000).ToString();
                existingUser.EmailOtpCode = otp;
                existingUser.EmailOtpExpiresAt = DateTime.UtcNow.AddMinutes(10);
                existingUser.EmailOtpAttempts = 0;
                await _userManager.UpdateAsync(existingUser);
                await _emails.SendOtpEmailAsync(existingUser.Email!, existingUser.FullName, otp);
                return RedirectToPage("/Account/VerifyEmail", new { email = existingUser.Email });
            }
        }

        var result = await _signInManager.PasswordSignInAsync(Input.Email, Input.Password, Input.RememberMe, lockoutOnFailure: true);
        if (result.Succeeded)
        {
            var user = await _userManager.FindByEmailAsync(Input.Email);
            if (user is not null)
            {
                await _cart.MergeGuestCartAsync(user.Id);
                if (string.IsNullOrWhiteSpace(returnUrl) || returnUrl == Url.Content("~/"))
                {
                    if (await _userManager.IsInRoleAsync(user, "SuperAdmin") || await _userManager.IsInRoleAsync(user, "Admin") || await _userManager.IsInRoleAsync(user, "Manager"))
                        return LocalRedirect("/Admin");
                    if (await _userManager.IsInRoleAsync(user, "Vendor"))
                        return LocalRedirect("/Vendor");
                    if (await _userManager.IsInRoleAsync(user, "Agent"))
                        return LocalRedirect("/Agents");
                }
            }
            return LocalRedirect(ReturnUrl);
        }
        if (result.RequiresTwoFactor)
        {
            return RedirectToPage("./LoginWith2fa", new { ReturnUrl, Input.RememberMe });
        }
        if (result.IsLockedOut)
        {
            ModelState.AddModelError(string.Empty, "Account temporarily locked for 15 minutes due to multiple failed sign-in attempts.");
            return Page();
        }

        ModelState.AddModelError(string.Empty, "Invalid email or password.");
        return Page();
    }
}
