using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Encodings.Web;
using System.Text.RegularExpressions;
using AtelierVerve.Data;
using AtelierVerve.Models;
using AtelierVerve.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace AtelierVerve.Endpoints;

public static class IdentityEndpoints
{
    private static readonly string[] AdminRoles = { "SuperAdmin", "Admin", "Manager" };
    private static readonly string[] AllowedSocialRoles = { "Customer", "Agent", "Vendor" };

    public static WebApplication MapIdentityEndpoints(this WebApplication app)
    {
        // 1. Authentication & JWT Issuance
        app.MapPost("/api/auth/login", async (
            HttpContext http,
            ApiLoginRequest req,
            SignInManager<ApplicationUser> signInManager,
            UserManager<ApplicationUser> userManager,
            JwtTokenService jwt,
            AuditService audit) =>
        {
            if (string.IsNullOrWhiteSpace(req.Email) || string.IsNullOrWhiteSpace(req.Password))
                return Results.BadRequest(new { ok = false, message = "Email and password are required." });

            var user = await userManager.FindByEmailAsync(req.Email.Trim());
            if (user is null) return Results.Unauthorized();
            if (!user.EmailConfirmed)
                return Results.BadRequest(new { ok = false, requiresOtp = true, message = "Email not verified. Call /api/auth/verify-email-otp first." });

            var pwValid = await signInManager.CheckPasswordSignInAsync(user, req.Password, lockoutOnFailure: true);
            if (pwValid.IsLockedOut)
            {
                await audit.LogAsync(http.User, "LoginLockedOut", "ApplicationUser", user.Email, "Account temporarily locked due to failed login attempts.");
                return Results.Json(new { ok = false, lockedOut = true, message = "Account locked due to repeated failed attempts." }, statusCode: StatusCodes.Status423Locked);
            }
            if (!pwValid.Succeeded)
                return Results.Unauthorized();

            if (await userManager.GetTwoFactorEnabledAsync(user))
            {
                var code = req.TwoFactorCode?.Replace(" ", "").Replace("-", "");
                if (string.IsNullOrWhiteSpace(code))
                    return Results.BadRequest(new { ok = false, requires2fa = true, message = "Two-factor authenticator code required in twoFactorCode." });

                var twoFaOk = await userManager.VerifyTwoFactorTokenAsync(user, userManager.Options.Tokens.AuthenticatorTokenProvider, code);
                if (!twoFaOk)
                {
                    var recoveryOk = (await userManager.RedeemTwoFactorRecoveryCodeAsync(user, code)).Succeeded;
                    if (!recoveryOk)
                        return Results.BadRequest(new { ok = false, requires2fa = true, message = "Invalid two-factor or recovery code." });
                }
            }

            await signInManager.SignInAsync(user, isPersistent: true);
            var token = await jwt.IssueTokenAsync(user, req.DeviceName ?? http.Request.Headers.UserAgent.ToString(), http.Connection.RemoteIpAddress?.ToString());
            await audit.LogAsync(new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.Email, user.Email ?? "") })), "ApiLoginSuccess", "ApplicationUser", user.Id, $"JWT session #{token.SessionId} issued.");

            return Results.Ok(BuildAuthPayload(user, token));
        }).RequireRateLimiting("auth").WithGroupName("identity").WithTags("Auth & Tokens");

        app.MapPost("/api/auth/refresh-token", async (
            HttpContext http,
            ApiRefreshTokenRequest req,
            JwtTokenService jwt) =>
        {
            var (ok, error, user, tokens) = await jwt.RotateRefreshTokenAsync(
                req.RefreshToken,
                req.DeviceName ?? http.Request.Headers.UserAgent.ToString(),
                http.Connection.RemoteIpAddress?.ToString());

            if (!ok || user is null || tokens is null)
                return Results.Json(new { ok = false, message = error ?? "Invalid refresh token." }, statusCode: StatusCodes.Status401Unauthorized);

            return Results.Ok(BuildAuthPayload(user, tokens));
        }).RequireRateLimiting("auth").WithGroupName("identity").WithTags("Auth & Tokens");

        app.MapPost("/api/auth/logout", async (
            ClaimsPrincipal principal,
            ApiLogoutRequest? req,
            SignInManager<ApplicationUser> signInManager,
            ApplicationDbContext db,
            JwtTokenService jwt) =>
        {
            if (!string.IsNullOrWhiteSpace(req?.RefreshToken))
                await jwt.RevokeRefreshTokenAsync(req.RefreshToken);

            var sidRaw = principal.FindFirstValue("sid");
            if (int.TryParse(sidRaw, out var sid))
            {
                var session = await db.UserRefreshTokens.FirstOrDefaultAsync(rt => rt.Id == sid && rt.RevokedAt == null);
                if (session is not null)
                {
                    session.RevokedAt = DateTime.UtcNow;
                    await db.SaveChangesAsync();
                }
            }

            await signInManager.SignOutAsync();
            return Results.Ok(new { ok = true, message = "Signed out cleanly." });
        }).WithGroupName("identity").WithTags("Auth & Tokens");

        app.MapGet("/api/auth/me", async (
            ClaimsPrincipal principal,
            UserManager<ApplicationUser> userManager,
            ApplicationDbContext db) =>
        {
            var user = await userManager.GetUserAsync(principal);
            if (user is null) return Results.Unauthorized();
            var roles = await userManager.GetRolesAsync(user);
            var vendor = await db.VendorProfiles.Where(v => v.UserId == user.Id).Select(v => new { v.Id, v.BusinessName, Status = v.Status.ToString() }).FirstOrDefaultAsync();
            var agent = await db.AgentProfiles.Where(a => a.UserId == user.Id).Select(a => new { a.Id, a.AgentCode, Status = a.Status.ToString() }).FirstOrDefaultAsync();
            return Results.Ok(new
            {
                user.Id,
                user.Email,
                user.FullName,
                user.PhoneNumber,
                user.EmailConfirmed,
                user.TwoFactorEnabled,
                authType = principal.Identity?.AuthenticationType,
                roles,
                vendor,
                agent
            });
        }).RequireAuthorization().WithGroupName("identity").WithTags("Auth & Tokens");

        app.MapGet("/api/auth/my-permissions", async (
            ClaimsPrincipal principal,
            UserManager<ApplicationUser> userManager,
            PermissionService perms) =>
        {
            var user = await userManager.GetUserAsync(principal);
            if (user is null) return Results.Unauthorized();
            var roles = await userManager.GetRolesAsync(user);
            var granted = await perms.GetGrantedPermissionsAsync(principal);
            return Results.Ok(new
            {
                user.Email,
                roles,
                permissions = granted.OrderBy(p => p).ToList()
            });
        }).RequireAuthorization().WithGroupName("identity").WithTags("Auth & Tokens");

        // 2. Sessions & Device Management
        app.MapGet("/api/auth/sessions", async (
            ClaimsPrincipal principal,
            ApplicationDbContext db) =>
        {
            var uid = principal.FindFirstValue(ClaimTypes.NameIdentifier);
            if (string.IsNullOrEmpty(uid)) return Results.Unauthorized();

            var sessions = await db.UserRefreshTokens
                .Where(rt => rt.UserId == uid && rt.RevokedAt == null && rt.ExpiresAt > DateTime.UtcNow)
                .OrderByDescending(rt => rt.IssuedAt)
                .Select(rt => new { rt.Id, rt.DeviceName, rt.IpAddress, rt.IssuedAt, rt.ExpiresAt })
                .ToListAsync();

            return Results.Ok(new { activeCount = sessions.Count, sessions });
        }).RequireAuthorization().WithGroupName("identity").WithTags("Sessions & Devices");

        app.MapDelete("/api/auth/sessions/{sessionId:int}", async (
            int sessionId,
            ClaimsPrincipal principal,
            ApplicationDbContext db,
            AuditService audit) =>
        {
            var uid = principal.FindFirstValue(ClaimTypes.NameIdentifier);
            if (string.IsNullOrEmpty(uid)) return Results.Unauthorized();

            var session = await db.UserRefreshTokens.FirstOrDefaultAsync(rt => rt.Id == sessionId && rt.UserId == uid);
            if (session is null) return Results.NotFound(new { ok = false, message = "Session not found." });

            session.RevokedAt = DateTime.UtcNow;
            await db.SaveChangesAsync();
            await audit.LogAsync(principal, "SessionRevoked", "UserRefreshToken", sessionId.ToString(), $"Revoked session on {session.DeviceName}.");
            return Results.Ok(new { ok = true, sessionId, revokedAt = session.RevokedAt });
        }).RequireAuthorization().WithGroupName("identity").WithTags("Sessions & Devices");

        app.MapPost("/api/auth/sessions/terminate-all", async (
            ClaimsPrincipal principal,
            SignInManager<ApplicationUser> signInManager,
            JwtTokenService jwt,
            AuditService audit) =>
        {
            var uid = principal.FindFirstValue(ClaimTypes.NameIdentifier);
            if (string.IsNullOrEmpty(uid)) return Results.Unauthorized();

            var count = await jwt.RevokeAllSessionsAsync(uid);
            await signInManager.SignOutAsync();
            await audit.LogAsync(principal, "AllSessionsTerminated", "ApplicationUser", uid, $"Terminated {count} active refresh sessions and rotated security stamp.");
            return Results.Ok(new { ok = true, revokedSessions = count, message = "All sessions terminated and existing JWTs invalidated." });
        }).RequireAuthorization().WithGroupName("identity").WithTags("Sessions & Devices");

        // 3. Customer OTP & Password Recovery
        app.MapPost("/api/auth/register-customer", async (
            ApiRegisterCustomerRequest req,
            UserManager<ApplicationUser> userManager,
            EmailService emails,
            IWebHostEnvironment env,
            IConfiguration config) =>
        {
            if (string.IsNullOrWhiteSpace(req.Email) || string.IsNullOrWhiteSpace(req.Password) || string.IsNullOrWhiteSpace(req.FullName))
                return Results.BadRequest(new { ok = false, message = "fullName, email, and password are required." });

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
        }).RequireRateLimiting("auth").WithGroupName("identity").WithTags("Customer OTP & Recovery");

        app.MapPost("/api/auth/verify-email-otp", async (
            HttpContext http,
            ApiVerifyOtpRequest req,
            UserManager<ApplicationUser> userManager,
            SignInManager<ApplicationUser> signInManager,
            JwtTokenService jwt) =>
        {
            var user = await userManager.FindByEmailAsync(req.Email.Trim());
            if (user is null) return Results.NotFound(new { ok = false, message = "User not found." });
            if (user.EmailConfirmed)
            {
                var existingToken = await jwt.IssueTokenAsync(user, http.Request.Headers.UserAgent.ToString(), http.Connection.RemoteIpAddress?.ToString());
                return Results.Ok(BuildAuthPayload(user, existingToken, "Email already confirmed."));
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
            var token = await jwt.IssueTokenAsync(user, http.Request.Headers.UserAgent.ToString(), http.Connection.RemoteIpAddress?.ToString());
            return Results.Ok(BuildAuthPayload(user, token, "Email verified and signed in."));
        }).RequireRateLimiting("auth").WithGroupName("identity").WithTags("Customer OTP & Recovery");

        app.MapPost("/api/auth/resend-email-otp", async (
            ApiEmailOnlyRequest req,
            UserManager<ApplicationUser> userManager,
            EmailService emails,
            IWebHostEnvironment env,
            IConfiguration config) =>
        {
            var user = await userManager.FindByEmailAsync(req.Email.Trim());
            if (user is null)
                return Results.Ok(new { ok = true, message = "If that account exists, a fresh verification code has been dispatched." });
            if (user.EmailConfirmed)
                return Results.Ok(new { ok = true, message = "Email is already verified." });

            var otp = RandomNumberGenerator.GetInt32(100000, 1000000).ToString();
            user.EmailOtpCode = otp;
            user.EmailOtpExpiresAt = DateTime.UtcNow.AddMinutes(10);
            user.EmailOtpAttempts = 0;
            await userManager.UpdateAsync(user);
            await emails.SendOtpEmailAsync(user.Email!, user.FullName, otp);

            var showDevOtp = env.IsDevelopment() && string.IsNullOrWhiteSpace(config["Email:SmtpHost"]);
            return Results.Ok(new { ok = true, message = "Fresh 6-digit verification code sent.", devPreviewOtp = showDevOtp ? otp : null });
        }).RequireRateLimiting("auth").WithGroupName("identity").WithTags("Customer OTP & Recovery");

        app.MapPost("/api/auth/forgot-password", async (
            ApiEmailOnlyRequest req,
            UserManager<ApplicationUser> userManager,
            EmailService emails,
            IWebHostEnvironment env,
            IConfiguration config) =>
        {
            var user = await userManager.FindByEmailAsync(req.Email.Trim());
            if (user is null)
                return Results.Ok(new { ok = true, message = "If that email is registered, a password reset code has been sent." });

            var otp = RandomNumberGenerator.GetInt32(100000, 1000000).ToString();
            user.EmailOtpCode = otp;
            user.EmailOtpExpiresAt = DateTime.UtcNow.AddMinutes(10);
            user.EmailOtpAttempts = 0;
            await userManager.UpdateAsync(user);
            await emails.SendOtpEmailAsync(user.Email!, user.FullName, otp);

            var showDevOtp = env.IsDevelopment() && string.IsNullOrWhiteSpace(config["Email:SmtpHost"]);
            return Results.Ok(new { ok = true, message = "Password reset code dispatched.", devPreviewOtp = showDevOtp ? otp : null });
        }).RequireRateLimiting("auth").WithGroupName("identity").WithTags("Customer OTP & Recovery");

        app.MapPost("/api/auth/reset-password", async (
            ApiResetPasswordRequest req,
            UserManager<ApplicationUser> userManager,
            JwtTokenService jwt,
            AuditService audit) =>
        {
            var user = await userManager.FindByEmailAsync(req.Email.Trim());
            if (user is null) return Results.BadRequest(new { ok = false, message = "Invalid reset request." });
            if (user.EmailOtpAttempts >= 5 || string.IsNullOrEmpty(user.EmailOtpCode) || user.EmailOtpExpiresAt < DateTime.UtcNow)
                return Results.BadRequest(new { ok = false, message = "Reset OTP expired or attempts exceeded." });

            if (user.EmailOtpCode != req.OtpCode.Trim())
            {
                user.EmailOtpAttempts++;
                await userManager.UpdateAsync(user);
                return Results.BadRequest(new { ok = false, message = "Invalid OTP code." });
            }

            var resetToken = await userManager.GeneratePasswordResetTokenAsync(user);
            var res = await userManager.ResetPasswordAsync(user, resetToken, req.NewPassword);
            if (!res.Succeeded)
                return Results.BadRequest(new { ok = false, errors = res.Errors.Select(e => e.Description) });

            user.EmailOtpCode = null;
            user.EmailOtpExpiresAt = null;
            user.EmailOtpAttempts = 0;
            await userManager.UpdateAsync(user);
            await jwt.RevokeAllSessionsAsync(user.Id);
            await audit.LogAsync(new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.Email, user.Email ?? "") })), "PasswordReset", "ApplicationUser", user.Id, "Password reset via OTP and all previous sessions revoked.");
            return Results.Ok(new { ok = true, message = "Password updated. All previous sessions were revoked." });
        }).RequireRateLimiting("auth").WithGroupName("identity").WithTags("Customer OTP & Recovery");

        app.MapPost("/api/auth/change-password", async (
            ApiChangePasswordRequest req,
            ClaimsPrincipal principal,
            UserManager<ApplicationUser> userManager,
            JwtTokenService jwt,
            AuditService audit) =>
        {
            var user = await userManager.GetUserAsync(principal);
            if (user is null) return Results.Unauthorized();

            var res = await userManager.ChangePasswordAsync(user, req.CurrentPassword, req.NewPassword);
            if (!res.Succeeded)
                return Results.BadRequest(new { ok = false, errors = res.Errors.Select(e => e.Description) });

            await jwt.RevokeAllSessionsAsync(user.Id);
            var fresh = await jwt.IssueTokenAsync(user, "Password-Change Session");
            await audit.LogAsync(principal, "PasswordChanged", "ApplicationUser", user.Id, "User changed password and rotated security stamp.");
            return Results.Ok(BuildAuthPayload(user, fresh, "Password changed. A new JWT has been issued."));
        }).RequireAuthorization().WithGroupName("identity").WithTags("Customer OTP & Recovery");

        // 4. 2FA / TOTP & Backup Codes
        app.MapPost("/api/auth/2fa/setup", async (
            ClaimsPrincipal principal,
            UserManager<ApplicationUser> userManager,
            UrlEncoder urlEncoder) =>
        {
            var user = await userManager.GetUserAsync(principal);
            if (user is null) return Results.Unauthorized();

            var unformattedKey = await userManager.GetAuthenticatorKeyAsync(user);
            if (string.IsNullOrEmpty(unformattedKey))
            {
                await userManager.ResetAuthenticatorKeyAsync(user);
                unformattedKey = await userManager.GetAuthenticatorKeyAsync(user);
            }

            var email = user.Email ?? "user@atelierverve.com";
            var otpauthUri = $"otpauth://totp/{urlEncoder.Encode("AtelierVerve")}:{urlEncoder.Encode(email)}?secret={unformattedKey}&issuer={urlEncoder.Encode("AtelierVerve")}&digits=6";
            return Results.Ok(new
            {
                ok = true,
                twoFactorEnabled = await userManager.GetTwoFactorEnabledAsync(user),
                sharedKey = unformattedKey,
                authenticatorUri = otpauthUri
            });
        }).RequireAuthorization().WithGroupName("identity").WithTags("2FA & TOTP Security");

        app.MapPost("/api/auth/2fa/enable", async (
            ApiTotpCodeRequest req,
            ClaimsPrincipal principal,
            UserManager<ApplicationUser> userManager,
            AuditService audit) =>
        {
            var user = await userManager.GetUserAsync(principal);
            if (user is null) return Results.Unauthorized();

            var code = req.Code.Replace(" ", "").Replace("-", "");
            var valid = await userManager.VerifyTwoFactorTokenAsync(user, userManager.Options.Tokens.AuthenticatorTokenProvider, code);
            if (!valid)
                return Results.BadRequest(new { ok = false, message = "Invalid 6-digit authenticator code." });

            await userManager.SetTwoFactorEnabledAsync(user, true);
            var recoveryCodes = (await userManager.GenerateNewTwoFactorRecoveryCodesAsync(user, 8))?.ToList() ?? new List<string>();
            await audit.LogAsync(principal, "TotpEnabled", "ApplicationUser", user.Id, "Enabled TOTP 2FA and issued 8 recovery codes.");
            return Results.Ok(new { ok = true, twoFactorEnabled = true, recoveryCodes });
        }).RequireAuthorization().WithGroupName("identity").WithTags("2FA & TOTP Security");

        app.MapPost("/api/auth/2fa/disable", async (
            ApiTotpCodeRequest req,
            ClaimsPrincipal principal,
            UserManager<ApplicationUser> userManager,
            AuditService audit) =>
        {
            var user = await userManager.GetUserAsync(principal);
            if (user is null) return Results.Unauthorized();

            var roles = await userManager.GetRolesAsync(user);
            if (roles.Any(r => AdminRoles.Contains(r, StringComparer.OrdinalIgnoreCase) || r.Equals("Vendor", StringComparison.OrdinalIgnoreCase)))
                return Results.Json(new { ok = false, message = "Admin and Vendor accounts are required to maintain 2FA." }, statusCode: StatusCodes.Status403Forbidden);

            var code = req.Code.Replace(" ", "").Replace("-", "");
            var valid = await userManager.VerifyTwoFactorTokenAsync(user, userManager.Options.Tokens.AuthenticatorTokenProvider, code);
            if (!valid)
                return Results.BadRequest(new { ok = false, message = "Invalid 6-digit authenticator code." });

            await userManager.SetTwoFactorEnabledAsync(user, false);
            await audit.LogAsync(principal, "TotpDisabled", "ApplicationUser", user.Id, "Disabled TOTP 2FA.");
            return Results.Ok(new { ok = true, twoFactorEnabled = false });
        }).RequireAuthorization().WithGroupName("identity").WithTags("2FA & TOTP Security");

        app.MapPost("/api/auth/2fa/backup-codes/regenerate", async (
            ApiTotpCodeRequest req,
            ClaimsPrincipal principal,
            UserManager<ApplicationUser> userManager,
            AuditService audit) =>
        {
            var user = await userManager.GetUserAsync(principal);
            if (user is null) return Results.Unauthorized();
            if (!await userManager.GetTwoFactorEnabledAsync(user))
                return Results.BadRequest(new { ok = false, message = "Enable 2FA first before regenerating recovery codes." });

            var code = req.Code.Replace(" ", "").Replace("-", "");
            var valid = await userManager.VerifyTwoFactorTokenAsync(user, userManager.Options.Tokens.AuthenticatorTokenProvider, code);
            if (!valid)
                return Results.BadRequest(new { ok = false, message = "Valid TOTP code required to regenerate backup codes." });

            var recoveryCodes = (await userManager.GenerateNewTwoFactorRecoveryCodesAsync(user, 8))?.ToList() ?? new List<string>();
            await audit.LogAsync(principal, "BackupCodesRegenerated", "ApplicationUser", user.Id, "Regenerated 8 two-factor recovery codes.");
            return Results.Ok(new { ok = true, recoveryCodes });
        }).RequireAuthorization().WithGroupName("identity").WithTags("2FA & TOTP Security");

        // 5. Social OAuth & Severity-Based Role Onboarding
        app.MapPost("/api/auth/external-oauth", async (
            HttpContext http,
            ApiExternalOAuthRequest req,
            UserManager<ApplicationUser> userManager,
            SignInManager<ApplicationUser> signInManager,
            ApplicationDbContext db,
            JwtTokenService jwt) =>
        {
            var provider = req.Provider.Equals("Apple", StringComparison.OrdinalIgnoreCase) ? "Apple" : "Google";
            var role = AllowedSocialRoles.FirstOrDefault(r => r.Equals(req.Role?.Trim(), StringComparison.OrdinalIgnoreCase)) ?? "Customer";

            var user = await userManager.FindByEmailAsync(req.Email.Trim());
            if (user is not null)
            {
                var existingRoles = await userManager.GetRolesAsync(user);
                if (existingRoles.Any(r => AdminRoles.Contains(r, StringComparer.OrdinalIgnoreCase)))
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
            var token = await jwt.IssueTokenAsync(user, $"{provider} OAuth Client", http.Connection.RemoteIpAddress?.ToString());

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
                refreshToken = token.RefreshToken,
                tokenType = token.TokenType,
                expiresInMinutes = token.ExpiresInMinutes,
                expiresAtUtc = token.ExpiresAtUtc,
                sessionId = token.SessionId
            });
        }).RequireRateLimiting("auth").WithGroupName("identity").WithTags("Social OAuth (Non-Admin)");

        app.MapPost("/api/auth/complete-onboarding", async (
            ApiCompleteOnboardingRequest req,
            ClaimsPrincipal principal,
            UserManager<ApplicationUser> userManager,
            ApplicationDbContext db) =>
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

        // 6. Profile & Account Self-Service
        app.MapGet("/api/auth/profile", async (ClaimsPrincipal principal, UserManager<ApplicationUser> userManager) =>
        {
            var user = await userManager.GetUserAsync(principal);
            if (user is null) return Results.Unauthorized();
            return Results.Ok(new
            {
                user.Email,
                user.FullName,
                user.PhoneNumber,
                user.DefaultShippingAddress,
                user.City,
                user.PostalCode,
                user.Country,
                user.CreatedAt
            });
        }).RequireAuthorization().WithGroupName("identity").WithTags("Profile & Account");

        app.MapPut("/api/auth/profile", async (
            ApiUpdateProfileRequest req,
            ClaimsPrincipal principal,
            UserManager<ApplicationUser> userManager) =>
        {
            var user = await userManager.GetUserAsync(principal);
            if (user is null) return Results.Unauthorized();

            if (!string.IsNullOrWhiteSpace(req.FullName)) user.FullName = req.FullName.Trim();
            if (req.PhoneNumber is not null) user.PhoneNumber = req.PhoneNumber.Trim();
            if (req.DefaultShippingAddress is not null) user.DefaultShippingAddress = req.DefaultShippingAddress.Trim();
            if (req.City is not null) user.City = req.City.Trim();
            if (req.PostalCode is not null) user.PostalCode = req.PostalCode.Trim();
            if (req.Country is not null) user.Country = req.Country.Trim();

            var res = await userManager.UpdateAsync(user);
            if (!res.Succeeded) return Results.BadRequest(new { ok = false, errors = res.Errors.Select(e => e.Description) });

            return Results.Ok(new { ok = true, user.FullName, user.PhoneNumber, user.DefaultShippingAddress, user.City, user.PostalCode, user.Country });
        }).RequireAuthorization().WithGroupName("identity").WithTags("Profile & Account");

        app.MapDelete("/api/auth/account", async (
            ClaimsPrincipal principal,
            UserManager<ApplicationUser> userManager,
            SignInManager<ApplicationUser> signInManager,
            ApplicationDbContext db,
            JwtTokenService jwt,
            AuditService audit) =>
        {
            var user = await userManager.GetUserAsync(principal);
            if (user is null) return Results.Unauthorized();

            var roles = await userManager.GetRolesAsync(user);
            if (roles.Any(r => AdminRoles.Contains(r, StringComparer.OrdinalIgnoreCase)))
                return Results.Json(new { ok = false, message = "Administrator accounts must be deactivated by a SuperAdmin." }, statusCode: StatusCodes.Status403Forbidden);

            var hasHeldEscrow = await db.VendorOrders.AnyAsync(vo => vo.Vendor != null && vo.Vendor.UserId == user.Id && vo.EscrowStatus == EscrowStatus.HeldInEscrow);
            if (hasHeldEscrow)
                return Results.BadRequest(new { ok = false, message = "Cannot delete vendor account while escrow payouts remain held." });

            await jwt.RevokeAllSessionsAsync(user.Id);
            await signInManager.SignOutAsync();
            await userManager.SetLockoutEndDateAsync(user, DateTimeOffset.UtcNow.AddYears(100));
            await audit.LogAsync(principal, "AccountDeactivated", "ApplicationUser", user.Id, $"Self-service deactivation for {user.Email}.");
            return Results.Ok(new { ok = true, message = "Account deactivated and all active sessions revoked." });
        }).RequireAuthorization().WithGroupName("identity").WithTags("Profile & Account");

        return app;
    }

    private static object BuildAuthPayload(ApplicationUser user, JwtIssueResult token, string? message = null) => new
    {
        ok = true,
        message,
        email = user.Email,
        fullName = user.FullName,
        roles = token.Roles,
        permissions = token.Permissions,
        accessToken = token.AccessToken,
        refreshToken = token.RefreshToken,
        tokenType = token.TokenType,
        expiresInMinutes = token.ExpiresInMinutes,
        expiresAtUtc = token.ExpiresAtUtc,
        sessionId = token.SessionId
    };
}

public record ApiLoginRequest(string Email, string Password, string? TwoFactorCode = null, string? DeviceName = null);
public record ApiRefreshTokenRequest(string RefreshToken, string? DeviceName = null);
public record ApiLogoutRequest(string? RefreshToken = null);
public record ApiRegisterCustomerRequest(string FullName, string Email, string Password);
public record ApiVerifyOtpRequest(string Email, string OtpCode);
public record ApiEmailOnlyRequest(string Email);
public record ApiResetPasswordRequest(string Email, string OtpCode, string NewPassword);
public record ApiChangePasswordRequest(string CurrentPassword, string NewPassword);
public record ApiTotpCodeRequest(string Code);
public record ApiExternalOAuthRequest(string Provider, string Email, string? FullName, string? Role = "Customer");
public record ApiCompleteOnboardingRequest(string? PhoneNumber, string? ShippingAddress, string? City, string? Country, string? BusinessName, string? RegistrationNumber, string? BankName, string? BankAccountName, string? BankAccountLast4);
public record ApiUpdateProfileRequest(string? FullName, string? PhoneNumber, string? DefaultShippingAddress, string? City, string? PostalCode, string? Country);
