using System.ComponentModel.DataAnnotations;
using System.Security.Cryptography;
using AtelierVerve.Models;
using AtelierVerve.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace AtelierVerve.Pages.Account;

public class RegisterModel : PageModel
{
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly EmailService _emails;

    public RegisterModel(UserManager<ApplicationUser> userManager, EmailService emails)
    {
        _userManager = userManager;
        _emails = emails;
    }

    [BindProperty]
    public InputModel Input { get; set; } = new();

    public class InputModel
    {
        [Required, MaxLength(120)]
        [Display(Name = "Full Name")]
        public string FullName { get; set; } = string.Empty;

        [Required, EmailAddress]
        public string Email { get; set; } = string.Empty;

        [Required, MinLength(6), DataType(DataType.Password)]
        public string Password { get; set; } = string.Empty;

        [DataType(DataType.Password), Compare(nameof(Password), ErrorMessage = "Passwords do not match.")]
        [Display(Name = "Confirm Password")]
        public string ConfirmPassword { get; set; } = string.Empty;
    }

    public void OnGet() { }

    public async Task<IActionResult> OnPostAsync()
    {
        if (!ModelState.IsValid)
            return Page();

        var otp = RandomNumberGenerator.GetInt32(100000, 1000000).ToString();
        var user = new ApplicationUser
        {
            UserName = Input.Email.Trim(),
            Email = Input.Email.Trim(),
            FullName = Input.FullName.Trim(),
            EmailConfirmed = false,
            EmailOtpCode = otp,
            EmailOtpExpiresAt = DateTime.UtcNow.AddMinutes(10),
            EmailOtpAttempts = 0
        };

        var result = await _userManager.CreateAsync(user, Input.Password);
        if (result.Succeeded)
        {
            await _userManager.AddToRoleAsync(user, "Customer");
            await _emails.SendOtpEmailAsync(user.Email!, user.FullName, otp);
            return RedirectToPage("/Account/VerifyEmail", new { email = user.Email });
        }

        foreach (var err in result.Errors)
            ModelState.AddModelError(string.Empty, err.Description);

        return Page();
    }
}
