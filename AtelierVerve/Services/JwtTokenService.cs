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

public record JwtIssueResult(string AccessToken, string TokenType, DateTime ExpiresAtUtc, int ExpiresInMinutes, IList<string> Roles);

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

    public async Task<JwtIssueResult> IssueTokenAsync(ApplicationUser user)
    {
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
            new(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString("N"))
        };

        foreach (var role in roles)
            claims.Add(new Claim(ClaimTypes.Role, role));

        if (roles.Count > 0)
        {
            var permissions = await _db.RolePermissions
                .Where(rp => roles.Contains(rp.RoleName) && rp.IsGranted)
                .Select(rp => rp.PermissionKey)
                .Distinct()
                .ToListAsync();
            foreach (var perm in permissions)
                claims.Add(new Claim("permission", perm));
        }

        var key = ResolveSigningKey(_config, _env.ContentRootPath);
        var creds = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);
        var token = new JwtSecurityToken(
            issuer: _config["Jwt:Issuer"] ?? "AtelierVerve.Identity",
            audience: _config["Jwt:Audience"] ?? "AtelierVerve.Api",
            claims: claims,
            notBefore: DateTime.UtcNow.AddSeconds(-5),
            expires: expiresAt,
            signingCredentials: creds);

        return new JwtIssueResult(
            AccessToken: new JwtSecurityTokenHandler().WriteToken(token),
            TokenType: "Bearer",
            ExpiresAtUtc: expiresAt,
            ExpiresInMinutes: expiryMinutes,
            Roles: roles);
    }
}
