using AtelierVerve.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace AtelierVerve.Pages.Cart;

public class IndexModel : PageModel
{
    private readonly CartService _cart;

    public IndexModel(CartService cart)
    {
        _cart = cart;
    }

    public CartSummaryDto Summary { get; set; } = default!;

    [TempData]
    public string? PromoFeedback { get; set; }

    public async Task OnGetAsync()
    {
        Summary = await _cart.GetCartAsync();
    }

    public async Task<IActionResult> OnPostUpdateAsync(int cartItemId, int quantity)
    {
        await _cart.UpdateQuantityAsync(cartItemId, quantity);
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostRemoveAsync(int cartItemId)
    {
        await _cart.RemoveItemAsync(cartItemId);
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostApplyPromoAsync(string promoCode)
    {
        var res = await _cart.ApplyPromoCodeAsync(promoCode);
        PromoFeedback = res.Message;
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostRemovePromoAsync()
    {
        await _cart.RemovePromoCodeAsync();
        PromoFeedback = "Promo code removed.";
        return RedirectToPage();
    }
}
