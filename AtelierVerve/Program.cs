using AtelierVerve.Data;
using AtelierVerve.Models;
using AtelierVerve.Services;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddDataProtection()
    .PersistKeysToFileSystem(new DirectoryInfo(Path.Combine(builder.Environment.ContentRootPath, ".dpkeys")));

var rawConn = builder.Configuration.GetConnectionString("DefaultConnection") ?? "Data Source=atelier.db";
if (rawConn.Equals("Data Source=atelier.db", StringComparison.OrdinalIgnoreCase))
{
    rawConn = $"Data Source={Path.Combine(builder.Environment.ContentRootPath, "atelier.db")}";
}

builder.Services.AddDbContext<ApplicationDbContext>(options =>
    options.UseSqlite(rawConn));

builder.Services.AddIdentity<ApplicationUser, IdentityRole>(options =>
{
    options.Password.RequireDigit = true;
    options.Password.RequireLowercase = true;
    options.Password.RequireUppercase = false;
    options.Password.RequireNonAlphanumeric = false;
    options.Password.RequiredLength = 6;
    options.User.RequireUniqueEmail = true;
})
.AddEntityFrameworkStores<ApplicationDbContext>()
.AddDefaultTokenProviders();

builder.Services.ConfigureApplicationCookie(options =>
{
    options.LoginPath = "/Account/Login";
    options.LogoutPath = "/Account/Logout";
    options.AccessDeniedPath = "/Account/AccessDenied";
});

builder.Services.AddHttpContextAccessor();
builder.Services.AddHttpClient();
builder.Services.AddScoped<CartService>();
builder.Services.AddScoped<PaymentService>();
builder.Services.AddScoped<PermissionService>();

builder.Services.AddRazorPages(options =>
{
    options.Conventions.AuthorizeFolder("/Admin", "RequireAdmin");
    options.Conventions.AuthorizeFolder("/Orders");
});

builder.Services.AddAuthorizationBuilder()
    .AddPolicy("RequireAdmin", policy => policy.RequireRole("SuperAdmin", "Admin", "Manager"));

var app = builder.Build();

await DbInitializer.SeedAsync(app.Services);

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error");
}

app.UseRouting();
app.UseAuthentication();
app.UseAuthorization();

app.MapStaticAssets();
app.MapRazorPages()
   .WithStaticAssets();

// Cart & Live Search JSON Endpoints for interactive storefront UI
app.MapGet("/api/cart", async (CartService cart) =>
    Results.Ok(await cart.GetCartAsync()));

app.MapPost("/api/cart/add", async (CartAddRequest req, CartService cart) =>
{
    var result = await cart.AddItemAsync(req.ProductId, req.Size ?? string.Empty, req.Quantity <= 0 ? 1 : req.Quantity);
    return result.Ok
        ? Results.Ok(new { ok = true, message = result.Message, cart = result.Cart })
        : Results.BadRequest(new { ok = false, message = result.Message, cart = result.Cart });
});

app.MapPost("/api/cart/update", async (CartUpdateRequest req, CartService cart) =>
{
    var result = await cart.UpdateQuantityAsync(req.CartItemId, req.Quantity);
    return Results.Ok(new { ok = result.Ok, cart = result.Cart });
});

app.MapPost("/api/cart/remove", async (CartRemoveRequest req, CartService cart) =>
{
    var updated = await cart.RemoveItemAsync(req.CartItemId);
    return Results.Ok(new { ok = true, cart = updated });
});

app.MapGet("/api/products/search", async (string? q, ApplicationDbContext db) =>
{
    if (string.IsNullOrWhiteSpace(q))
        return Results.Ok(Array.Empty<object>());

    var term = q.Trim().ToLower();
    var matches = await db.Products
        .Include(p => p.Category)
        .Where(p => p.IsActive && (
            p.Name.ToLower().Contains(term) ||
            p.ShortDescription.ToLower().Contains(term) ||
            p.Material.ToLower().Contains(term) ||
            (p.Category != null && p.Category.Name.ToLower().Contains(term))))
        .OrderByDescending(p => p.IsFeatured)
        .Take(6)
        .Select(p => new
        {
            p.Id,
            p.Name,
            p.Slug,
            p.Price,
            p.ImageUrl,
            Category = p.Category != null ? p.Category.Name : ""
        })
        .ToListAsync();

    return Results.Ok(matches);
});

app.Run();

public record CartAddRequest(int ProductId, string? Size, int Quantity = 1);
public record CartUpdateRequest(int CartItemId, int Quantity);
public record CartRemoveRequest(int CartItemId);
