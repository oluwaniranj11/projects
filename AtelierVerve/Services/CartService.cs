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
    string? AppliedPromoCode,
    string? PromoDescription,
    decimal DiscountAmount,
    decimal ShippingCost,
    decimal TaxAmount,
    decimal Total,
    decimal FreeShippingThreshold
);

public class CartService
{
    public const string CartCookieName = "atelier_cart_id";
    public const string PromoCookieName = "atelier_promo";
    public const decimal FreeShippingThreshold = 250m;
    public const decimal StandardShipping = 15m;
    public const decimal TaxRate = 0.08m;

    private readonly ApplicationDbContext _db;
    private readonly IHttpContextAccessor _http;
    private string? _cachedCartKey;
    private string? _cachedPromoCode;
    private bool _promoCleared;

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

    private string? GetActivePromoCode()
    {
        if (_promoCleared) return null;
        if (!string.IsNullOrEmpty(_cachedPromoCode)) return _cachedPromoCode;
        var ctx = _http.HttpContext;
        if (ctx is not null && ctx.Request.Cookies.TryGetValue(PromoCookieName, out var code) && !string.IsNullOrWhiteSpace(code))
        {
            return code.Trim().ToUpperInvariant();
        }
        return null;
    }

    public async Task<(bool Ok, string Message, CartSummaryDto Cart)> ApplyPromoCodeAsync(string code)
    {
        var normalized = code?.Trim().ToUpperInvariant() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(normalized))
        {
            await RemovePromoCodeAsync();
            return (true, "Promo code cleared.", await GetCartAsync());
        }

        var discount = await _db.DiscountCodes.FirstOrDefaultAsync(d => d.Code == normalized && d.IsActive);
        if (discount is null)
            return (false, $"Promo code '{normalized}' is invalid or inactive.", await GetCartAsync());

        if (discount.ExpiresAt.HasValue && discount.ExpiresAt.Value < DateTime.UtcNow)
            return (false, $"Promo code '{normalized}' has expired.", await GetCartAsync());

        if (discount.MaxUses.HasValue && discount.TimesUsed >= discount.MaxUses.Value)
            return (false, $"Promo code '{normalized}' has reached its redemption limit.", await GetCartAsync());

        var currentCart = await GetCartAsync();
        if (currentCart.Subtotal < discount.MinOrderAmount)
            return (false, $"Minimum subtotal of ${discount.MinOrderAmount:N2} required for {normalized}.", currentCart);

        _cachedPromoCode = normalized;
        _promoCleared = false;
        _http.HttpContext?.Response.Cookies.Append(PromoCookieName, normalized, new CookieOptions
        {
            HttpOnly = true,
            IsEssential = true,
            SameSite = SameSiteMode.Lax,
            Expires = DateTimeOffset.UtcNow.AddDays(7)
        });

