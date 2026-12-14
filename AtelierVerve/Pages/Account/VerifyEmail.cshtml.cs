using System.ComponentModel.DataAnnotations;
using System.Security.Cryptography;
using AtelierVerve.Models;
using AtelierVerve.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace AtelierVerve.Pages.Account;

[AllowAnonymous]
public class VerifyEmailModel : PageModel
{
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly SignInManager<ApplicationUser> _signInManager;
    private readonly EmailService _emails;
    private readonly CartService _cart;
    private readonly IWebHostEnvironment _env;
    private readonly IConfiguration _config;

    public VerifyEmailModel(
        UserManager<ApplicationUser> userManager,
        SignInManager<ApplicationUser> signInManager,
        EmailService emails,
        CartService cart,
        IWebHostEnvironment env,
        IConfiguration config)
    {
        _userManager = userManager;
        _signInManager = signInManager;
        _emails = emails;
        _cart = cart;
        _env = env;
        _config = config;
    }

    [BindProperty(SupportsGet = true)]
    [Required, EmailAddress]
    public string Email { get; set; } = string.Empty;

    [BindProperty]
    [Required, StringLength(6, MinimumLength = 6, ErrorMessage = "Enter the 6-digit code sent to your email.")]
    public string OtpCode { get; set; } = string.Empty;

    public string? DevPreviewOtp { get; set; }

    [TempData]
    public string? StatusMessage { get; set; }

    public async Task<IActionResult> OnGetAsync()
    {
        if (string.IsNullOrWhiteSpace(Email))
            return RedirectToPage("/Account/Register");

        await LoadDevHintAsync();
        return Page();
    }

    public async Task<IActionResult> OnPostVerifyAsync()
    {
        if (!ModelState.IsValid)
        {
            await LoadDevHintAsync();
            return Page();
        }

        var user = await _userManager.FindByEmailAsync(Email.Trim());
        if (user is null)
        {
            ModelState.AddModelError(string.Empty, "Account not found.");
            return Page();
        }

        if (user.EmailConfirmed)
        {
            return RedirectToPage("/Account/Login");
        }

        if (user.EmailOtpAttempts >= 5)
        {
            ModelState.AddModelError(string.Empty, "Too many failed attempts. Please click 'Resend New OTP' to receive a fresh code.");
            await LoadDevHintAsync();
            return Page();
        }

        if (string.IsNullOrEmpty(user.EmailOtpCode) || !user.EmailOtpExpiresAt.HasValue || user.EmailOtpExpiresAt.Value < DateTime.UtcNow)
        {
            ModelState.AddModelError(string.Empty, "Your OTP has expired. Click 'Resend New OTP' for a new code.");
            await LoadDevHintAsync();
            return Page();
        }

        if (!string.Equals(user.EmailOtpCode, OtpCode.Trim(), StringComparison.Ordinal))
        {
            user.EmailOtpAttempts++;
            await _userManager.UpdateAsync(user);
            ModelState.AddModelError(string.Empty, $"Invalid verification code ({Math.Max(0, 5 - user.EmailOtpAttempts)} attempt(s) remaining).");
            await LoadDevHintAsync();
            return Page();
        }

        user.EmailConfirmed = true;
        user.EmailOtpCode = null;
        user.EmailOtpExpiresAt = null;
        user.EmailOtpAttempts = 0;
        await _userManager.UpdateAsync(user);

        await _signInManager.SignInAsync(user, isPersistent: true);
        await _cart.MergeGuestCartAsync(user.Id);
        return RedirectToPage("/Account/Dashboard");
    }

    public async Task<IActionResult> OnPostResendAsync()
    {
        var user = await _userManager.FindByEmailAsync(Email.Trim());
        if (user is null)
            return RedirectToPage("/Account/Register");

        if (user.EmailConfirmed)
            return RedirectToPage("/Account/Login");

        var code = RandomNumberGenerator.GetInt32(100000, 1000000).ToString();
        user.EmailOtpCode = code;
        user.EmailOtpExpiresAt = DateTime.UtcNow.AddMinutes(10);
        user.EmailOtpAttempts = 0;
        await _userManager.UpdateAsync(user);

        await _emails.SendOtpEmailAsync(user.Email!, user.FullName, code);
        StatusMessage = $"A new 6-digit OTP has been sent to {user.Email}.";
        return RedirectToPage(new { email = user.Email });
    }

    private async Task LoadDevHintAsync()
    {
        if (_env.IsDevelopment() && string.IsNullOrWhiteSpace(_config["Email:SmtpHost"]))
        {
            var user = await _userManager.FindByEmailAsync(Email.Trim());
            if (user is not null && !user.EmailConfirmed && !string.IsNullOrEmpty(user.EmailOtpCode))
            {
                DevPreviewOtp = user.EmailOtpCode;
            }
        }
    }
}
