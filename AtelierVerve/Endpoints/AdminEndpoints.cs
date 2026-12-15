using System.Security.Claims;
using System.Text.RegularExpressions;
using AtelierVerve.Data;
using AtelierVerve.Models;
using AtelierVerve.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace AtelierVerve.Endpoints;

public static class AdminEndpoints
{
    public static WebApplication MapAdminEndpoints(this WebApplication app)
    {
        // 1. Overview & Margin Intelligence
        app.MapGet("/api/admin/dashboard/overview", async (
            ClaimsPrincipal principal,
            PermissionService perms,
            ApplicationDbContext db) =>
        {
            if (!await perms.HasPermissionAsync(principal, AppPermissions.DashboardView))
                return Results.Forbid();

            var totalRevenue = await db.Orders.Where(o => o.PaymentStatus == PaymentStatus.Paid).SumAsync(o => (decimal?)o.TotalAmount) ?? 0m;
            var totalOrders = await db.Orders.CountAsync();
            var pendingOrders = await db.Orders.CountAsync(o => o.Status == OrderStatus.Paid || o.Status == OrderStatus.Processing);
            var activeProducts = await db.Products.CountAsync(p => p.IsActive);
            var lowStockProducts = await db.Products.CountAsync(p => p.IsActive && p.StockQuantity <= 5);
            var pendingVendors = await db.VendorProfiles.CountAsync(v => v.Status == VendorVerificationStatus.PendingReview);
            var pendingAgents = await db.AgentProfiles.CountAsync(a => a.Status == AgentVerificationStatus.PendingReview);
            var heldEscrow = await db.VendorOrders.Where(vo => vo.EscrowStatus == EscrowStatus.HeldInEscrow).SumAsync(vo => (decimal?)vo.NetVendorPayout) ?? 0m;

            return Results.Ok(new
            {
                totalRevenue,
                totalOrders,
                pendingOrders,
                activeProducts,
                lowStockProducts,
                pendingVendors,
                pendingAgents,
                heldEscrow
            });
        }).RequireAuthorization("RequireAdmin").WithGroupName("admin").WithTags("Overview & Margins");

        app.MapGet("/api/margins/summary", async (
            ClaimsPrincipal principal,
            PermissionService perms,
            ApplicationDbContext db,
            MarginIntelligenceService margins) =>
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
        }).RequireAuthorization("RequireAdmin").WithGroupName("admin").WithTags("Overview & Margins");

        app.MapGet("/api/margins/simulate-voucher", async (
            int productId,
            decimal discountPercent,
            ClaimsPrincipal principal,
            PermissionService perms,
            ApplicationDbContext db,
            MarginIntelligenceService margins) =>
        {
            if (!await perms.HasPermissionAsync(principal, AppPermissions.MarginsView))
                return Results.Forbid();

            var prod = await db.Products.Include(p => p.Category).FirstOrDefaultAsync(p => p.Id == productId);
            if (prod is null) return Results.NotFound(new { ok = false, message = "Product not found." });

            var analysis = margins.AnalyzeProduct(prod);
            var disc = Math.Clamp(discountPercent, 0m, 90m);
            var effectivePrice = Math.Round(prod.Price * (1m - (disc / 100m)), 2);
            var fees = Math.Round(effectivePrice * (analysis.FeePercent / 100m), 2);
            var simulatedNet = Math.Round(effectivePrice - fees - analysis.TotalUnitCost, 2);
            var simulatedMarginPct = effectivePrice > 0 ? Math.Round((simulatedNet / effectivePrice) * 100m, 1) : 0m;

            return Results.Ok(new
            {
                product = prod.Name,
                sellingPrice = prod.Price,
                requestedDiscountPercent = disc,
                effectivePrice,
                simulatedNetProfit = simulatedNet,
                simulatedMarginPercent = simulatedMarginPct,
                targetMinMarginPercent = analysis.TargetMinMarginPercent,
                maxSafeVoucherPercent = analysis.MaxSafeVoucherPercent,
                breakEvenVoucherPercent = analysis.BreakEvenVoucherPercent,
                isProfitSafe = disc <= analysis.MaxSafeVoucherPercent && simulatedNet > 0,
                advisory = analysis.Recommendation
            });
        }).RequireAuthorization("RequireAdmin").WithGroupName("admin").WithTags("Overview & Margins");

