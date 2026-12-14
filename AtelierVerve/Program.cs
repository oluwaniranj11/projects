using System.Net.Http.Headers;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.RateLimiting;
using AtelierVerve.Data;
using AtelierVerve.Models;
using AtelierVerve.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.OpenApi;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddDataProtection()
    .PersistKeysToFileSystem(new DirectoryInfo(Path.Combine(builder.Environment.ContentRootPath, ".dpkeys")));

var rawConn = builder.Configuration.GetConnectionString("DefaultConnection") ?? "Data Source=atelier.db";
if (rawConn.Equals("Data Source=atelier.db", StringComparison.OrdinalIgnoreCase))
{
    rawConn = $"Data Source={Path.Combine(builder.Environment.ContentRootPath, "atelier.db")}";
}
// To switch to free cloud PostgreSQL (Neon/Supabase) when online, install Npgsql.EntityFrameworkCore.PostgreSQL and call options.UseNpgsql(rawConn).
builder.Services.AddDbContext<ApplicationDbContext>(options => options.UseSqlite(rawConn));

builder.Services.AddIdentity<ApplicationUser, IdentityRole>(options =>
{
    options.Password.RequireDigit = true;
    options.Password.RequireLowercase = true;
    options.Password.RequireUppercase = false;
    options.Password.RequireNonAlphanumeric = false;
    options.Password.RequiredLength = 6;
    options.User.RequireUniqueEmail = true;
    options.Lockout.MaxFailedAccessAttempts = 5;
    options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
    options.Lockout.AllowedForNewUsers = true;
})
.AddEntityFrameworkStores<ApplicationDbContext>()
.AddDefaultTokenProviders();

builder.Services.ConfigureApplicationCookie(options =>
{
    options.LoginPath = "/Account/Login";
    options.LogoutPath = "/Account/Logout";
    options.AccessDeniedPath = "/Account/AccessDenied";
    options.Events.OnRedirectToLogin = ctx =>
    {
        if (ctx.Request.Path.StartsWithSegments("/api"))
        {
            ctx.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return Task.CompletedTask;
        }
        ctx.Response.Redirect(ctx.RedirectUri);
        return Task.CompletedTask;
    };
    options.Events.OnRedirectToAccessDenied = ctx =>
    {
        if (ctx.Request.Path.StartsWithSegments("/api"))
        {
            ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
            return Task.CompletedTask;
        }
        ctx.Response.Redirect(ctx.RedirectUri);
        return Task.CompletedTask;
    };
});

// Register JWT Bearer authentication alongside Identity cookies + Google / Apple OAuth
var authBuilder = builder.Services.AddAuthentication();
authBuilder.AddJwtBearer(JwtBearerDefaults.AuthenticationScheme, options =>
{
    options.TokenValidationParameters = JwtTokenService.BuildValidationParameters(
        builder.Configuration,
        builder.Environment.ContentRootPath);
});
var googleClientId = builder.Configuration["Authentication:Google:ClientId"];
var googleClientSecret = builder.Configuration["Authentication:Google:ClientSecret"];
if (!string.IsNullOrWhiteSpace(googleClientId) && !string.IsNullOrWhiteSpace(googleClientSecret))
{
    authBuilder.AddOAuth("Google", "Google", opt =>
    {
        opt.ClientId = googleClientId;
        opt.ClientSecret = googleClientSecret;
        opt.CallbackPath = "/signin-google";
        opt.AuthorizationEndpoint = "https://accounts.google.com/o/oauth2/v2/auth";
        opt.TokenEndpoint = "https://oauth2.googleapis.com/token";
        opt.UserInformationEndpoint = "https://www.googleapis.com/oauth2/v3/userinfo";
        opt.Scope.Add("openid");
        opt.Scope.Add("profile");
        opt.Scope.Add("email");
        opt.ClaimActions.MapJsonKey(ClaimTypes.NameIdentifier, "sub");
        opt.ClaimActions.MapJsonKey(ClaimTypes.Name, "name");
        opt.ClaimActions.MapJsonKey(ClaimTypes.Email, "email");
        opt.Events.OnCreatingTicket = async ctx =>
        {
            var req = new HttpRequestMessage(HttpMethod.Get, ctx.Options.UserInformationEndpoint);
            req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ctx.AccessToken);
            var resp = await ctx.Backchannel.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ctx.HttpContext.RequestAborted);
            resp.EnsureSuccessStatusCode();
            using var user = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
            ctx.RunClaimActions(user.RootElement);
        };
    });
}
var appleClientId = builder.Configuration["Authentication:Apple:ClientId"];
var appleClientSecret = builder.Configuration["Authentication:Apple:ClientSecret"];
if (!string.IsNullOrWhiteSpace(appleClientId) && !string.IsNullOrWhiteSpace(appleClientSecret))
{
    authBuilder.AddOAuth("Apple", "Apple", opt =>
    {
        opt.ClientId = appleClientId;
        opt.ClientSecret = appleClientSecret;
        opt.CallbackPath = "/signin-apple";
        opt.AuthorizationEndpoint = "https://appleid.apple.com/auth/authorize";
        opt.TokenEndpoint = "https://appleid.apple.com/auth/token";
        opt.Scope.Add("name");
        opt.Scope.Add("email");
    });
}

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(c =>
{
    c.SwaggerDoc("identity", new OpenApiInfo
    {
        Title = "AtelierVerve Identity Service API",
        Version = "v1",
        Description = "Authentication, JWT token issuance, Customer Email OTP verification, Google/Apple Social Login (Non-Admin Only), Progressive Role Onboarding & Identity Profile."
    });
    c.SwaggerDoc("core", new OpenApiInfo
    {
        Title = "AtelierVerve Core Storefront API",
        Version = "v1",
        Description = "Catalog search, Cart & Promo engine, Wishlist, Stock Alerts, AI Shopping Concierge, Payment Webhooks & System Health."
    });
    c.SwaggerDoc("marketplace", new OpenApiInfo
    {
        Title = "AtelierVerve Vendor & Agent Service API",
        Version = "v1",
        Description = "JForce Sales Agent commissions/referrals and Multi-Vendor Inventory & Escrow Payout endpoints."
    });
    c.SwaggerDoc("admin", new OpenApiInfo
    {
        Title = "AtelierVerve Admin Service API",
        Version = "v1",
        Description = "Profit Margin & Promo Leakage Intelligence and Admin AI Product Copy Drafting (SuperAdmin/Admin/Manager JWT or Cookie required)."
    });
    c.SwaggerDoc("v1", new OpenApiInfo
    {
        Title = "AtelierVerve Gateway Service API",
        Version = "v1",
        Description = "Unified gateway specification aggregating Identity, Core Storefront, Vendor & Agent, and Admin services."
    });

    c.DocInclusionPredicate((docName, apiDesc) =>
    {
        if (string.Equals(docName, "v1", StringComparison.OrdinalIgnoreCase))
            return true;
        return string.Equals(apiDesc.GroupName, docName, StringComparison.OrdinalIgnoreCase);
    });

    c.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        Name = "Authorization",
        Type = SecuritySchemeType.Http,
        Scheme = "bearer",
        BearerFormat = "JWT",
        In = ParameterLocation.Header,
        Description = "Enter your JWT token obtained from /api/auth/login, /api/auth/verify-email-otp, or /api/auth/external-oauth (Swagger UI sends 'Authorization: Bearer {token}')."
    });

    c.AddSecurityRequirement(doc => new OpenApiSecurityRequirement
    {
        [new OpenApiSecuritySchemeReference("Bearer", doc)] = new List<string>()
    });
});

