using System.Security.Claims;
using System.Text.RegularExpressions;
using AtelierVerve.Data;
using AtelierVerve.Models;
using AtelierVerve.Services;
using Microsoft.EntityFrameworkCore;

namespace AtelierVerve.Endpoints;

public static class MarketplaceEndpoints
{
    public static WebApplication MapMarketplaceEndpoints(this WebApplication app)
    {
        // 1. JForce Sales Agents
        app.MapGet("/api/agent/summary", async (ClaimsPrincipal principal, ApplicationDbContext db) =>
        {
            var uid = principal.FindFirstValue(ClaimTypes.NameIdentifier);
            var ag = await db.AgentProfiles.Include(a => a.CommissionOrders).FirstOrDefaultAsync(a => a.UserId == uid);
            if (ag is null) return Results.NotFound(new { message = "No agent profile linked to signed-in user." });
            return Results.Ok(new
            {
                ag.AgentCode,
                ag.FullName,
                Status = ag.Status.ToString(),
                ag.CommissionRatePercent,
                ag.TotalClicks,
                Orders = ag.CommissionOrders.Count,
                HeldCommission = ag.CommissionOrders.Where(c => c.Status == CommissionStatus.HeldUntilDelivery).Sum(c => c.CommissionAmount),
                AvailableCommission = ag.CommissionOrders.Where(c => c.Status == CommissionStatus.AvailableForPayout).Sum(c => c.CommissionAmount),
                PaidCommission = ag.CommissionOrders.Where(c => c.Status == CommissionStatus.PaidOut).Sum(c => c.CommissionAmount)
            });
        }).RequireAuthorization("RequireAgent").WithGroupName("marketplace").WithTags("Sales Agents");

        app.MapGet("/api/agent/commissions", async (ClaimsPrincipal principal, ApplicationDbContext db) =>
        {
            var uid = principal.FindFirstValue(ClaimTypes.NameIdentifier);
            var ag = await db.AgentProfiles.FirstOrDefaultAsync(a => a.UserId == uid);
            if (ag is null) return Results.NotFound(new { message = "No agent profile linked to signed-in user." });

            var items = await db.AgentCommissionOrders
                .Where(c => c.AgentId == ag.Id)
                .OrderByDescending(c => c.CreatedAt)
                .Select(c => new
                {
                    c.Id,
                    c.OrderNumber,
                    c.ClientName,
                    c.OrderTotal,
                    c.CommissionAmount,
                    Status = c.Status.ToString(),
                    c.IsSafeMarginVerified,
                    c.CreatedAt
                })
                .ToListAsync();

            return Results.Ok(new { ag.AgentCode, ag.CommissionRatePercent, commissions = items });
        }).RequireAuthorization("RequireAgent").WithGroupName("marketplace").WithTags("Sales Agents");

        app.MapGet("/api/agent/referral-link", async (HttpContext http, ClaimsPrincipal principal, ApplicationDbContext db) =>
        {
            var uid = principal.FindFirstValue(ClaimTypes.NameIdentifier);
            var ag = await db.AgentProfiles.FirstOrDefaultAsync(a => a.UserId == uid);
            if (ag is null) return Results.NotFound(new { message = "No agent profile linked to signed-in user." });

            var origin = $"{http.Request.Scheme}://{http.Request.Host}";
            return Results.Ok(new
            {
                ag.AgentCode,
                Status = ag.Status.ToString(),
                referralUrl = $"{origin}/Shop?ref={ag.AgentCode}",
                ag.TotalClicks
            });
        }).RequireAuthorization("RequireAgent").WithGroupName("marketplace").WithTags("Sales Agents");

        app.MapPost("/api/agent/assisted-order", async (
            ApiAgentAssistedOrderRequest req,
            ClaimsPrincipal principal,
            ApplicationDbContext db,
            MarginIntelligenceService margins,
            OrderFinalizationService finalizer) =>
        {
            var uid = principal.FindFirstValue(ClaimTypes.NameIdentifier);
            var ag = await db.AgentProfiles.FirstOrDefaultAsync(a => a.UserId == uid);
            if (ag is null) return Results.NotFound(new { ok = false, message = "No agent profile linked to signed-in user." });
            if (ag.Status != AgentVerificationStatus.Approved)
                return Results.Json(new { ok = false, message = "Agent account must be Approved before submitting assisted client orders." }, statusCode: StatusCodes.Status403Forbidden);

            var prod = await db.Products.Include(p => p.Category).Include(p => p.Variants).FirstOrDefaultAsync(p => p.Id == req.ProductId && p.IsActive);
            if (prod is null) return Results.NotFound(new { ok = false, message = "Product not found." });

            var qty = Math.Max(1, req.Quantity);
            var size = string.IsNullOrWhiteSpace(req.Size) ? (prod.Variants.FirstOrDefault()?.Size ?? "One Size") : req.Size.Trim();
            if (prod.GetStockForSize(size) < qty)
                return Results.BadRequest(new { ok = false, message = $"Insufficient stock for {prod.Name} (Size {size})." });

            var marginCheck = margins.AnalyzeProduct(prod);
            var requestedDiscPct = Math.Clamp(req.RequestedDiscountPercent, 0m, 50m);
            if (requestedDiscPct > marginCheck.MaxSafeVoucherPercent)
            {
                return Results.BadRequest(new
                {
                    ok = false,
                    message = $"Requested {requestedDiscPct}% promo exceeds safe profit cap ({marginCheck.MaxSafeVoucherPercent}%) for {prod.Name}.",
                    maxSafeVoucherPercent = marginCheck.MaxSafeVoucherPercent
                });
            }

            var subtotal = prod.GetEffectiveUnitPrice(qty) * qty;
            var discountAmt = Math.Round(subtotal * (requestedDiscPct / 100m), 2);
            var discounted = Math.Max(0m, subtotal - discountAmt);
            var shipping = discounted >= 250m ? 0m : 18m;
            var tax = Math.Round(discounted * 0.08m, 2);
            var total = discounted + shipping + tax;

            var orderNumber = $"AV-{DateTime.UtcNow:yyyy}-{Random.Shared.Next(1000, 9999)}";
            var order = new Order
            {
                OrderNumber = orderNumber,
                CustomerName = req.ClientName.Trim(),
                CustomerEmail = req.ClientEmail.Trim(),
                ShippingAddress = req.ShippingAddress.Trim(),
                City = req.City.Trim(),
                PostalCode = string.IsNullOrWhiteSpace(req.PostalCode) ? "100001" : req.PostalCode.Trim(),
                Country = string.IsNullOrWhiteSpace(req.Country) ? "Nigeria" : req.Country.Trim(),
                Subtotal = subtotal,
                DiscountAmount = discountAmt,
                ShippingCost = shipping,
                TaxAmount = tax,
                TotalAmount = total,
                PaymentProvider = "AgentAssisted",
                Status = OrderStatus.PendingPayment,
                PaymentStatus = PaymentStatus.Unpaid,
                Items = new List<OrderItem>
                {
                    new()
                    {
                        ProductId = prod.Id,
                        ProductName = prod.Name,
                        ProductImageUrl = prod.ImageUrl,
                        SelectedSize = size,
                        UnitPrice = prod.GetEffectiveUnitPrice(qty),
                        Quantity = qty
                    }
                }
            };

            db.Orders.Add(order);
            await db.SaveChangesAsync();
            await finalizer.FinalizePaidOrderAsync(order.OrderNumber, $"AGT-{ag.AgentCode}-{order.Id}", ag.AgentCode);

            return Results.Ok(new
            {
                ok = true,
                order.OrderNumber,
                order.TotalAmount,
                agentCode = ag.AgentCode,
                estimatedCommission = Math.Round(subtotal * (ag.CommissionRatePercent / 100m), 2),
                safeMarginVerified = true
            });
        }).RequireAuthorization("RequireAgent").WithGroupName("marketplace").WithTags("Sales Agents");

        // 2. Multi-Vendor Inventory, Orders & Escrow
        app.MapGet("/api/vendor/summary", async (ClaimsPrincipal principal, ApplicationDbContext db) =>
        {
            var uid = principal.FindFirstValue(ClaimTypes.NameIdentifier);
            var v = await db.VendorProfiles.Include(x => x.Products).Include(x => x.SubOrders).FirstOrDefaultAsync(x => x.UserId == uid);
            if (v is null) return Results.NotFound(new { message = "No vendor profile linked to signed-in user." });
            return Results.Ok(new
            {
                v.Id,
                v.BusinessName,
                v.Slug,
                VendorType = v.VendorType.ToString(),
                Status = v.Status.ToString(),
                v.CommissionRatePercent,
                ProductCount = v.Products.Count,
                HeldEscrow = v.SubOrders.Where(s => s.EscrowStatus == EscrowStatus.HeldInEscrow).Sum(s => s.NetVendorPayout),
                ReleasedPayouts = v.SubOrders.Where(s => s.EscrowStatus == EscrowStatus.Released).Sum(s => s.NetVendorPayout)
            });
        }).RequireAuthorization("RequireVendor").WithGroupName("marketplace").WithTags("Vendors & Escrow");

        app.MapGet("/api/vendor/products", async (ClaimsPrincipal principal, ApplicationDbContext db, MarginIntelligenceService margins) =>
        {
            var uid = principal.FindFirstValue(ClaimTypes.NameIdentifier);
            var vendor = await db.VendorProfiles.FirstOrDefaultAsync(v => v.UserId == uid);
            if (vendor is null) return Results.NotFound(new { message = "No vendor profile linked to signed-in user." });

            var products = await db.Products
                .Include(p => p.Category)
                .Where(p => p.VendorId == vendor.Id)
                .OrderByDescending(p => p.CreatedAt)
                .ToListAsync();

            return Results.Ok(products.Select(p => new
            {
                p.Id,
                p.Name,
                p.Sku,
                p.Slug,
                p.Price,
                p.CostPrice,
                p.StockQuantity,
                p.IsActive,
                Category = p.Category?.Name,
                Margin = margins.AnalyzeProduct(p)
            }));
        }).RequireAuthorization("RequireVendor").WithGroupName("marketplace").WithTags("Vendors & Escrow");

        app.MapPost("/api/vendor/products", async (
            ApiVendorProductRequest req,
            ClaimsPrincipal principal,
            ApplicationDbContext db,
            AuditService audit) =>
        {
            var uid = principal.FindFirstValue(ClaimTypes.NameIdentifier);
            var vendor = await db.VendorProfiles.FirstOrDefaultAsync(v => v.UserId == uid);
            if (vendor is null) return Results.NotFound(new { ok = false, message = "No vendor profile linked to signed-in user." });
            if (vendor.Status != VendorVerificationStatus.Approved)
                return Results.Json(new { ok = false, message = "Vendor KYB must be Approved before publishing products." }, statusCode: StatusCodes.Status403Forbidden);

            if (!await db.Categories.AnyAsync(c => c.Id == req.CategoryId))
                return Results.BadRequest(new { ok = false, message = "Invalid categoryId." });

            var baseSlug = Regex.Replace(req.Name.ToLowerInvariant().Trim(), @"[^a-z0-9\s-]", "");
            baseSlug = Regex.Replace(baseSlug, @"\s+", "-").Trim('-');
            if (string.IsNullOrEmpty(baseSlug)) baseSlug = $"item-{Random.Shared.Next(100, 999)}";
            if (await db.Products.AnyAsync(p => p.Slug == baseSlug)) baseSlug = $"{baseSlug}-{Random.Shared.Next(100, 999)}";

            var sku = string.IsNullOrWhiteSpace(req.Sku) ? $"VND-{vendor.Id}-{Random.Shared.Next(1000, 9999)}" : req.Sku.Trim().ToUpperInvariant();
            if (await db.Products.AnyAsync(p => p.Sku == sku))
                return Results.BadRequest(new { ok = false, message = $"SKU {sku} already exists." });

            var product = new Product
            {
                Name = req.Name.Trim(),
                Slug = baseSlug,
                Sku = sku,
                CategoryId = req.CategoryId,
                VendorId = vendor.Id,
                Price = req.Price,
                CostPrice = req.CostPrice,
                TargetMinMarginPercent = req.TargetMinMarginPercent,
                PlatformCommissionPercent = vendor.CommissionRatePercent,
                StockQuantity = Math.Max(0, req.StockQuantity),
                AvailableSizes = string.IsNullOrWhiteSpace(req.AvailableSizes) ? "S,M,L,XL" : req.AvailableSizes.Trim(),
                ColorName = string.IsNullOrWhiteSpace(req.ColorName) ? "Obsidian" : req.ColorName.Trim(),
                Material = string.IsNullOrWhiteSpace(req.Material) ? "100% Organic Cotton" : req.Material.Trim(),
                ShortDescription = req.ShortDescription?.Trim() ?? "",
                Description = req.Description?.Trim() ?? "",
                ImageUrl = string.IsNullOrWhiteSpace(req.ImageUrl) ? "/images/products/placeholder.svg" : req.ImageUrl.Trim(),
                IsActive = true
            };

            foreach (var sz in product.AvailableSizes.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                product.Variants.Add(new ProductVariant { Size = sz, StockQuantity = Math.Max(1, product.StockQuantity / 4) });
            }
            product.SyncTotalStock();

            db.Products.Add(product);
            await db.SaveChangesAsync();
            await audit.LogAsync(principal, "VendorProductCreated", "Product", product.Id.ToString(), $"Vendor {vendor.BusinessName} added {product.Name} ({product.Sku}).");

            return Results.Ok(new { ok = true, product.Id, product.Name, product.Sku, product.Slug, product.Price, product.StockQuantity });
        }).RequireAuthorization("RequireVendor").WithGroupName("marketplace").WithTags("Vendors & Escrow");

        app.MapPut("/api/vendor/products/{productId:int}", async (
            int productId,
            ApiVendorProductRequest req,
            ClaimsPrincipal principal,
            ApplicationDbContext db,
            AuditService audit) =>
        {
            var uid = principal.FindFirstValue(ClaimTypes.NameIdentifier);
            var vendor = await db.VendorProfiles.FirstOrDefaultAsync(v => v.UserId == uid);
            if (vendor is null) return Results.NotFound(new { ok = false, message = "Vendor profile not found." });

            var product = await db.Products.Include(p => p.Variants).FirstOrDefaultAsync(p => p.Id == productId && p.VendorId == vendor.Id);
            if (product is null) return Results.NotFound(new { ok = false, message = "Product not found for this vendor." });

            product.Name = req.Name.Trim();
            product.Price = req.Price;
            product.CostPrice = req.CostPrice;
            product.TargetMinMarginPercent = req.TargetMinMarginPercent;
            product.StockQuantity = Math.Max(0, req.StockQuantity);
            if (!string.IsNullOrWhiteSpace(req.ShortDescription)) product.ShortDescription = req.ShortDescription.Trim();
            if (!string.IsNullOrWhiteSpace(req.Description)) product.Description = req.Description.Trim();
            await db.SaveChangesAsync();
            await audit.LogAsync(principal, "VendorProductUpdated", "Product", product.Id.ToString(), $"Vendor {vendor.BusinessName} updated {product.Name}.");

            return Results.Ok(new { ok = true, product.Id, product.Name, product.Price, product.StockQuantity });
        }).RequireAuthorization("RequireVendor").WithGroupName("marketplace").WithTags("Vendors & Escrow");

        app.MapGet("/api/vendor/orders", async (ClaimsPrincipal principal, ApplicationDbContext db) =>
        {
            var uid = principal.FindFirstValue(ClaimTypes.NameIdentifier);
            var vendor = await db.VendorProfiles.FirstOrDefaultAsync(v => v.UserId == uid);
            if (vendor is null) return Results.NotFound(new { message = "No vendor profile linked to signed-in user." });

            var orders = await db.VendorOrders
                .Where(vo => vo.VendorId == vendor.Id)
                .OrderByDescending(vo => vo.CreatedAt)
                .Select(vo => new
                {
                    vo.Id,
                    vo.OrderNumber,
                    vo.GrossAmount,
                    vo.PlatformCommission,
                    vo.NetVendorPayout,
                    FulfillmentStatus = vo.FulfillmentStatus.ToString(),
                    EscrowStatus = vo.EscrowStatus.ToString(),
                    vo.CarrierName,
                    vo.TrackingNumber,
                    vo.CreatedAt,
                    vo.ReleasedAt
                })
                .ToListAsync();

            return Results.Ok(orders);
        }).RequireAuthorization("RequireVendor").WithGroupName("marketplace").WithTags("Vendors & Escrow");

        app.MapPost("/api/vendor/orders/{vendorOrderId:int}/fulfill", async (
            int vendorOrderId,
            ApiVendorFulfillRequest req,
            ClaimsPrincipal principal,
            ApplicationDbContext db,
            AuditService audit) =>
        {
            var uid = principal.FindFirstValue(ClaimTypes.NameIdentifier);
            var vendor = await db.VendorProfiles.FirstOrDefaultAsync(v => v.UserId == uid);
            if (vendor is null) return Results.NotFound(new { ok = false, message = "Vendor profile not found." });

            var subOrder = await db.VendorOrders.FirstOrDefaultAsync(vo => vo.Id == vendorOrderId && vo.VendorId == vendor.Id);
            if (subOrder is null) return Results.NotFound(new { ok = false, message = "Vendor sub-order not found." });

            subOrder.CarrierName = req.CarrierName.Trim();
            subOrder.TrackingNumber = req.TrackingNumber.Trim();
            subOrder.FulfillmentStatus = req.MarkDelivered ? OrderStatus.Delivered : OrderStatus.Shipped;
            if (req.MarkDelivered) subOrder.DeliveredAt = DateTime.UtcNow;

            await db.SaveChangesAsync();
            await audit.LogAsync(principal, "VendorOrderFulfilled", "VendorOrder", subOrder.OrderNumber, $"{vendor.BusinessName} marked {subOrder.OrderNumber} -> {subOrder.FulfillmentStatus} ({subOrder.TrackingNumber}).");
            return Results.Ok(new { ok = true, subOrder.Id, subOrder.OrderNumber, fulfillmentStatus = subOrder.FulfillmentStatus.ToString(), subOrder.CarrierName, subOrder.TrackingNumber });
        }).RequireAuthorization("RequireVendor").WithGroupName("marketplace").WithTags("Vendors & Escrow");

        app.MapGet("/api/vendor/escrow-ledger", async (ClaimsPrincipal principal, ApplicationDbContext db) =>
        {
            var uid = principal.FindFirstValue(ClaimTypes.NameIdentifier);
            var vendor = await db.VendorProfiles.Include(v => v.SubOrders).FirstOrDefaultAsync(v => v.UserId == uid);
            if (vendor is null) return Results.NotFound(new { message = "No vendor profile linked to signed-in user." });

            return Results.Ok(new
            {
                vendor.BusinessName,
                vendor.BankName,
                vendor.BankAccountName,
                vendor.BankAccountLast4,
                HeldInEscrow = vendor.SubOrders.Where(s => s.EscrowStatus == EscrowStatus.HeldInEscrow).Sum(s => s.NetVendorPayout),
                Released = vendor.SubOrders.Where(s => s.EscrowStatus == EscrowStatus.Released).Sum(s => s.NetVendorPayout),
                Disputed = vendor.SubOrders.Where(s => s.EscrowStatus == EscrowStatus.Disputed).Sum(s => s.NetVendorPayout),
                Entries = vendor.SubOrders.OrderByDescending(s => s.CreatedAt).Select(s => new
                {
                    s.Id,
                    s.OrderNumber,
                    s.GrossAmount,
                    s.PlatformCommission,
                    s.NetVendorPayout,
                    EscrowStatus = s.EscrowStatus.ToString(),
                    s.ReleasedAt,
                    s.CreatedAt
                })
            });
        }).RequireAuthorization("RequireVendor").WithGroupName("marketplace").WithTags("Vendors & Escrow");

        return app;
    }
}

public record ApiAgentAssistedOrderRequest(
    int ProductId,
    string? Size,
    int Quantity,
    string ClientName,
    string ClientEmail,
    string ShippingAddress,
    string City,
    string? PostalCode = null,
    string? Country = "Nigeria",
    decimal RequestedDiscountPercent = 0m);

public record ApiVendorProductRequest(
    string Name,
    int CategoryId,
    decimal Price,
    decimal CostPrice,
    decimal TargetMinMarginPercent = 20m,
    int StockQuantity = 10,
    string? Sku = null,
    string? AvailableSizes = "S,M,L,XL",
    string? ColorName = "Obsidian",
    string? Material = "100% Organic Cotton",
    string? ShortDescription = null,
    string? Description = null,
    string? ImageUrl = null);

public record ApiVendorFulfillRequest(string CarrierName, string TrackingNumber, bool MarkDelivered = false);