        // 2. Orders & Fulfillment Governance
        app.MapGet("/api/admin/orders", async (
            string? status,
            string? search,
            int page = 1,
            int pageSize = 25,
            ClaimsPrincipal principal = null!,
            PermissionService perms = null!,
            ApplicationDbContext db = null!) =>
        {
            if (!await perms.HasPermissionAsync(principal, AppPermissions.OrdersViewAll))
                return Results.Forbid();

            page = Math.Max(1, page);
            pageSize = Math.Clamp(pageSize, 1, 100);

            var q = db.Orders.Include(o => o.Items).AsQueryable();
            if (!string.IsNullOrWhiteSpace(status) && Enum.TryParse<OrderStatus>(status, true, out var parsedStatus))
                q = q.Where(o => o.Status == parsedStatus);
            if (!string.IsNullOrWhiteSpace(search))
            {
                var s = search.Trim().ToLower();
                q = q.Where(o => o.OrderNumber.ToLower().Contains(s) || o.CustomerEmail.ToLower().Contains(s) || o.CustomerName.ToLower().Contains(s));
            }

            var total = await q.CountAsync();
            var items = await q.OrderByDescending(o => o.CreatedAt).Skip((page - 1) * pageSize).Take(pageSize).Select(o => new
            {
                o.Id,
                o.OrderNumber,
                o.CustomerName,
                o.CustomerEmail,
                o.TotalAmount,
                Status = o.Status.ToString(),
                PaymentStatus = o.PaymentStatus.ToString(),
                o.CarrierName,
                o.TrackingNumber,
                o.CreatedAt
            }).ToListAsync();

            return Results.Ok(new { page, pageSize, totalCount = total, items });
        }).RequireAuthorization("RequireAdmin").WithGroupName("admin").WithTags("Orders & Fulfillment");

        app.MapPost("/api/admin/orders/{orderNumber}/status", async (
            string orderNumber,
            ApiAdminOrderStatusRequest req,
            ClaimsPrincipal principal,
            PermissionService perms,
            ApplicationDbContext db,
            EmailService emails,
            AuditService audit) =>
        {
            if (!await perms.HasPermissionAsync(principal, AppPermissions.OrdersUpdateStatus))
                return Results.Forbid();

            if (!Enum.TryParse<OrderStatus>(req.Status, true, out var nextStatus))
                return Results.BadRequest(new { ok = false, message = "Invalid OrderStatus value." });

            var order = await db.Orders.FirstOrDefaultAsync(o => o.OrderNumber == orderNumber.Trim());
            if (order is null) return Results.NotFound(new { ok = false, message = "Order not found." });

            var previous = order.Status;
            order.Status = nextStatus;
            if (!string.IsNullOrWhiteSpace(req.CarrierName)) order.CarrierName = req.CarrierName.Trim();
            if (!string.IsNullOrWhiteSpace(req.TrackingNumber)) order.TrackingNumber = req.TrackingNumber.Trim();
            if (nextStatus == OrderStatus.Shipped && order.ShippedAt is null) order.ShippedAt = DateTime.UtcNow;
            if (nextStatus == OrderStatus.Delivered && order.DeliveredAt is null) order.DeliveredAt = DateTime.UtcNow;

            var subOrders = await db.VendorOrders.Where(vo => vo.OrderId == order.Id).ToListAsync();
            foreach (var vo in subOrders)
            {
                vo.FulfillmentStatus = nextStatus;
                if (nextStatus == OrderStatus.Delivered)
                {
                    vo.DeliveredAt = order.DeliveredAt;
                    if (vo.EscrowStatus == EscrowStatus.HeldInEscrow)
                    {
                        vo.EscrowStatus = EscrowStatus.Released;
                        vo.ReleasedAt = DateTime.UtcNow;
                    }
                }
            }

            if (nextStatus == OrderStatus.Delivered)
            {
                var agentComms = await db.AgentCommissionOrders.Where(c => c.OrderId == order.Id && c.Status == CommissionStatus.HeldUntilDelivery).ToListAsync();
                foreach (var c in agentComms) c.Status = CommissionStatus.AvailableForPayout;
            }

            await db.SaveChangesAsync();
            await audit.LogAsync(principal, "OrderStatusUpdated", "Order", order.OrderNumber, $"{previous} -> {nextStatus} (Tracking: {order.TrackingNumber ?? "none"})");
            if (nextStatus is OrderStatus.Shipped or OrderStatus.Delivered)
                await emails.SendShippingNotificationAsync(order);

            return Results.Ok(new { ok = true, order.OrderNumber, previousStatus = previous.ToString(), status = nextStatus.ToString(), order.CarrierName, order.TrackingNumber });
        }).RequireAuthorization("RequireAdmin").WithGroupName("admin").WithTags("Orders & Fulfillment");