builder.Services.AddMemoryCache();
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddFixedWindowLimiter("assistant", opt =>
    {
        opt.PermitLimit = 25;
        opt.Window = TimeSpan.FromMinutes(1);
        opt.QueueLimit = 2;
    });
});

builder.Services.AddHttpContextAccessor();
builder.Services.AddHttpClient();
builder.Services.AddScoped<CartService>();
builder.Services.AddScoped<PaymentService>();
builder.Services.AddScoped<PermissionService>();
builder.Services.AddScoped<EmailService>();
builder.Services.AddScoped<AuditService>();
builder.Services.AddScoped<MarginIntelligenceService>();
builder.Services.AddScoped<VendorEscrowService>();
builder.Services.AddScoped<AiAssistantService>();
builder.Services.AddScoped<JwtTokenService>();

builder.Services.AddRazorPages(options =>
{
    options.Conventions.AuthorizeFolder("/Admin", "RequireAdmin");
    options.Conventions.AuthorizeFolder("/Vendor", "RequireVendor");
    options.Conventions.AllowAnonymousToPage("/Vendor/Register");
    options.Conventions.AuthorizeFolder("/Agents", "RequireAgent");
    options.Conventions.AllowAnonymousToPage("/Agents/Register");
    options.Conventions.AuthorizeFolder("/Orders");
    options.Conventions.AllowAnonymousToPage("/Orders/Track");
});

var dualAuthSchemes = new[] { IdentityConstants.ApplicationScheme, JwtBearerDefaults.AuthenticationScheme };
builder.Services.AddAuthorizationBuilder()
    .SetDefaultPolicy(new AuthorizationPolicyBuilder(dualAuthSchemes).RequireAuthenticatedUser().Build())
    .AddPolicy("RequireAdmin", policy => policy.AddAuthenticationSchemes(dualAuthSchemes).RequireRole("SuperAdmin", "Admin", "Manager"))
    .AddPolicy("RequireVendor", policy => policy.AddAuthenticationSchemes(dualAuthSchemes).RequireRole("Vendor", "SuperAdmin", "Admin"))
    .AddPolicy("RequireAgent", policy => policy.AddAuthenticationSchemes(dualAuthSchemes).RequireRole("Agent", "SuperAdmin", "Admin"));

var app = builder.Build();

await DbInitializer.SeedAsync(app.Services);

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error");
}

app.UseRouting();

// Track Sales Agent referral links (?ref=AGT-...)
app.Use(async (ctx, next) =>
{
    if (ctx.Request.Query.TryGetValue("ref", out var refVal))
    {
        var code = refVal.ToString().Trim().ToUpperInvariant();
        if (code.StartsWith("AGT-") && code.Length <= 40)
        {
            var db = ctx.RequestServices.GetRequiredService<ApplicationDbContext>();
            var agent = await db.AgentProfiles.FirstOrDefaultAsync(a => a.AgentCode == code && a.Status == AgentVerificationStatus.Approved);
            if (agent is not null)
            {
                agent.TotalClicks++;
                await db.SaveChangesAsync();
                ctx.Response.Cookies.Append("atelier_agent_ref", code, new CookieOptions
                {
                    HttpOnly = true,
                    IsEssential = true,
                    SameSite = SameSiteMode.Lax,
                    Expires = DateTimeOffset.UtcNow.AddDays(7)
                });
            }
        }
    }
    await next();
});

