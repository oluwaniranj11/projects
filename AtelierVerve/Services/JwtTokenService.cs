using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using AtelierVerve.Data;
using AtelierVerve.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;

namespace AtelierVerve.Services;

public record JwtIssueResult(
    string AccessToken,
    string RefreshToken,
    string TokenType,
    DateTime ExpiresAtUtc,
    int ExpiresInMinutes,
    int SessionId,
    IList<string> Roles,
    IList<string> Permissions);

public class JwtTokenService
{
    private readonly IConfiguration _config;
    private readonly IHostEnvironment _env;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly ApplicationDbContext _db;

    public JwtTokenService(
        IConfiguration config,
        IHostEnvironment env,
        UserManager<ApplicationUser> userManager,
        ApplicationDbContext db)
    {
        _config = config;
        _env = env;
        _userManager = userManager;
        _db = db;
    }

    public static SymmetricSecurityKey ResolveSigningKey(IConfiguration config, string contentRootPath)
    {
        var configured = config["Jwt:Key"];
        if (!string.IsNullOrWhiteSpace(configured) && configured.Length >= 32)
            return new SymmetricSecurityKey(Encoding.UTF8.GetBytes(configured));

        var keyDir = Path.Combine(contentRootPath, ".dpkeys");
        Directory.CreateDirectory(keyDir);
        var keyFile = Path.Combine(keyDir, "jwt-signing.key");
        byte[] bytes;
        if (File.Exists(keyFile))
        {
            bytes = Convert.FromBase64String(File.ReadAllText(keyFile).Trim());
        }
        else
        {
            bytes = RandomNumberGenerator.GetBytes(48);
            File.WriteAllText(keyFile, Convert.ToBase64String(bytes));
        }
        return new SymmetricSecurityKey(bytes);
    }

    public static TokenValidationParameters BuildValidationParameters(IConfiguration config, string contentRootPath) => new()
    {
        ValidateIssuer = true,
        ValidIssuer = config["Jwt:Issuer"] ?? "AtelierVerve.Identity",
        ValidateAudience = true,
        ValidAudience = config["Jwt:Audience"] ?? "AtelierVerve.Api",
        ValidateIssuerSigningKey = true,
        IssuerSigningKey = ResolveSigningKey(config, contentRootPath),
        ValidateLifetime = true,
        ClockSkew = TimeSpan.FromMinutes(1),
        NameClaimType = ClaimTypes.Name,
        RoleClaimType = ClaimTypes.Role
    };