        // 3. Catalog, Discounts & AI Drafting
        app.MapPost("/api/admin/products", async (
            ApiAdminProductRequest req,
            ClaimsPrincipal principal,
            PermissionService perms,
            ApplicationDbContext db,
            AuditService audit) =>
        {
            if (!await perms.HasPermissionAsync(principal, AppPermissions.CatalogCreateEdit))
                return Results.Forbid();

            if (!await db.Categories.AnyAsync(c => c.Id == req.CategoryId))
                return Results.BadRequest(new { ok = false, message = "Invalid categoryId." });

            var slug = Regex.Replace(req.Name.ToLowerInvariant().Trim(), @"[^a-z0-9\s-]", "");
            slug = Regex.Replace(slug, @"\s+", "-").Trim('-');
            if (await db.Products.AnyAsync(p => p.Slug == slug)) slug = $"{slug}-{Random.Shared.Next(100, 999)}";

            var sku = string.IsNullOrWhiteSpace(req.Sku) ? $"AV-{Random.Shared.Next(10000, 99999)}" : req.Sku.Trim().ToUpperInvariant();
            if (await db.Products.AnyAsync(p => p.Sku == sku))
                return Results.BadRequest(new { ok = false, message = $"SKU {sku} already exists." });

            var prod = new Product
            {
                Name = req.Name.Trim(),
                Slug = slug,
                Sku = sku,
                CategoryId = req.CategoryId,
                Price = req.Price,
                CompareAtPrice = req.CompareAtPrice,
                CostPrice = req.CostPrice,
                PackagingCost = req.PackagingCost,
                TargetMinMarginPercent = req.TargetMinMarginPercent,
                StockQuantity = Math.Max(0, req.StockQuantity),
                AvailableSizes = string.IsNullOrWhiteSpace(req.AvailableSizes) ? "XS,S,M,L,XL" : req.AvailableSizes.Trim(),
                Material = string.IsNullOrWhiteSpace(req.Material) ? "100% Organic Cotton" : req.Material.Trim(),
                ShortDescription = req.ShortDescription?.Trim() ?? "",
                Description = req.Description?.Trim() ?? "",
                ImageUrl = string.IsNullOrWhiteSpace(req.ImageUrl) ? "/images/products/placeholder.svg" : req.ImageUrl.Trim(),
                IsFeatured = req.IsFeatured,
                IsActive = true
            };
            db.Products.Add(prod);
            await db.SaveChangesAsync();
            await audit.LogAsync(principal, "AdminProductCreated", "Product", prod.Id.ToString(), $"Created {prod.Name} ({prod.Sku}) at ${prod.Price:N2}.");
            return Results.Ok(new { ok = true, prod.Id, prod.Name, prod.Sku, prod.Slug });
        }).RequireAuthorization("RequireAdmin").WithGroupName("admin").WithTags("Catalog & Promos");

        app.MapDelete("/api/admin/products/{productId:int}", async (
            int productId,
            ClaimsPrincipal principal,
            PermissionService perms,
            ApplicationDbContext db,
            AuditService audit) =>
        {
            if (!await perms.HasPermissionAsync(principal, AppPermissions.CatalogDelete))
                return Results.Forbid();

            var prod = await db.Products.FindAsync(productId);
            if (prod is null) return Results.NotFound(new { ok = false, message = "Product not found." });

            prod.IsActive = false;
            await db.SaveChangesAsync();
            await audit.LogAsync(principal, "ProductDeactivated", "Product", prod.Id.ToString(), $"Deactivated {prod.Name} ({prod.Sku}).");
            return Results.Ok(new { ok = true, prod.Id, prod.IsActive });
        }).RequireAuthorization("RequireAdmin").WithGroupName("admin").WithTags("Catalog & Promos");

        app.MapPost("/api/admin/ai-draft-copy", async (
            AiDraftCopyRequest req,
            ClaimsPrincipal user,
            PermissionService perms,
            AiAssistantService ai) =>
        {
            if (!await perms.HasPermissionAsync(user, AppPermissions.CatalogCreateEdit))
                return Results.Forbid();

            var draft = await ai.DraftProductCopyAsync(req.Name ?? "", req.Category ?? "", req.Material ?? "", req.Price);
            return Results.Ok(draft);
        }).RequireAuthorization("RequireAdmin").WithGroupName("admin").WithTags("Catalog & Promos");

        app.MapGet("/api/admin/discounts", async (ClaimsPrincipal principal, PermissionService perms, ApplicationDbContext db) =>
        {
            if (!await perms.HasPermissionAsync(principal, AppPermissions.DiscountsManage))
                return Results.Forbid();

            var codes = await db.DiscountCodes.OrderByDescending(d => d.CreatedAt).ToListAsync();
            return Results.Ok(codes);
        }).RequireAuthorization("RequireAdmin").WithGroupName("admin").WithTags("Catalog & Promos");