app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

app.MapStaticAssets();
app.UseSwagger();
app.UseSwagger();
app.UseSwaggerUI(c =>
{
    // Ordered so Identity Service loads first and users can switch definitions at top-right
    c.SwaggerEndpoint("/swagger/identity/swagger.json", "Identity Service");
    c.SwaggerEndpoint("/swagger/core/swagger.json", "Core Service");
    c.SwaggerEndpoint("/swagger/marketplace/swagger.json", "Vendor & Agent Service");
    c.SwaggerEndpoint("/swagger/admin/swagger.json", "Admin Service");
    c.SwaggerEndpoint("/swagger/v1/swagger.json", "AtelierVerve Gateway Service");
    c.RoutePrefix = "swagger";
    c.DocumentTitle = "AtelierVerve Gateway API Docs";
    c.EnablePersistAuthorization();
    c.DisplayRequestDuration();
    c.HeadContent = """
        <style>
            .swagger-ui .topbar { padding-bottom: 10px; }
            .gateway-note {
                margin: 0;
                padding: 10px 16px;
                background: #f6f8fa;
                border-left: 4px solid #141414;
                font-family: sans-serif;
                font-size: 13px;
                color: #222;
            }
        </style>
        <div class="gateway-note">
            <strong>AtelierVerve Service Directory:</strong> Use the <em>Select a definition</em> dropdown at the top right to switch between <strong>Identity Service</strong>, <strong>Core Service</strong>, <strong>Vendor &amp; Agent Service</strong>, <strong>Admin Service</strong>, and <strong>AtelierVerve Gateway Service</strong>. Click <strong>Authorize</strong> to paste a JWT Bearer token from Identity Service.
        </div>
        """;
});
app.MapRazorPages()
   .WithStaticAssets();

// Health check for cloud load balancers (Render / Koyeb / Fly.io / Azure)
app.MapGet("/health", async (ApplicationDbContext db) =>
{
    var canConnect = await db.Database.CanConnectAsync();
    return canConnect
        ? Results.Ok(new { status = "healthy", utc = DateTime.UtcNow })
        : Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
}).WithGroupName("core").WithTags("System");

// Auth, Email OTP, Google/Apple Social Login (Non-Admin Only) & Progressive Role Onboarding APIs
app.MapPost("/api/auth/login", async (ApiLoginRequest req, SignInManager<ApplicationUser> signInManager, UserManager<ApplicationUser> userManager, JwtTokenService jwt) =>
{
    var user = await userManager.FindByEmailAsync(req.Email.Trim());
    if (user is null) return Results.Unauthorized();
    if (!user.EmailConfirmed)
        return Results.BadRequest(new { ok = false, requiresOtp = true, message = "Email not verified. Call /api/auth/verify-email-otp first." });

    var pwValid = await signInManager.CheckPasswordSignInAsync(user, req.Password, lockoutOnFailure: true);
    if (pwValid.IsLockedOut)
        return Results.BadRequest(new { ok = false, lockedOut = true, message = "Account locked due to repeated failed attempts." });
    if (!pwValid.Succeeded)
        return Results.Unauthorized();

    if (await userManager.GetTwoFactorEnabledAsync(user))
    {
        var code = req.TwoFactorCode?.Replace(" ", "").Replace("-", "");
        if (string.IsNullOrWhiteSpace(code))
            return Results.BadRequest(new { ok = false, requires2fa = true, message = "Two-factor authenticator code required in twoFactorCode." });

        var twoFaOk = await userManager.VerifyTwoFactorTokenAsync(user, userManager.Options.Tokens.AuthenticatorTokenProvider, code);
        if (!twoFaOk)
            return Results.BadRequest(new { ok = false, requires2fa = true, message = "Invalid two-factor authenticator code." });
    }

    await signInManager.SignInAsync(user, isPersistent: true);
    var token = await jwt.IssueTokenAsync(user);
    return Results.Ok(new
    {
        ok = true,
        email = user.Email,
        fullName = user.FullName,
        roles = token.Roles,
        accessToken = token.AccessToken,
        tokenType = token.TokenType,
        expiresInMinutes = token.ExpiresInMinutes,
        expiresAtUtc = token.ExpiresAtUtc
    });
}).WithGroupName("identity").WithTags("Auth & Identity");

app.MapPost("/api/auth/register-customer", async (ApiRegisterCustomerRequest req, UserManager<ApplicationUser> userManager, EmailService emails, IWebHostEnvironment env, IConfiguration config) =>
{
    var otp = RandomNumberGenerator.GetInt32(100000, 1000000).ToString();
    var user = new ApplicationUser
    {
        UserName = req.Email.Trim(),
        Email = req.Email.Trim(),
        FullName = req.FullName.Trim(),
        EmailConfirmed = false,
        EmailOtpCode = otp,
        EmailOtpExpiresAt = DateTime.UtcNow.AddMinutes(10),
        EmailOtpAttempts = 0
    };
    var create = await userManager.CreateAsync(user, req.Password);
    if (!create.Succeeded)
        return Results.BadRequest(new { ok = false, errors = create.Errors.Select(e => e.Description) });

    await userManager.AddToRoleAsync(user, "Customer");
    await emails.SendOtpEmailAsync(user.Email!, user.FullName, otp);

    var showDevOtp = env.IsDevelopment() && string.IsNullOrWhiteSpace(config["Email:SmtpHost"]);
    return Results.Ok(new
    {
        ok = true,
        message = $"6-digit OTP sent to {user.Email}. Verify via /api/auth/verify-email-otp.",
        devPreviewOtp = showDevOtp ? otp : null
    });
}).WithGroupName("identity").WithTags("Customer OTP");

