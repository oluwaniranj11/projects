using System.Security.Claims;
using AtelierVerve.Data;
using AtelierVerve.Models;
using Microsoft.EntityFrameworkCore;

namespace AtelierVerve.Services;

public record CartItemViewDto(
    int Id,
    int ProductId,
    string ProductName,
    string ProductSlug,
    string ImageUrl,
    string ColorName,
    string SelectedSize,
    decimal UnitPrice,
    int Quantity,
    int MaxStock,
    decimal LineTotal
);

public record CartSummaryDto(
    List<CartItemViewDto> Items,
    int TotalItems,
    decimal Subtotal,
    decimal ShippingCost,
    decimal TaxAmount,
    decimal Total,
    decimal FreeShippingThreshold
);

public class CartService
{
    public const string CartCookieName = "atelier_cart_id";
    public const decimal FreeShippingThreshold = 250m;
    public const decimal StandardShipping = 15m;
    public const decimal TaxRate = 0.08m;

    private readonly ApplicationDbContext _db;
    private readonly IHttpContextAccessor _http;
    private string? _cachedCartKey;

    public CartService(ApplicationDbContext db, IHttpContextAccessor http)
    {
        _db = db;
        _http = http;
    }

    private string? GetUserId() =>
        _http.HttpContext?.User?.FindFirstValue(ClaimTypes.NameIdentifier);

    private string ResolveCartKey(bool createGuestCookieIfMissing)
    {
        var userId = GetUserId();
        if (!string.IsNullOrEmpty(userId))
        {
            _cachedCartKey = $"user:{userId}";
            return _cachedCartKey;
        }

        if (!string.IsNullOrEmpty(_cachedCartKey))
        {
            return _cachedCartKey;
        }

        var ctx = _http.HttpContext ?? throw new InvalidOperationException("No HTTP context available.");
        if (ctx.Request.Cookies.TryGetValue(CartCookieName, out var existing) && !string.IsNullOrWhiteSpace(existing))
        {
            _cachedCartKey = $"guest:{existing}";
            return _cachedCartKey;
        }

        if (!createGuestCookieIfMissing)
        {
            return string.Empty;
        }

        var guestId = Guid.NewGuid().ToString("N");
        ctx.Response.Cookies.Append(CartCookieName, guestId, new CookieOptions
        {
            HttpOnly = true,
            IsEssential = true,
            SameSite = SameSiteMode.Lax,
            Expires = DateTimeOffset.UtcNow.AddDays(30)
        });
        _cachedCartKey = $"guest:{guestId}";
        return _cachedCartKey;
    }

    public async Task MergeGuestCartAsync(string userId)
    {
        var ctx = _http.HttpContext;
        if (ctx is null) return;

        if (!ctx.Request.Cookies.TryGetValue(CartCookieName, out var guestToken) || string.IsNullOrWhiteSpace(guestToken))
            return;

        var guestKey = $"guest:{guestToken}";
        var userKey = $"user:{userId}";

        var guestItems = await _db.CartItems.Where(c => c.CartKey == guestKey).ToListAsync();
        if (guestItems.Count == 0)
        {
            ctx.Response.Cookies.Delete(CartCookieName);
            return;
        }

        var userItems = await _db.CartItems.Where(c => c.CartKey == userKey).ToListAsync();

        foreach (var item in guestItems)
        {
            var match = userItems.FirstOrDefault(u => u.ProductId == item.ProductId && u.SelectedSize == item.SelectedSize);
            if (match is not null)
            {
                match.Quantity += item.Quantity;
                _db.CartItems.Remove(item);
            }
            else
            {
                item.CartKey = userKey;
            }
        }

        await _db.SaveChangesAsync();
        ctx.Response.Cookies.Delete(CartCookieName);
    }