        app.MapPost("/api/admin/discounts", async (
            ApiCreateDiscountRequest req,
            ClaimsPrincipal principal,
            PermissionService perms,
            ApplicationDbContext db,
            AuditService audit) =>
        {
            if (!await perms.HasPermissionAsync(principal, AppPermissions.DiscountsManage))
                return Results.Forbid();

            var code = req.Code.Trim().ToUpperInvariant();
            if (string.IsNullOrWhiteSpace(code)) return Results.BadRequest(new { ok = false, message = "Code is required." });
            if (await db.DiscountCodes.AnyAsync(d => d.Code == code))
                return Results.BadRequest(new { ok = false, message = $"Discount code {code} already exists." });

            var discount = new DiscountCode
            {
                Code = code,
                Description = req.Description?.Trim() ?? "",
                Type = req.Type,
                Value = req.Value,
                MinOrderAmount = req.MinOrderAmount,
                MaxUses = req.MaxUses,
                ExpiresAt = req.ExpiresAt,
                IsActive = true
            };
            db.DiscountCodes.Add(discount);
            await db.SaveChangesAsync();
            await audit.LogAsync(principal, "DiscountCreated", "DiscountCode", code, $"{discount.Type} {discount.Value}");
            return Results.Ok(discount);
        }).RequireAuthorization("RequireAdmin").WithGroupName("admin").WithTags("Catalog & Promos");

        app.MapPatch("/api/admin/discounts/{id:int}/toggle", async (
            int id,
            ClaimsPrincipal principal,
            PermissionService perms,
            ApplicationDbContext db,
            AuditService audit) =>
        {
            if (!await perms.HasPermissionAsync(principal, AppPermissions.DiscountsManage))
                return Results.Forbid();

            var code = await db.DiscountCodes.FindAsync(id);
            if (code is null) return Results.NotFound(new { ok = false, message = "Discount code not found." });

            code.IsActive = !code.IsActive;
            await db.SaveChangesAsync();
            await audit.LogAsync(principal, "DiscountToggled", "DiscountCode", code.Code, $"IsActive -> {code.IsActive}");
            return Results.Ok(new { ok = true, code.Id, code.Code, code.IsActive });
        }).RequireAuthorization("RequireAdmin").WithGroupName("admin").WithTags("Catalog & Promos");

        // 4. KYB, Vendors, Agents & Escrow Governance
        app.MapGet("/api/admin/vendors", async (
            string? status,
            ClaimsPrincipal principal,
            PermissionService perms,
            ApplicationDbContext db) =>
        {
            if (!await perms.HasPermissionAsync(principal, AppPermissions.VendorsApprove))
                return Results.Forbid();

            var q = db.VendorProfiles.Include(v => v.User).Include(v => v.Products).AsQueryable();
            if (!string.IsNullOrWhiteSpace(status) && Enum.TryParse<VendorVerificationStatus>(status, true, out var st))
                q = q.Where(v => v.Status == st);

            var list = await q.OrderBy(v => v.Status).ThenByDescending(v => v.CreatedAt).Select(v => new
            {
                v.Id,
                v.BusinessName,
                VendorType = v.VendorType.ToString(),
                v.RegistrationNumber,
                v.WarehouseCity,
                v.WarehouseCountry,
                v.CommissionRatePercent,
                Status = v.Status.ToString(),
                HasKybDocument = !string.IsNullOrEmpty(v.KybDocumentPath),
                OwnerEmail = v.User != null ? v.User.Email : null,
                ProductCount = v.Products.Count,
                v.CreatedAt
            }).ToListAsync();

            return Results.Ok(list);
        }).RequireAuthorization("RequireAdmin").WithGroupName("admin").WithTags("KYB, Vendors & Escrow");

        app.MapPost("/api/admin/vendors/{vendorId:int}/review", async (
            int vendorId,
            ApiVendorReviewRequest req,
            ClaimsPrincipal principal,
            PermissionService perms,
            ApplicationDbContext db,
            EmailService emails,
            AuditService audit) =>
        {
            if (!await perms.HasPermissionAsync(principal, AppPermissions.VendorsApprove))
                return Results.Forbid();

            var vendor = await db.VendorProfiles.Include(v => v.User).FirstOrDefaultAsync(v => v.Id == vendorId);
            if (vendor is null) return Results.NotFound(new { ok = false, message = "Vendor not found." });

            vendor.Status = req.Decision;
            vendor.ReviewNotes = req.ReviewNotes?.Trim();
            vendor.ReviewedByEmail = principal.FindFirstValue(ClaimTypes.Email) ?? principal.Identity?.Name;
            vendor.ReviewedAt = DateTime.UtcNow;
            await db.SaveChangesAsync();

            if (!string.IsNullOrEmpty(vendor.User?.Email))
                await emails.SendAsync(vendor.User.Email, $"Vendor KYB Review: {vendor.Status}", $"<p>Your business <strong>{vendor.BusinessName}</strong> status is now <strong>{vendor.Status}</strong>. {req.ReviewNotes}</p>");

            await audit.LogAsync(principal, "VendorKybReviewed", "VendorProfile", vendor.Id.ToString(), $"{vendor.BusinessName} -> {vendor.Status}");
            return Results.Ok(new { ok = true, vendor.Id, vendor.BusinessName, status = vendor.Status.ToString(), vendor.ReviewedAt });
        }).RequireAuthorization("RequireAdmin").WithGroupName("admin").WithTags("KYB, Vendors & Escrow");

