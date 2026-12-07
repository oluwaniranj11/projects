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
}
