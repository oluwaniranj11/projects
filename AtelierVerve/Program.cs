using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text.Json;
using System.Threading.RateLimiting;
using AtelierVerve.Data;
using AtelierVerve.Endpoints;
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

    // Reject revoked, locked-out, or terminated JWT sessions immediately
    options.Events = new JwtBearerEvents
    {
        OnTokenValidated = async ctx =>
        {
            var userId = ctx.Principal?.FindFirstValue(ClaimTypes.NameIdentifier);
            if (string.IsNullOrEmpty(userId))
            {
                ctx.Fail("Missing user identifier claim.");
                return;
            }

            var userManager = ctx.HttpContext.RequestServices.GetRequiredService<UserManager<ApplicationUser>>();
            var user = await userManager.FindByIdAsync(userId);
            if (user is null || await userManager.IsLockedOutAsync(user))
            {
                ctx.Fail("Account is locked or unavailable.");
                return;
            }

            var sidRaw = ctx.Principal?.FindFirstValue("sid");
            if (!int.TryParse(sidRaw, out var sid))
            {
                ctx.Fail("Missing session identifier claim.");
                return;
            }

            var db = ctx.HttpContext.RequestServices.GetRequiredService<ApplicationDbContext>();
            var activeSession = await db.UserRefreshTokens.AnyAsync(rt =>
                rt.Id == sid &&
                rt.UserId == userId &&
                rt.RevokedAt == null &&
                rt.ExpiresAt > DateTime.UtcNow);

            if (!activeSession)
            {
                ctx.Fail("Session has been revoked or expired.");
            }
        }
    };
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
        Description = "Authentication, JWT & Refresh Token rotation, Active Session termination, Customer Email OTP & Password Recovery, TOTP 2FA & Backup Codes, Google/Apple Social Login (Non-Admin Only), and Severity-Based Role Onboarding."
    });
    c.SwaggerDoc("core", new OpenApiInfo
    {
        Title = "AtelierVerve Core Storefront API",
        Version = "v1",
        Description = "Catalog discovery & reviews, Cart & Promo engine, API Checkout & CDcare Installments, Order Tracking, Wishlist, Stock Alerts, AI Concierge, Payment Webhooks & Health."
    });
    c.SwaggerDoc("marketplace", new OpenApiInfo
    {
        Title = "AtelierVerve Vendor & Agent Service API",
        Version = "v1",
        Description = "JForce Sales Agent commissions, referral links & margin-safe assisted orders, plus Multi-Vendor catalog management, sub-order fulfillment & Escrow ledger."
    });
    c.SwaggerDoc("admin", new OpenApiInfo
    {
        Title = "AtelierVerve Admin Service API",
        Version = "v1",
        Description = "Admin KPI Overview, Margin & Voucher Simulation AI, Order Governance, KYB & Agent Reviews, Escrow Payout Releases, Staff/User Lockout & MFA Reset, RBAC Permission Matrix, and Audit/Outbox compliance logs."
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
        Description = "Enter your JWT token obtained from /api/auth/login, /api/auth/refresh-token, /api/auth/verify-email-otp, or /api/auth/external-oauth (Swagger UI sends 'Authorization: Bearer {token}')."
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
    options.AddPolicy("auth", ctx =>
        RateLimitPartition.GetFixedWindowLimiter(
            ctx.Connection.RemoteIpAddress?.ToString() ?? "anon",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 30,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0
            }));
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
builder.Services.AddScoped<OrderFinalizationService>();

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

app.MapIdentityEndpoints();
app.MapCoreEndpoints();
app.MapMarketplaceEndpoints();
app.MapAdminEndpoints();

app.Run();

public partial class Program { }