        app.MapGet("/api/admin/vendors/escrows", async (ClaimsPrincipal principal, PermissionService perms, ApplicationDbContext db) =>
        {
            if (!await perms.HasPermissionAsync(principal, AppPermissions.VendorsApprove))
                return Results.Forbid();

            var escrows = await db.VendorOrders
                .Include(vo => vo.Vendor)
                .OrderBy(vo => vo.EscrowStatus)
                .ThenByDescending(vo => vo.CreatedAt)
                .Select(vo => new
                {
                    vo.Id,
                    vo.OrderNumber,
                    VendorName = vo.Vendor != null ? vo.Vendor.BusinessName : "",
                    vo.GrossAmount,
                    vo.PlatformCommission,
                    vo.NetVendorPayout,
                    FulfillmentStatus = vo.FulfillmentStatus.ToString(),
                    EscrowStatus = vo.EscrowStatus.ToString(),
                    vo.ReleasedAt,
                    vo.CreatedAt
                })
                .ToListAsync();

            return Results.Ok(escrows);
        }).RequireAuthorization("RequireAdmin").WithGroupName("admin").WithTags("KYB, Vendors & Escrow");

        app.MapPost("/api/admin/vendors/escrows/{vendorOrderId:int}/release", async (
            int vendorOrderId,
            ClaimsPrincipal principal,
            PermissionService perms,
            ApplicationDbContext db,
            AuditService audit) =>
        {
            if (!await perms.HasPermissionAsync(principal, AppPermissions.VendorsApprove))
                return Results.Forbid();

            var vo = await db.VendorOrders.Include(x => x.Vendor).FirstOrDefaultAsync(x => x.Id == vendorOrderId);
            if (vo is null) return Results.NotFound(new { ok = false, message = "Escrow record not found." });
            if (vo.EscrowStatus == EscrowStatus.Released)
                return Results.Ok(new { ok = true, message = "Escrow already released.", vo.Id, vo.ReleasedAt });

            vo.EscrowStatus = EscrowStatus.Released;
            vo.ReleasedAt = DateTime.UtcNow;
            await db.SaveChangesAsync();
            await audit.LogAsync(principal, "EscrowReleased", "VendorOrder", vo.Id.ToString(), $"Released ${vo.NetVendorPayout:N2} for order {vo.OrderNumber} to {vo.Vendor?.BusinessName}.");
            return Results.Ok(new { ok = true, vo.Id, vo.OrderNumber, payout = vo.NetVendorPayout, status = vo.EscrowStatus.ToString(), vo.ReleasedAt });
        }).RequireAuthorization("RequireAdmin").WithGroupName("admin").WithTags("KYB, Vendors & Escrow");

        app.MapGet("/api/admin/agents", async (ClaimsPrincipal principal, PermissionService perms, ApplicationDbContext db) =>
        {
            if (!await perms.HasPermissionAsync(principal, AppPermissions.VendorsApprove))
                return Results.Forbid();

            var agents = await db.AgentProfiles.Include(a => a.User).OrderBy(a => a.Status).ThenByDescending(a => a.CreatedAt).Select(a => new
            {
                a.Id,
                a.AgentCode,
                a.FullName,
                Email = a.User != null ? a.User.Email : null,
                a.PhoneNumber,
                a.City,
                a.Country,
                a.CommissionRatePercent,
                Status = a.Status.ToString(),
                a.TotalClicks,
                a.CreatedAt
            }).ToListAsync();

            return Results.Ok(agents);
        }).RequireAuthorization("RequireAdmin").WithGroupName("admin").WithTags("KYB, Vendors & Escrow");

        app.MapPost("/api/admin/agents/{agentId:int}/review", async (
            int agentId,
            ApiAgentReviewRequest req,
            ClaimsPrincipal principal,
            PermissionService perms,
            ApplicationDbContext db,
            AuditService audit) =>
        {
            if (!await perms.HasPermissionAsync(principal, AppPermissions.VendorsApprove))
                return Results.Forbid();

            var ag = await db.AgentProfiles.FindAsync(agentId);
            if (ag is null) return Results.NotFound(new { ok = false, message = "Sales agent not found." });

            ag.Status = req.Decision;
            await db.SaveChangesAsync();
            await audit.LogAsync(principal, "ReviewAgent", "AgentProfile", ag.AgentCode, $"{ag.FullName} -> {req.Decision}");
            return Results.Ok(new { ok = true, ag.Id, ag.AgentCode, status = ag.Status.ToString() });
        }).RequireAuthorization("RequireAdmin").WithGroupName("admin").WithTags("KYB, Vendors & Escrow");