app.MapPost("/api/auth/verify-email-otp", async (ApiVerifyOtpRequest req, UserManager<ApplicationUser> userManager, SignInManager<ApplicationUser> signInManager, JwtTokenService jwt) =>
{
    var user = await userManager.FindByEmailAsync(req.Email.Trim());
    if (user is null) return Results.NotFound(new { ok = false, message = "User not found." });
    if (user.EmailConfirmed)
    {
        var existingToken = await jwt.IssueTokenAsync(user);
        return Results.Ok(new
        {
            ok = true,
            message = "Email already confirmed.",
            email = user.Email,
            roles = existingToken.Roles,
            accessToken = existingToken.AccessToken,
            tokenType = existingToken.TokenType,
            expiresInMinutes = existingToken.ExpiresInMinutes,
            expiresAtUtc = existingToken.ExpiresAtUtc
        });
    }
    if (user.EmailOtpAttempts >= 5 || string.IsNullOrEmpty(user.EmailOtpCode) || user.EmailOtpExpiresAt < DateTime.UtcNow)
        return Results.BadRequest(new { ok = false, message = "OTP expired or attempts exceeded." });

    if (user.EmailOtpCode != req.OtpCode.Trim())
    {
        user.EmailOtpAttempts++;
        await userManager.UpdateAsync(user);
        return Results.BadRequest(new { ok = false, message = "Invalid OTP code." });
    }

    user.EmailConfirmed = true;
    user.EmailOtpCode = null;
    user.EmailOtpExpiresAt = null;
    user.EmailOtpAttempts = 0;
    await userManager.UpdateAsync(user);
    await signInManager.SignInAsync(user, isPersistent: true);
    var token = await jwt.IssueTokenAsync(user);
    return Results.Ok(new
    {
        ok = true,
        message = "Email verified and signed in.",
        email = user.Email,
        roles = token.Roles,
        accessToken = token.AccessToken,
        tokenType = token.TokenType,
        expiresInMinutes = token.ExpiresInMinutes,
        expiresAtUtc = token.ExpiresAtUtc
    });
}).WithGroupName("identity").WithTags("Customer OTP");

app.MapPost("/api/auth/external-oauth", async (ApiExternalOAuthRequest req, UserManager<ApplicationUser> userManager, SignInManager<ApplicationUser> signInManager, ApplicationDbContext db, JwtTokenService jwt) =>
{
    var provider = req.Provider.Equals("Apple", StringComparison.OrdinalIgnoreCase) ? "Apple" : "Google";
    var role = new[] { "Customer", "Agent", "Vendor" }.FirstOrDefault(r => r.Equals(req.Role?.Trim(), StringComparison.OrdinalIgnoreCase)) ?? "Customer";
    var adminRoles = new[] { "SuperAdmin", "Admin", "Manager" };

    var user = await userManager.FindByEmailAsync(req.Email.Trim());
    if (user is not null)
    {
        var existingRoles = await userManager.GetRolesAsync(user);
        if (existingRoles.Any(r => adminRoles.Contains(r, StringComparer.OrdinalIgnoreCase)))
        {
            return Results.Json(
                new { ok = false, message = "Administrator accounts (SuperAdmin, Admin, Manager) cannot sign in via Google or Apple." },
                statusCode: StatusCodes.Status403Forbidden);
        }
        role = existingRoles.FirstOrDefault() ?? role;
    }
    else
    {
        user = new ApplicationUser
        {
            UserName = req.Email.Trim(),
            Email = req.Email.Trim(),
            FullName = string.IsNullOrWhiteSpace(req.FullName) ? req.Email.Trim() : req.FullName.Trim(),
            EmailConfirmed = true
        };
        var cr = await userManager.CreateAsync(user);
        if (!cr.Succeeded) return Results.BadRequest(new { ok = false, errors = cr.Errors.Select(e => e.Description) });
        await userManager.AddToRoleAsync(user, role);
    }

    var pKey = $"api-{provider.ToLowerInvariant()}-{user.Email!.ToLowerInvariant()}";
    var logins = await userManager.GetLoginsAsync(user);
    if (!logins.Any(l => l.LoginProvider == provider && l.ProviderKey == pKey))
        await userManager.AddLoginAsync(user, new UserLoginInfo(provider, pKey, provider));

    await signInManager.SignInAsync(user, isPersistent: true);
    var token = await jwt.IssueTokenAsync(user);

    bool needsOnboarding = role switch
    {
        "Vendor" => !await db.VendorProfiles.AnyAsync(v => v.UserId == user.Id),
        "Agent" => !await db.AgentProfiles.AnyAsync(a => a.UserId == user.Id),
        _ => string.IsNullOrWhiteSpace(user.DefaultShippingAddress)
    };

    return Results.Ok(new
    {
        ok = true,
        provider,
        role,
        needsOnboarding,
        nextStepUrl = needsOnboarding ? $"/Account/CompleteOnboarding?role={role}&provider={provider}" : (role == "Vendor" ? "/Vendor" : role == "Agent" ? "/Agents" : "/Account/Dashboard"),
        accessToken = token.AccessToken,
        tokenType = token.TokenType,
        expiresInMinutes = token.ExpiresInMinutes,
        expiresAtUtc = token.ExpiresAtUtc
    });
}).WithGroupName("identity").WithTags("Social OAuth (Non-Admin)");