        return (true, $"Applied {normalized}: {discount.Description}", await GetCartAsync());
    }

    public Task RemovePromoCodeAsync()
    {
        _cachedPromoCode = null;
        _promoCleared = true;
        _http.HttpContext?.Response.Cookies.Delete(PromoCookieName);
        return Task.CompletedTask;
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
            return new CartSummaryDto(new(), 0, 0m, null, null, 0m, 0m, 0m, 0m, FreeShippingThreshold);
        }

        var rawItems = await _db.CartItems
            .Include(c => c.Product)
            .ThenInclude(p => p!.Variants)
            .Include(c => c.Product)
            .ThenInclude(p => p!.BulkTiers)
            .Where(c => c.CartKey == key && c.Product != null && c.Product.IsActive)
            .OrderBy(c => c.CreatedAt)
            .ToListAsync();

        var items = rawItems.Select(c =>
        {
            var maxStock = c.Product!.GetStockForSize(c.SelectedSize);
            var effectiveUnit = c.Product.GetEffectiveUnitPrice(c.Quantity);
            return new CartItemViewDto(
                c.Id,
                c.ProductId,
                c.Product.Name,
                c.Product.Slug,
                c.Product.ImageUrl,
                c.Product.ColorName,
                c.SelectedSize,
                effectiveUnit,
                c.Quantity,
                maxStock,
                effectiveUnit * c.Quantity
            );
        }).ToList();

        var subtotal = items.Sum(i => i.LineTotal);
        decimal discountAmt = 0m;
        bool freeShippingPromo = false;
        string? appliedCode = null;
        string? promoDesc = null;

        var activeCode = GetActivePromoCode();
        if (!string.IsNullOrEmpty(activeCode) && items.Count > 0)
        {
            var discount = await _db.DiscountCodes.FirstOrDefaultAsync(d => d.Code == activeCode && d.IsActive);
            if (discount is not null
                && (!discount.ExpiresAt.HasValue || discount.ExpiresAt.Value >= DateTime.UtcNow)
                && (!discount.MaxUses.HasValue || discount.TimesUsed < discount.MaxUses.Value)
                && subtotal >= discount.MinOrderAmount)
            {
                appliedCode = discount.Code;
                promoDesc = discount.Description;
                switch (discount.Type)
                {
                    case DiscountType.Percentage:
                        discountAmt = Math.Round(subtotal * (discount.Value / 100m), 2);
                        break;
                    case DiscountType.FixedAmount:
                        discountAmt = Math.Min(subtotal, discount.Value);
                        break;
                    case DiscountType.FreeShipping:
                        freeShippingPromo = true;
                        break;
                }
            }
        }

        var discountedSubtotal = Math.Max(0m, subtotal - discountAmt);
        var shipping = items.Count == 0
            ? 0m
            : (freeShippingPromo || discountedSubtotal >= FreeShippingThreshold ? 0m : StandardShipping);
        var tax = Math.Round(discountedSubtotal * TaxRate, 2);
        var total = discountedSubtotal + shipping + tax;

        return new CartSummaryDto(
            items,
            items.Sum(i => i.Quantity),
            subtotal,
            appliedCode,
            promoDesc,
            discountAmt,
            shipping,
            tax,
            total,
            FreeShippingThreshold
        );
    }

    public async Task<(bool Ok, string Message, CartSummaryDto Cart)> AddItemAsync(int productId, string size, int quantity = 1)
    {
        if (quantity < 1) quantity = 1;

        var product = await _db.Products
            .Include(p => p.Variants)
            .FirstOrDefaultAsync(p => p.Id == productId && p.IsActive);

        if (product is null)
            return (false, "Product not found.", await GetCartAsync());

        var sizes = product.GetSizeList();
        var chosenSize = string.IsNullOrWhiteSpace(size) ? (sizes.FirstOrDefault() ?? "One Size") : size.Trim();
        if (sizes.Count > 0 && !sizes.Contains(chosenSize, StringComparer.OrdinalIgnoreCase))
        {
            chosenSize = sizes.First();
        }
        else if (sizes.Count > 0)
        {
            chosenSize = sizes.First(s => s.Equals(chosenSize, StringComparison.OrdinalIgnoreCase));
        }

        var available = product.GetStockForSize(chosenSize);
        if (available <= 0)
            return (false, $"{product.Name} ({chosenSize}) is currently out of stock.", await GetCartAsync());

        var key = ResolveCartKey(createGuestCookieIfMissing: true);
        var existing = await _db.CartItems.FirstOrDefaultAsync(c =>
            c.CartKey == key && c.ProductId == productId && c.SelectedSize == chosenSize);

        if (existing is not null)
        {
            existing.Quantity = Math.Min(available, existing.Quantity + quantity);
        }
        else
        {
            _db.CartItems.Add(new CartItem
            {
                CartKey = key,
                ProductId = productId,
                SelectedSize = chosenSize,
                Quantity = Math.Min(available, quantity)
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

        var item = await _db.CartItems
            .Include(c => c.Product)
            .ThenInclude(p => p!.Variants)
            .FirstOrDefaultAsync(c => c.Id == cartItemId && c.CartKey == key);

        if (item is null)
            return (false, await GetCartAsync());

        if (quantity <= 0)
        {
            _db.CartItems.Remove(item);
        }
        else
        {
            var max = item.Product?.GetStockForSize(item.SelectedSize) ?? 99;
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
        if (!string.IsNullOrEmpty(key))
        {
            var items = await _db.CartItems.Where(c => c.CartKey == key).ToListAsync();
            if (items.Count > 0)
            {
                _db.CartItems.RemoveRange(items);
                await _db.SaveChangesAsync();
            }
        }
        await RemovePromoCodeAsync();
    }
}