        app.MapPost("/api/admin/agents/commissions/{commissionId:int}/release", async (
            int commissionId,
            ClaimsPrincipal principal,
            PermissionService perms,
            ApplicationDbContext db,
            AuditService audit) =>
        {
            if (!await perms.HasPermissionAsync(principal, AppPermissions.VendorsApprove))
                return Results.Forbid();

            var comm = await db.AgentCommissionOrders.Include(c => c.Agent).FirstOrDefaultAsync(c => c.Id == commissionId);
            if (comm is null) return Results.NotFound(new { ok = false, message = "Commission record not found." });

            comm.Status = CommissionStatus.PaidOut;
            await db.SaveChangesAsync();
            await audit.LogAsync(principal, "AgentCommissionPaid", "AgentCommissionOrder", comm.Id.ToString(), $"Released ${comm.CommissionAmount:N2} to agent {comm.Agent?.AgentCode}.");
            return Results.Ok(new { ok = true, comm.Id, comm.OrderNumber, comm.CommissionAmount, status = comm.Status.ToString() });
        }).RequireAuthorization("RequireAdmin").WithGroupName("admin").WithTags("KYB, Vendors & Escrow");

        // 5. Staff, Users, Roles & RBAC Permissions (inspired by Reference Staff & Roles)
        app.MapGet("/api/admin/users", async (
            ClaimsPrincipal principal,
            PermissionService perms,
            UserManager<ApplicationUser> userManager) =>
        {
            if (!await perms.HasPermissionAsync(principal, AppPermissions.UsersManage))
                return Results.Forbid();

            var users = await userManager.Users.OrderByDescending(u => u.CreatedAt).Take(100).ToListAsync();
            var result = new List<object>();
            foreach (var u in users)
            {
                var roles = await userManager.GetRolesAsync(u);
                result.Add(new
                {
                    u.Id,
                    u.Email,
                    u.FullName,
                    u.EmailConfirmed,
                    u.TwoFactorEnabled,
                    isLocked = u.LockoutEnd.HasValue && u.LockoutEnd > DateTimeOffset.UtcNow,
                    roles,
                    u.CreatedAt
                });
            }
            return Results.Ok(result);
        }).RequireAuthorization("RequireAdmin").WithGroupName("admin").WithTags("Staff, Users & RBAC");

        app.MapPost("/api/admin/users/staff", async (
            ApiCreateStaffRequest req,
            ClaimsPrincipal principal,
            PermissionService perms,
            UserManager<ApplicationUser> userManager,
            AuditService audit) =>
        {
            if (!await perms.HasPermissionAsync(principal, AppPermissions.UsersManage))
                return Results.Forbid();

            var allowedStaffRoles = new[] { "Admin", "Manager" };
            var role = allowedStaffRoles.FirstOrDefault(r => r.Equals(req.Role.Trim(), StringComparison.OrdinalIgnoreCase));
            if (role is null)
                return Results.BadRequest(new { ok = false, message = "Staff creation via API supports 'Admin' or 'Manager' roles only." });

            var user = new ApplicationUser
            {
                UserName = req.Email.Trim(),
                Email = req.Email.Trim(),
                FullName = req.FullName.Trim(),
                EmailConfirmed = true
            };
            var cr = await userManager.CreateAsync(user, req.TemporaryPassword);
            if (!cr.Succeeded) return Results.BadRequest(new { ok = false, errors = cr.Errors.Select(e => e.Description) });

            await userManager.AddToRoleAsync(user, role);
            await audit.LogAsync(principal, "StaffCreated", "ApplicationUser", user.Id, $"Created staff {user.Email} with role {role}.");
            return Results.Ok(new { ok = true, user.Id, user.Email, user.FullName, role });
        }).RequireAuthorization("RequireAdmin").WithGroupName("admin").WithTags("Staff, Users & RBAC");

        app.MapPost("/api/admin/users/{userId}/assign-role", async (
            string userId,
            ApiAssignRoleRequest req,
            ClaimsPrincipal principal,
            PermissionService perms,
            UserManager<ApplicationUser> userManager,
            JwtTokenService jwt,
            AuditService audit) =>
        {
            if (!await perms.HasPermissionAsync(principal, AppPermissions.UsersManage))
                return Results.Forbid();

            var validRole = AppPermissions.AllRoles.FirstOrDefault(r => r.Equals(req.Role.Trim(), StringComparison.OrdinalIgnoreCase));
            if (validRole is null) return Results.BadRequest(new { ok = false, message = "Unknown role." });
            if (validRole == "SuperAdmin" && !principal.IsInRole("SuperAdmin"))
                return Results.Forbid();

            var user = await userManager.FindByIdAsync(userId);
            if (user is null) return Results.NotFound(new { ok = false, message = "User not found." });

            var currentRoles = await userManager.GetRolesAsync(user);
            await userManager.RemoveFromRolesAsync(user, currentRoles);
            await userManager.AddToRoleAsync(user, validRole);
            await jwt.RevokeAllSessionsAsync(user.Id);
            await audit.LogAsync(principal, "RoleAssigned", "ApplicationUser", user.Id, $"{user.Email}: [{string.Join(",", currentRoles)}] -> [{validRole}]");

            return Results.Ok(new { ok = true, user.Email, role = validRole });
        }).RequireAuthorization("RequireAdmin").WithGroupName("admin").WithTags("Staff, Users & RBAC");