    public static string HashToken(string rawToken)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(rawToken));
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    public async Task<JwtIssueResult> IssueTokenAsync(ApplicationUser user, string? deviceName = null, string? ipAddress = null)
    {
        if (string.IsNullOrWhiteSpace(user.SecurityStamp))
            await _userManager.UpdateSecurityStampAsync(user);

        var roles = await _userManager.GetRolesAsync(user);
        var expiryMinutes = int.TryParse(_config["Jwt:ExpiryMinutes"], out var mins) && mins > 0 ? mins : 120;
        var expiresAt = DateTime.UtcNow.AddMinutes(expiryMinutes);

        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, user.Id),
            new(ClaimTypes.NameIdentifier, user.Id),
            new(JwtRegisteredClaimNames.Email, user.Email ?? string.Empty),
            new(ClaimTypes.Email, user.Email ?? string.Empty),
            new(ClaimTypes.Name, user.FullName ?? user.Email ?? "Atelier User"),
            new(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString("N")),
            new("sstamp", user.SecurityStamp ?? string.Empty)
        };

        foreach (var role in roles)
            claims.Add(new Claim(ClaimTypes.Role, role));

        var permissions = new List<string>();
        if (roles.Contains("SuperAdmin", StringComparer.OrdinalIgnoreCase))
        {
            permissions = AppPermissions.All.Select(p => p.Key).ToList();
        }
        else if (roles.Count > 0)
        {
            permissions = await _db.RolePermissions
                .Where(rp => roles.Contains(rp.RoleName) && rp.IsGranted)
                .Select(rp => rp.PermissionKey)
                .Distinct()
                .ToListAsync();
        }

        foreach (var perm in permissions)
            claims.Add(new Claim("permission", perm));

        var key = ResolveSigningKey(_config, _env.ContentRootPath);
        var creds = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);

        var rawRefresh = Convert.ToBase64String(RandomNumberGenerator.GetBytes(48));
        var session = new UserRefreshToken
        {
            UserId = user.Id,
            TokenHash = HashToken(rawRefresh),
            DeviceName = string.IsNullOrWhiteSpace(deviceName) ? "Swagger / API Client" : deviceName.Trim()[..Math.Min(deviceName.Trim().Length, 120)],
            IpAddress = string.IsNullOrWhiteSpace(ipAddress) ? "unknown" : ipAddress.Trim()[..Math.Min(ipAddress.Trim().Length, 64)],
            IssuedAt = DateTime.UtcNow,
            ExpiresAt = DateTime.UtcNow.AddDays(14)
        };
        _db.UserRefreshTokens.Add(session);
        await _db.SaveChangesAsync();

        claims.Add(new Claim("sid", session.Id.ToString()));

        var token = new JwtSecurityToken(
            issuer: _config["Jwt:Issuer"] ?? "AtelierVerve.Identity",
            audience: _config["Jwt:Audience"] ?? "AtelierVerve.Api",
            claims: claims,
            notBefore: DateTime.UtcNow.AddSeconds(-5),
            expires: expiresAt,
            signingCredentials: creds);

        return new JwtIssueResult(
            AccessToken: new JwtSecurityTokenHandler().WriteToken(token),
            RefreshToken: rawRefresh,
            TokenType: "Bearer",
            ExpiresAtUtc: expiresAt,
            ExpiresInMinutes: expiryMinutes,
            SessionId: session.Id,
            Roles: roles,
            Permissions: permissions);
    }

    public async Task<(bool Ok, string? Error, ApplicationUser? User, JwtIssueResult? Tokens)> RotateRefreshTokenAsync(string rawRefreshToken, string? deviceName = null, string? ipAddress = null)
    {
        if (string.IsNullOrWhiteSpace(rawRefreshToken))
            return (false, "Refresh token is required.", null, null);

        var hash = HashToken(rawRefreshToken.Trim());
        var stored = await _db.UserRefreshTokens.Include(rt => rt.User).FirstOrDefaultAsync(rt => rt.TokenHash == hash);
        if (stored is null || stored.User is null)
            return (false, "Invalid refresh token.", null, null);

        if (stored.RevokedAt is not null)
        {
            // Reuse of a revoked refresh token indicates possible token theft: revoke all sessions for safety
            await RevokeAllSessionsAsync(stored.UserId);
            return (false, "Refresh token was already revoked. All active sessions have been terminated for security.", null, null);
        }

        if (stored.ExpiresAt <= DateTime.UtcNow)
            return (false, "Refresh token expired. Please log in again.", null, null);

        if (await _userManager.IsLockedOutAsync(stored.User))
            return (false, "Account is locked.", null, null);

        stored.RevokedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();

        var fresh = await IssueTokenAsync(stored.User, deviceName ?? stored.DeviceName, ipAddress ?? stored.IpAddress);
        return (true, null, stored.User, fresh);
    }

    public async Task<bool> RevokeRefreshTokenAsync(string rawRefreshToken)
    {
        if (string.IsNullOrWhiteSpace(rawRefreshToken)) return false;
        var hash = HashToken(rawRefreshToken.Trim());
        var stored = await _db.UserRefreshTokens.FirstOrDefaultAsync(rt => rt.TokenHash == hash && rt.RevokedAt == null);
        if (stored is null) return false;
        stored.RevokedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();
        return true;
    }

    public async Task<int> RevokeAllSessionsAsync(string userId)
    {
        var active = await _db.UserRefreshTokens.Where(rt => rt.UserId == userId && rt.RevokedAt == null).ToListAsync();
        foreach (var rt in active)
            rt.RevokedAt = DateTime.UtcNow;
        if (active.Count > 0)
            await _db.SaveChangesAsync();

        var user = await _userManager.FindByIdAsync(userId);
        if (user is not null)
            await _userManager.UpdateSecurityStampAsync(user);

        return active.Count;
    }
}