app.MapPost("/api/auth/complete-onboarding", async (ApiCompleteOnboardingRequest req, ClaimsPrincipal principal, UserManager<ApplicationUser> userManager, ApplicationDbContext db) =>
{
    var user = await userManager.GetUserAsync(principal);
    if (user is null) return Results.Unauthorized();
    if (principal.IsInRole("SuperAdmin") || principal.IsInRole("Admin") || principal.IsInRole("Manager"))
        return Results.Forbid();

    user.PhoneNumber = req.PhoneNumber?.Trim() ?? user.PhoneNumber;
    user.DefaultShippingAddress = req.ShippingAddress?.Trim() ?? user.DefaultShippingAddress;
    user.City = req.City?.Trim() ?? user.City;
    user.Country = req.Country?.Trim() ?? user.Country ?? "Nigeria";
    await userManager.UpdateAsync(user);

    if (principal.IsInRole("Agent") && !await db.AgentProfiles.AnyAsync(a => a.UserId == user.Id))
    {
        if (string.IsNullOrWhiteSpace(req.PhoneNumber) || string.IsNullOrWhiteSpace(req.City) || string.IsNullOrWhiteSpace(req.BankName) || string.IsNullOrWhiteSpace(req.BankAccountLast4))
            return Results.BadRequest(new { ok = false, message = "Agent tier requires phoneNumber, city, bankName, and bankAccountLast4." });

        var code = $"AGT-{(new string(user.FullName.Where(char.IsLetter).Take(4).ToArray()).ToUpperInvariant() is { Length: > 0 } p ? p : "AGNT")}{Random.Shared.Next(10, 99)}";
        db.AgentProfiles.Add(new AgentProfile
        {
            UserId = user.Id,
            AgentCode = code,
            FullName = user.FullName,
            PhoneNumber = req.PhoneNumber.Trim(),
            City = req.City.Trim(),
            Country = req.Country?.Trim() ?? "Nigeria",
            BankName = req.BankName.Trim(),
            BankAccountName = req.BankAccountName?.Trim() ?? user.FullName,
            BankAccountLast4 = req.BankAccountLast4.Trim(),
            Status = AgentVerificationStatus.PendingReview
        });
        await db.SaveChangesAsync();
        return Results.Ok(new { ok = true, role = "Agent", agentCode = code, status = "PendingReview" });
    }

    if (principal.IsInRole("Vendor") && !await db.VendorProfiles.AnyAsync(v => v.UserId == user.Id))
    {
        if (string.IsNullOrWhiteSpace(req.BusinessName) || string.IsNullOrWhiteSpace(req.RegistrationNumber) || string.IsNullOrWhiteSpace(req.BankName) || string.IsNullOrWhiteSpace(req.BankAccountLast4))
            return Results.BadRequest(new { ok = false, message = "Vendor KYB tier requires businessName, registrationNumber, bankName, and bankAccountLast4." });

        var slug = Regex.Replace(req.BusinessName.ToLowerInvariant().Trim(), @"[^a-z0-9\s-]", "");
        slug = Regex.Replace(slug, @"\s+", "-").Trim('-');
        if (await db.VendorProfiles.AnyAsync(v => v.Slug == slug)) slug = $"{slug}-{Random.Shared.Next(100, 999)}";

        db.VendorProfiles.Add(new VendorProfile
        {
            UserId = user.Id,
            BusinessName = req.BusinessName.Trim(),
            Slug = slug,
            VendorType = VendorType.RetailVendor,
            RegistrationNumber = req.RegistrationNumber.Trim().ToUpperInvariant(),
            ContactPhone = req.PhoneNumber?.Trim() ?? "",
            WarehouseCity = req.City?.Trim() ?? "",
            WarehouseCountry = req.Country?.Trim() ?? "Nigeria",
            BankName = req.BankName.Trim(),
            BankAccountName = req.BankAccountName?.Trim() ?? req.BusinessName.Trim(),
            BankAccountLast4 = req.BankAccountLast4.Trim(),
            Status = VendorVerificationStatus.PendingReview
        });
        await db.SaveChangesAsync();
        return Results.Ok(new { ok = true, role = "Vendor", businessName = req.BusinessName, status = "PendingReview" });
    }

    return Results.Ok(new { ok = true, role = "Customer", shippingAddress = user.DefaultShippingAddress });
}).RequireAuthorization().WithGroupName("identity").WithTags("Role Onboarding");

app.MapGet("/api/auth/me", async (ClaimsPrincipal principal, UserManager<ApplicationUser> userManager, ApplicationDbContext db) =>
{
    var user = await userManager.GetUserAsync(principal);
    if (user is null) return Results.Unauthorized();
    var roles = await userManager.GetRolesAsync(user);
    var vendor = await db.VendorProfiles.Where(v => v.UserId == user.Id).Select(v => new { v.BusinessName, Status = v.Status.ToString() }).FirstOrDefaultAsync();
    var agent = await db.AgentProfiles.Where(a => a.UserId == user.Id).Select(a => new { a.AgentCode, Status = a.Status.ToString() }).FirstOrDefaultAsync();
    return Results.Ok(new { user.Email, user.FullName, user.EmailConfirmed, user.TwoFactorEnabled, authType = principal.Identity?.AuthenticationType, roles, vendor, agent });
}).RequireAuthorization().WithGroupName("identity").WithTags("Auth & Identity");