        app.MapPost("/api/admin/users/{userId}/lock", async (
            string userId,
            ClaimsPrincipal principal,
            PermissionService perms,
            UserManager<ApplicationUser> userManager,
            JwtTokenService jwt,
            AuditService audit) =>
        {
            if (!await perms.HasPermissionAsync(principal, AppPermissions.UsersManage))
                return Results.Forbid();

            var user = await userManager.FindByIdAsync(userId);
            if (user is null) return Results.NotFound(new { ok = false, message = "User not found." });
            if (await userManager.IsInRoleAsync(user, "SuperAdmin"))
                return Results.Json(new { ok = false, message = "Cannot lock SuperAdmin account." }, statusCode: StatusCodes.Status403Forbidden);

            await userManager.SetLockoutEndDateAsync(user, DateTimeOffset.UtcNow.AddYears(10));
            await jwt.RevokeAllSessionsAsync(user.Id);
            await audit.LogAsync(principal, "UserLocked", "ApplicationUser", user.Id, $"Locked user {user.Email} and revoked active JWT sessions.");
            return Results.Ok(new { ok = true, user.Email, locked = true });
        }).RequireAuthorization("RequireAdmin").WithGroupName("admin").WithTags("Staff, Users & RBAC");

        app.MapPost("/api/admin/users/{userId}/unlock", async (
            string userId,
            ClaimsPrincipal principal,
            PermissionService perms,
            UserManager<ApplicationUser> userManager,
            AuditService audit) =>
        {
            if (!await perms.HasPermissionAsync(principal, AppPermissions.UsersManage))
                return Results.Forbid();

            var user = await userManager.FindByIdAsync(userId);
            if (user is null) return Results.NotFound(new { ok = false, message = "User not found." });

            await userManager.SetLockoutEndDateAsync(user, null);
            await userManager.ResetAccessFailedCountAsync(user);
            await audit.LogAsync(principal, "UserUnlocked", "ApplicationUser", user.Id, $"Unlocked user {user.Email}.");
            return Results.Ok(new { ok = true, user.Email, locked = false });
        }).RequireAuthorization("RequireAdmin").WithGroupName("admin").WithTags("Staff, Users & RBAC");

        app.MapPost("/api/admin/users/{userId}/reset-mfa", async (
            string userId,
            ClaimsPrincipal principal,
            PermissionService perms,
            UserManager<ApplicationUser> userManager,
            JwtTokenService jwt,
            AuditService audit) =>
        {
            if (!await perms.HasPermissionAsync(principal, AppPermissions.UsersManage))
                return Results.Forbid();

            var user = await userManager.FindByIdAsync(userId);
            if (user is null) return Results.NotFound(new { ok = false, message = "User not found." });

            await userManager.SetTwoFactorEnabledAsync(user, false);
            await userManager.ResetAuthenticatorKeyAsync(user);
            await jwt.RevokeAllSessionsAsync(user.Id);
            await audit.LogAsync(principal, "UserMfaReset", "ApplicationUser", user.Id, $"Reset 2FA authenticator for {user.Email}.");
            return Results.Ok(new { ok = true, user.Email, twoFactorEnabled = false });
        }).RequireAuthorization("RequireAdmin").WithGroupName("admin").WithTags("Staff, Users & RBAC");

        app.MapGet("/api/admin/roles", async (ClaimsPrincipal principal, PermissionService perms, ApplicationDbContext db) =>
        {
            if (!await perms.HasPermissionAsync(principal, AppPermissions.RolesManagePermissions))
                return Results.Forbid();

            var matrix = await db.RolePermissions.OrderBy(r => r.RoleName).ThenBy(r => r.PermissionKey).ToListAsync();
            var grouped = AppPermissions.AllRoles.Select(role => new
            {
                role,
                grantedPermissions = matrix.Where(m => m.RoleName == role && m.IsGranted).Select(m => m.PermissionKey).ToList()
            });
            return Results.Ok(grouped);
        }).RequireAuthorization("RequireAdmin").WithGroupName("admin").WithTags("Staff, Users & RBAC");

        app.MapGet("/api/admin/permissions", async (ClaimsPrincipal principal, PermissionService perms) =>
        {
            if (!await perms.HasPermissionAsync(principal, AppPermissions.RolesManagePermissions))
                return Results.Forbid();

            return Results.Ok(AppPermissions.All.Select(p => new { p.Key, p.Label, p.Description }));
        }).RequireAuthorization("RequireAdmin").WithGroupName("admin").WithTags("Staff, Users & RBAC");

