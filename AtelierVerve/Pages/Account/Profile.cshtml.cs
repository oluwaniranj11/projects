using System.ComponentModel.DataAnnotations;
using AtelierVerve.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace AtelierVerve.Pages.Account;

[Authorize]
public class ProfileModel : PageModel
{
    private readonly UserManager<ApplicationUser> _userManager;

    public ProfileModel(UserManager<ApplicationUser> userManager)
    {
        _userManager = userManager;
    }

    [BindProperty]
    public ProfileInput Input { get; set; } = new();

    [TempData]
    public string? StatusMessage { get; set; }

    public class ProfileInput
    {
        [Required, MaxLength(120)]
        [Display(Name = "Full Name")]
        public string FullName { get; set; } = string.Empty;

        [Phone, MaxLength(30)]
        [Display(Name = "Phone Number")]
        public string? PhoneNumber { get; set; }

        [MaxLength(240)]
        [Display(Name = "Default Shipping Address")]
        public string? DefaultShippingAddress { get; set; }

        [MaxLength(100)]
        public string? City { get; set; }

        [MaxLength(30)]
        [Display(Name = "Postal Code")]
        public string? PostalCode { get; set; }

        [MaxLength(80)]
        public string? Country { get; set; }
    }

    public async Task<IActionResult> OnGetAsync()
    {
        var user = await _userManager.GetUserAsync(User);
        if (user is null) return Challenge();

        Input = new ProfileInput
        {
            FullName = user.FullName,
            PhoneNumber = user.PhoneNumber,
            DefaultShippingAddress = user.DefaultShippingAddress,
            City = user.City,
            PostalCode = user.PostalCode,
            Country = user.Country ?? "United States"
        };
        return Page();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        if (!ModelState.IsValid) return Page();
        var user = await _userManager.GetUserAsync(User);
        if (user is null) return Challenge();

        user.FullName = Input.FullName.Trim();
        user.PhoneNumber = Input.PhoneNumber?.Trim();
        user.DefaultShippingAddress = Input.DefaultShippingAddress?.Trim();
        user.City = Input.City?.Trim();
        user.PostalCode = Input.PostalCode?.Trim();
        user.Country = Input.Country?.Trim();

        await _userManager.UpdateAsync(user);
        StatusMessage = "Saved your profile and 1-click checkout shipping address.";
        return RedirectToPage();
    }
}