app.MapPost("/api/auth/logout", async (SignInManager<ApplicationUser> signInManager) =>
{
    await signInManager.SignOutAsync();
    return Results.Ok(new { ok = true });
}).WithGroupName("identity").WithTags("Auth & Identity");

// Cart & Promo APIs
app.MapGet("/api/cart", async (CartService cart) =>
    Results.Ok(await cart.GetCartAsync())).WithGroupName("core").WithTags("Cart & Promos");

app.MapPost("/api/cart/add", async (CartAddRequest req, CartService cart) =>
{
    var result = await cart.AddItemAsync(req.ProductId, req.Size ?? string.Empty, req.Quantity <= 0 ? 1 : req.Quantity);
    return result.Ok
        ? Results.Ok(new { ok = true, message = result.Message, cart = result.Cart })
        : Results.BadRequest(new { ok = false, message = result.Message, cart = result.Cart });
}).WithGroupName("core").WithTags("Cart & Promos");

app.MapPost("/api/cart/update", async (CartUpdateRequest req, CartService cart) =>
{
    var result = await cart.UpdateQuantityAsync(req.CartItemId, req.Quantity);
    return Results.Ok(new { ok = result.Ok, cart = result.Cart });
}).WithGroupName("core").WithTags("Cart & Promos");

app.MapPost("/api/cart/remove", async (CartRemoveRequest req, CartService cart) =>
{
    var updated = await cart.RemoveItemAsync(req.CartItemId);
    return Results.Ok(new { ok = true, cart = updated });
}).WithGroupName("core").WithTags("Cart & Promos");

app.MapPost("/api/cart/promo", async (PromoRequest req, CartService cart) =>
{
    var res = await cart.ApplyPromoCodeAsync(req.Code ?? string.Empty);
    return Results.Ok(new { ok = res.Ok, message = res.Message, cart = res.Cart });
}).WithGroupName("core").WithTags("Cart & Promos");

app.MapPost("/api/cart/promo/remove", async (CartService cart) =>
{
    await cart.RemovePromoCodeAsync();
    return Results.Ok(new { ok = true, cart = await cart.GetCartAsync() });
}).WithGroupName("core").WithTags("Cart & Promos");

// Live Search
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
}).WithGroupName("core").WithTags("Catalog & Search");

// Wishlist Toggle
app.MapPost("/api/wishlist/toggle", async (WishlistToggleRequest req, ClaimsPrincipal user, ApplicationDbContext db) =>
{
    var userId = user.FindFirstValue(ClaimTypes.NameIdentifier);
    if (string.IsNullOrEmpty(userId))
        return Results.Unauthorized();

    var existing = await db.WishlistItems.FirstOrDefaultAsync(w => w.UserId == userId && w.ProductId == req.ProductId);
    bool saved;
    if (existing is not null)
    {
        db.WishlistItems.Remove(existing);
        saved = false;
    }
    else
    {
        db.WishlistItems.Add(new WishlistItem { UserId = userId, ProductId = req.ProductId });
        saved = true;
    }
    await db.SaveChangesAsync();
    return Results.Ok(new { ok = true, saved });
}).RequireAuthorization().WithGroupName("core").WithTags("Customer");

// Out-of-Stock Alert Subscription
app.MapPost("/api/stock-alerts", async (StockAlertRequest req, ApplicationDbContext db) =>
{
    if (string.IsNullOrWhiteSpace(req.Email) || !req.Email.Contains('@'))
        return Results.BadRequest(new { ok = false, message = "Valid email required." });

    var email = req.Email.Trim().ToLowerInvariant();
    var size = string.IsNullOrWhiteSpace(req.Size) ? "One Size" : req.Size.Trim();
    var exists = await db.StockAlerts.AnyAsync(s => s.ProductId == req.ProductId && s.Size == size && s.Email == email && !s.IsNotified);
    if (!exists)
    {
        db.StockAlerts.Add(new StockAlert { ProductId = req.ProductId, Size = size, Email = email });
        await db.SaveChangesAsync();
    }
    return Results.Ok(new { ok = true, message = $"We will email {email} when size {size} restocks." });
}).WithGroupName("core").WithTags("Customer");

// Role Summaries for Swagger Testing (Sales Agents, Vendors, Admin Margins)
app.MapGet("/api/agent/summary", async (ClaimsPrincipal principal, ApplicationDbContext db) =>
{
    var uid = principal.FindFirstValue(ClaimTypes.NameIdentifier);
    var ag = await db.AgentProfiles.Include(a => a.CommissionOrders).FirstOrDefaultAsync(a => a.UserId == uid);
    if (ag is null) return Results.NotFound(new { message = "No agent profile linked to signed-in user." });
    return Results.Ok(new
    {
        ag.AgentCode,
        Status = ag.Status.ToString(),
        ag.CommissionRatePercent,
        ag.TotalClicks,
        Orders = ag.CommissionOrders.Count,
        HeldCommission = ag.CommissionOrders.Where(c => c.Status == CommissionStatus.HeldUntilDelivery).Sum(c => c.CommissionAmount)
    });
}).RequireAuthorization("RequireAgent").WithGroupName("marketplace").WithTags("Sales Agents");