        app.MapPut("/api/admin/roles/{roleName}/permissions", async (
            string roleName,
            ApiUpdateRolePermissionsRequest req,
            ClaimsPrincipal principal,
            PermissionService perms,
            ApplicationDbContext db,
            AuditService audit) =>
        {
            if (!await perms.HasPermissionAsync(principal, AppPermissions.RolesManagePermissions))
                return Results.Forbid();

            var matchedRole = AppPermissions.AllRoles.FirstOrDefault(r => r.Equals(roleName.Trim(), StringComparison.OrdinalIgnoreCase));
            if (matchedRole is null) return Results.NotFound(new { ok = false, message = "Role not found." });
            if (matchedRole == "SuperAdmin")
                return Results.BadRequest(new { ok = false, message = "SuperAdmin always retains full permissions." });

            var requested = (req.PermissionKeys ?? new List<string>()).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var existing = await db.RolePermissions.Where(rp => rp.RoleName == matchedRole).ToListAsync();
            foreach (var rp in existing)
                rp.IsGranted = requested.Contains(rp.PermissionKey);

            await db.SaveChangesAsync();
            await audit.LogAsync(principal, "RolePermissionsUpdated", "RolePermission", matchedRole, $"Granted: {string.Join(", ", requested)}");
            return Results.Ok(new { ok = true, role = matchedRole, grantedPermissions = existing.Where(e => e.IsGranted).Select(e => e.PermissionKey) });
        }).RequireAuthorization("RequireAdmin").WithGroupName("admin").WithTags("Staff, Users & RBAC");

        // 6. Audit Logs & Email Outbox
        app.MapGet("/api/admin/audit-logs", async (
            string? search,
            int limit = 50,
            ClaimsPrincipal principal = null!,
            PermissionService perms = null!,
            ApplicationDbContext db = null!) =>
        {
            if (!await perms.HasPermissionAsync(principal, AppPermissions.AuditLogView))
                return Results.Forbid();

            limit = Math.Clamp(limit, 1, 200);
            var q = db.AdminAuditLogs.AsQueryable();
            if (!string.IsNullOrWhiteSpace(search))
            {
                var s = search.Trim().ToLower();
                q = q.Where(a => a.ActorEmail.ToLower().Contains(s) || a.Action.ToLower().Contains(s) || a.Details.ToLower().Contains(s));
            }
            var logs = await q.OrderByDescending(a => a.CreatedAt).Take(limit).ToListAsync();
            return Results.Ok(logs);
        }).RequireAuthorization("RequireAdmin").WithGroupName("admin").WithTags("Audit & Compliance");

        app.MapGet("/api/admin/email-outbox", async (
            int limit = 50,
            ClaimsPrincipal principal = null!,
            PermissionService perms = null!,
            ApplicationDbContext db = null!) =>
        {
            if (!await perms.HasPermissionAsync(principal, AppPermissions.AuditLogView))
                return Results.Forbid();

            limit = Math.Clamp(limit, 1, 200);
            var emails = await db.EmailOutbox
                .OrderByDescending(e => e.CreatedAt)
                .Take(limit)
                .Select(e => new { e.Id, e.ToEmail, e.Subject, e.Status, e.ErrorMessage, e.CreatedAt })
                .ToListAsync();
            return Results.Ok(emails);
        }).RequireAuthorization("RequireAdmin").WithGroupName("admin").WithTags("Audit & Compliance");

        return app;
    }
}

public record AiDraftCopyRequest(string? Name, string? Category, string? Material, decimal Price);
public record ApiAdminOrderStatusRequest(string Status, string? CarrierName = null, string? TrackingNumber = null);
public record ApiAdminProductRequest(
    string Name,
    int CategoryId,
    decimal Price,
    decimal? CompareAtPrice,
    decimal CostPrice,
    decimal PackagingCost = 4m,
    decimal TargetMinMarginPercent = 20m,
    int StockQuantity = 25,
    string? Sku = null,
    string? AvailableSizes = "XS,S,M,L,XL",
    string? Material = "100% Organic Cotton",
    string? ShortDescription = null,
    string? Description = null,
    string? ImageUrl = null,
    bool IsFeatured = false);
public record ApiCreateDiscountRequest(string Code, string? Description, DiscountType Type, decimal Value, decimal MinOrderAmount = 0m, int? MaxUses = null, DateTime? ExpiresAt = null);
public record ApiVendorReviewRequest(VendorVerificationStatus Decision, string? ReviewNotes = null);
public record ApiAgentReviewRequest(AgentVerificationStatus Decision);
public record ApiCreateStaffRequest(string FullName, string Email, string TemporaryPassword, string Role = "Manager");
public record ApiAssignRoleRequest(string Role);
public record ApiUpdateRolePermissionsRequest(List<string> PermissionKeys);