    public async Task<CartSummaryDto> GetCartAsync()
    {
        var key = ResolveCartKey(createGuestCookieIfMissing: false);
        if (string.IsNullOrEmpty(key))
        {
            return new CartSummaryDto(new(), 0, 0m, 0m, 0m, 0m, FreeShippingThreshold);
        }

        var rawItems = await _db.CartItems
            .Include(c => c.Product)
            .Where(c => c.CartKey == key && c.Product != null && c.Product.IsActive)
            .OrderBy(c => c.CreatedAt)
            .ToListAsync();

        var items = rawItems.Select(c => new CartItemViewDto(
            c.Id,
            c.ProductId,
            c.Product!.Name,
            c.Product.Slug,
            c.Product.ImageUrl,
            c.Product.ColorName,
            c.SelectedSize,
            c.Product.Price,
            c.Quantity,
            c.Product.StockQuantity,
            c.Product.Price * c.Quantity
        )).ToList();

        var subtotal = items.Sum(i => i.LineTotal);
        var shipping = items.Count == 0 ? 0m : (subtotal >= FreeShippingThreshold ? 0m : StandardShipping);
        var tax = Math.Round(subtotal * TaxRate, 2);
        var total = subtotal + shipping + tax;

        return new CartSummaryDto(items, items.Sum(i => i.Quantity), subtotal, shipping, tax, total, FreeShippingThreshold);
    }

    public async Task<(bool Ok, string Message, CartSummaryDto Cart)> AddItemAsync(int productId, string size, int quantity = 1)
    {
        if (quantity < 1) quantity = 1;

        var product = await _db.Products.FirstOrDefaultAsync(p => p.Id == productId && p.IsActive);
        if (product is null)
            return (false, "Product not found.", await GetCartAsync());

        if (product.StockQuantity <= 0)
            return (false, "This item is currently out of stock.", await GetCartAsync());

        var sizes = product.GetSizeList();
        var chosenSize = string.IsNullOrWhiteSpace(size) ? (sizes.FirstOrDefault() ?? "One Size") : size.Trim();
        if (sizes.Count > 0 && !sizes.Contains(chosenSize, StringComparer.OrdinalIgnoreCase))
        {
            chosenSize = sizes.First();
        }

        var key = ResolveCartKey(createGuestCookieIfMissing: true);
        var existing = await _db.CartItems.FirstOrDefaultAsync(c =>
            c.CartKey == key && c.ProductId == productId && c.SelectedSize == chosenSize);

        if (existing is not null)
        {
            var nextQty = Math.Min(product.StockQuantity, existing.Quantity + quantity);
            existing.Quantity = nextQty;
        }
        else
        {
            _db.CartItems.Add(new CartItem
            {
                CartKey = key,
                ProductId = productId,
                SelectedSize = chosenSize,
                Quantity = Math.Min(product.StockQuantity, quantity)
            });
        }

        await _db.SaveChangesAsync();
        return (true, $"{product.Name} ({chosenSize}) added to bag.", await GetCartAsync());
    }

    public async Task<(bool Ok, CartSummaryDto Cart)> UpdateQuantityAsync(int cartItemId, int quantity)
    {
        var key = ResolveCartKey(createGuestCookieIfMissing: false);
        if (string.IsNullOrEmpty(key))
            return (false, await GetCartAsync());

        var item = await _db.CartItems.Include(c => c.Product)
            .FirstOrDefaultAsync(c => c.Id == cartItemId && c.CartKey == key);
        if (item is null)
            return (false, await GetCartAsync());

        if (quantity <= 0)
        {
            _db.CartItems.Remove(item);
        }
        else
        {
            var max = item.Product?.StockQuantity ?? 99;
            item.Quantity = Math.Min(Math.Max(1, quantity), Math.Max(1, max));
        }

        await _db.SaveChangesAsync();
        return (true, await GetCartAsync());
    }

    public async Task<CartSummaryDto> RemoveItemAsync(int cartItemId)
    {
        var key = ResolveCartKey(createGuestCookieIfMissing: false);
        if (string.IsNullOrEmpty(key))
            return await GetCartAsync();

        var item = await _db.CartItems.FirstOrDefaultAsync(c => c.Id == cartItemId && c.CartKey == key);
        if (item is not null)
        {
            _db.CartItems.Remove(item);
            await _db.SaveChangesAsync();
        }

        return await GetCartAsync();
    }

    public async Task ClearCartAsync()
    {
        var key = ResolveCartKey(createGuestCookieIfMissing: false);
        if (string.IsNullOrEmpty(key)) return;

        var items = await _db.CartItems.Where(c => c.CartKey == key).ToListAsync();
        if (items.Count > 0)
        {
            _db.CartItems.RemoveRange(items);
            await _db.SaveChangesAsync();
        }
    }
}