app.MapGet("/api/vendor/summary", async (ClaimsPrincipal principal, ApplicationDbContext db) =>
{
    var uid = principal.FindFirstValue(ClaimTypes.NameIdentifier);
    var v = await db.VendorProfiles.Include(x => x.Products).Include(x => x.SubOrders).FirstOrDefaultAsync(x => x.UserId == uid);
    if (v is null) return Results.NotFound(new { message = "No vendor profile linked to signed-in user." });
    return Results.Ok(new
    {
        v.BusinessName,
        Status = v.Status.ToString(),
        ProductCount = v.Products.Count,
        HeldEscrow = v.SubOrders.Where(s => s.EscrowStatus == EscrowStatus.HeldInEscrow).Sum(s => s.NetVendorPayout),
        ReleasedPayouts = v.SubOrders.Where(s => s.EscrowStatus == EscrowStatus.Released).Sum(s => s.NetVendorPayout)
    });
}).RequireAuthorization("RequireVendor").WithGroupName("marketplace").WithTags("Vendors & Escrow");

app.MapGet("/api/margins/summary", async (ClaimsPrincipal principal, PermissionService perms, ApplicationDbContext db, MarginIntelligenceService margins) =>
{
    if (!await perms.HasPermissionAsync(principal, AppPermissions.MarginsView))
        return Results.Forbid();

    var products = await db.Products.Include(p => p.Category).Where(p => p.IsActive).ToListAsync();
    var analyses = products.Select(p => margins.AnalyzeProduct(p)).ToList();
    var ledger = await db.MarginLedgerEntries.ToListAsync();
    return Results.Ok(new
    {
        TotalNetProfit = ledger.Sum(l => l.NetProfit),
        TotalPromoLeakage = ledger.Sum(l => l.PromoDiscountLoss),
        TotalShippingSubsidy = ledger.Sum(l => l.ShippingSubsidyLoss),
        Products = analyses
    });
}).RequireAuthorization("RequireAdmin").WithGroupName("admin").WithTags("Margins & Intelligence");

// Strictly Website-Scoped AI Concierge, Sales Agent & Admin Copilot (with multi-turn memory + uploads)
app.MapPost("/api/assistant/chat", async (AssistantChatRequest req, ClaimsPrincipal user, AiAssistantService ai) =>
{
    var reply = await ai.AskAsync(req.Message ?? string.Empty, req.History, user, req.AdminMode);
    return Results.Ok(reply);
}).RequireRateLimiting("assistant").WithGroupName("core").WithTags("AI Concierge");

app.MapPost("/api/assistant/upload-and-chat", async (
    HttpRequest request,
    ClaimsPrincipal user,
    AiAssistantService ai,
    PermissionService perms,
    ApplicationDbContext db,
    IWebHostEnvironment env) =>
{
    if (!request.HasFormContentType)
        return Results.BadRequest(new { answer = "Multipart form expected." });

    var form = await request.ReadFormAsync();
    var message = form["message"].ToString();
    var adminMode = bool.TryParse(form["adminMode"], out var am) && am;
    var historyJson = form["historyJson"].ToString();

    List<AiTurnDto>? history = null;
    if (!string.IsNullOrWhiteSpace(historyJson))
    {
        try { history = JsonSerializer.Deserialize<List<AiTurnDto>>(historyJson, new JsonSerializerOptions { PropertyNameCaseInsensitive = true }); }
        catch { }
    }

    AiUploadedAttachment? attachment = null;
    var file = form.Files.FirstOrDefault();
    if (file is not null && file.Length > 0 && file.Length <= 6 * 1024 * 1024)
    {
        await using var ms = new MemoryStream();
        await file.CopyToAsync(ms);
        var bytes = ms.ToArray();
        string? savedPublicUrl = null;

        var ext = Path.GetExtension(file.FileName).ToLowerInvariant();
        if (ext is ".jpg" or ".jpeg" or ".png" or ".webp" or ".svg")
        {
            var canUploadToCatalog = await perms.HasPermissionAsync(user, AppPermissions.CatalogCreateEdit);
            if (!canUploadToCatalog && user.IsInRole("Vendor"))
            {
                var uid = user.FindFirstValue(ClaimTypes.NameIdentifier);
                canUploadToCatalog = !string.IsNullOrEmpty(uid) && await db.VendorProfiles.AnyAsync(v => v.UserId == uid && v.Status == VendorVerificationStatus.Approved);
            }
            if (canUploadToCatalog)
            {
                var dir = Path.Combine(env.WebRootPath, "images", "products");
                Directory.CreateDirectory(dir);
                var safeName = $"ai-upload-{Guid.NewGuid():N}{ext}";
                await File.WriteAllBytesAsync(Path.Combine(dir, safeName), bytes);
                savedPublicUrl = $"/images/products/{safeName}";
            }
        }

        attachment = new AiUploadedAttachment(file.FileName, file.ContentType ?? "application/octet-stream", bytes, savedPublicUrl);
    }

    var reply = await ai.AskAsync(message, history, user, adminMode, attachment);
    return Results.Ok(reply);
}).RequireRateLimiting("assistant").WithGroupName("core").WithTags("AI Concierge");

app.MapPost("/api/admin/ai-draft-copy", async (AiDraftCopyRequest req, ClaimsPrincipal user, PermissionService perms, AiAssistantService ai) =>
{
    if (!await perms.HasPermissionAsync(user, AppPermissions.CatalogCreateEdit))
        return Results.Forbid();

    var draft = await ai.DraftProductCopyAsync(req.Name ?? "", req.Category ?? "", req.Material ?? "", req.Price);
    return Results.Ok(draft);
}).RequireAuthorization("RequireAdmin").WithGroupName("admin").WithTags("Admin Catalog AI");

// Signed Stripe & Paystack Payment Webhooks (Idempotent)
app.MapPost("/api/webhooks/stripe", async (HttpRequest request, ApplicationDbContext db, PaymentService payments, EmailService emails) =>
{
    using var reader = new StreamReader(request.Body);
    var body = await reader.ReadToEndAsync();
    var sig = request.Headers["Stripe-Signature"].ToString();

    if (!payments.VerifyStripeWebhookSignature(body, sig))
        return Results.Unauthorized();

    using var doc = JsonDocument.Parse(body);
    var type = doc.RootElement.GetProperty("type").GetString();
    if (type == "checkout.session.completed")
    {
        var dataObj = doc.RootElement.GetProperty("data").GetProperty("object");
        var orderNum = dataObj.TryGetProperty("client_reference_id", out var cr) ? cr.GetString() : null;
        var sessionId = dataObj.TryGetProperty("id", out var idEl) ? idEl.GetString() : null;
        if (!string.IsNullOrEmpty(orderNum))
        {
            await FinalizePaidOrderAsync(db, emails, orderNum, sessionId);
        }
    }
    return Results.Ok();
}).WithGroupName("core").WithTags("Webhooks");

app.MapPost("/api/webhooks/paystack", async (HttpRequest request, ApplicationDbContext db, PaymentService payments, EmailService emails) =>
{
    using var reader = new StreamReader(request.Body);
    var body = await reader.ReadToEndAsync();
    var sig = request.Headers["x-paystack-signature"].ToString();

    if (!payments.VerifyPaystackWebhookSignature(body, sig))
        return Results.Unauthorized();

    using var doc = JsonDocument.Parse(body);
    var ev = doc.RootElement.GetProperty("event").GetString();
    if (ev == "charge.success")
    {
        var data = doc.RootElement.GetProperty("data");
        var reference = data.TryGetProperty("reference", out var r) ? r.GetString() : null;
        if (!string.IsNullOrEmpty(reference))
        {
            await FinalizePaidOrderAsync(db, emails, reference, reference);
        }
    }
    return Results.Ok();
}).WithGroupName("core").WithTags("Webhooks");

app.Run();

static async Task FinalizePaidOrderAsync(ApplicationDbContext db, EmailService emails, string orderNumber, string? paymentRef)
{
    var order = await db.Orders.Include(o => o.Items).FirstOrDefaultAsync(o => o.OrderNumber == orderNumber);
    if (order is null || order.PaymentStatus == PaymentStatus.Paid) return;

    order.PaymentStatus = PaymentStatus.Paid;
    order.Status = OrderStatus.Paid;
    if (!string.IsNullOrWhiteSpace(paymentRef)) order.PaymentReference = paymentRef;

    foreach (var line in order.Items)
    {
        var prod = await db.Products.Include(p => p.Variants).FirstOrDefaultAsync(p => p.Id == line.ProductId);
        if (prod is not null)
        {
            var variant = prod.Variants.FirstOrDefault(v => v.Size.Equals(line.SelectedSize, StringComparison.OrdinalIgnoreCase));
            if (variant is not null)
            {
                variant.StockQuantity = Math.Max(0, variant.StockQuantity - line.Quantity);
                variant.Version++;
                prod.SyncTotalStock();
            }
            else
            {
                prod.StockQuantity = Math.Max(0, prod.StockQuantity - line.Quantity);
            }
        }
    }

    await db.SaveChangesAsync();
    var marginSvc = new MarginIntelligenceService(db);
    await marginSvc.RecordOrderMarginsAsync(order);
    var escrowSvc = new VendorEscrowService(db);
    await escrowSvc.CreateVendorSubOrdersAsync(order);
    await emails.SendOrderConfirmationAsync(order);
}

public record CartAddRequest(int ProductId, string? Size, int Quantity = 1);
public record CartUpdateRequest(int CartItemId, int Quantity);
public record CartRemoveRequest(int CartItemId);
public record PromoRequest(string? Code);
public record WishlistToggleRequest(int ProductId);
public record StockAlertRequest(int ProductId, string? Size, string? Email);
public record AssistantChatRequest(string? Message, bool AdminMode = false, List<AiTurnDto>? History = null);
public record AiDraftCopyRequest(string? Name, string? Category, string? Material, decimal Price);
public record ApiLoginRequest(string Email, string Password, string? TwoFactorCode = null);
public record ApiRegisterCustomerRequest(string FullName, string Email, string Password);
public record ApiVerifyOtpRequest(string Email, string OtpCode);
public record ApiExternalOAuthRequest(string Provider, string Email, string? FullName, string? Role = "Customer");
public record ApiCompleteOnboardingRequest(string? PhoneNumber, string? ShippingAddress, string? City, string? Country, string? BusinessName, string? RegistrationNumber, string? BankName, string? BankAccountName, string? BankAccountLast4);

public partial class Program { }
