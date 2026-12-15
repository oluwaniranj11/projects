using System.Security.Claims;
using System.Text.Json;
using AtelierVerve.Data;
using AtelierVerve.Models;
using AtelierVerve.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace AtelierVerve.Endpoints;

public static class CoreEndpoints
{
    public static WebApplication MapCoreEndpoints(this WebApplication app)
    {
        // 1. System Health
        app.MapGet("/health", async (ApplicationDbContext db) =>
        {
            var canConnect = await db.Database.CanConnectAsync();
            return canConnect
                ? Results.Ok(new { status = "healthy", utc = DateTime.UtcNow })
                : Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        }).WithGroupName("core").WithTags("System");

        // 2. Catalog, Categories, Discovery & Reviews
        app.MapGet("/api/products", async (
            string? categorySlug,
            string? search,
            decimal? minPrice,
            decimal? maxPrice,
            string? sort,
            bool featuredOnly = false,
            bool inStockOnly = false,
            int page = 1,
            int pageSize = 20,
            ApplicationDbContext db = null!) =>
        {
            page = Math.Max(1, page);
            pageSize = Math.Clamp(pageSize, 1, 50);

            var query = db.Products
                .Include(p => p.Category)
                .Include(p => p.Vendor)
                .Where(p => p.IsActive);

            if (!string.IsNullOrWhiteSpace(categorySlug))
                query = query.Where(p => p.Category != null && p.Category.Slug == categorySlug.Trim().ToLower());

            if (!string.IsNullOrWhiteSpace(search))
            {
                var term = search.Trim().ToLower();
                query = query.Where(p =>
                    p.Name.ToLower().Contains(term) ||
                    p.ShortDescription.ToLower().Contains(term) ||
                    p.Material.ToLower().Contains(term));
            }

            if (minPrice.HasValue) query = query.Where(p => p.Price >= minPrice.Value);
            if (maxPrice.HasValue) query = query.Where(p => p.Price <= maxPrice.Value);
            if (featuredOnly) query = query.Where(p => p.IsFeatured);
            if (inStockOnly) query = query.Where(p => p.StockQuantity > 0);

            query = sort?.ToLowerInvariant() switch
            {
                "price_asc" => query.OrderBy(p => (double)p.Price),
                "price_desc" => query.OrderByDescending(p => (double)p.Price),
                "rating" => query.OrderByDescending(p => (double)p.AverageRating),
                "newest" => query.OrderByDescending(p => p.CreatedAt),
                _ => query.OrderByDescending(p => p.IsFeatured).ThenByDescending(p => p.CreatedAt)
            };

            var total = await query.CountAsync();
            var items = await query.Skip((page - 1) * pageSize).Take(pageSize).Select(p => new
            {
                p.Id,
                p.Name,
                p.Slug,
                p.Sku,
                p.ShortDescription,
                p.Price,
                p.CompareAtPrice,
                p.StockQuantity,
                p.AverageRating,
                p.RatingCount,
                p.AllowInstallments,
                p.MinOrderQuantity,
                p.ImageUrl,
                Category = p.Category != null ? p.Category.Name : "",
                CategorySlug = p.Category != null ? p.Category.Slug : "",
                VendorName = p.Vendor != null ? p.Vendor.BusinessName : "AtelierVerve House"
            }).ToListAsync();

            return Results.Ok(new { page, pageSize, totalCount = total, items });
        }).WithGroupName("core").WithTags("Catalog & Search");

        app.MapGet("/api/products/{idOrSlug}", async (string idOrSlug, ApplicationDbContext db) =>
        {
            var isNumeric = int.TryParse(idOrSlug, out var productId);
            var product = await db.Products
                .Include(p => p.Category)
                .Include(p => p.Vendor)
                .Include(p => p.Variants)
                .Include(p => p.BulkTiers)
                .Include(p => p.Feedbacks)
                .FirstOrDefaultAsync(p => p.IsActive && (isNumeric ? p.Id == productId : p.Slug == idOrSlug.Trim().ToLower()));

            if (product is null) return Results.NotFound(new { ok = false, message = "Product not found." });

            return Results.Ok(new
            {
                product.Id,
                product.Name,
                product.Slug,
                product.Sku,
                product.ShortDescription,
                product.Description,
                product.Price,
                product.CompareAtPrice,
                product.ColorName,
                product.ColorHex,
                product.Material,
                product.StockQuantity,
                product.MinOrderQuantity,
                product.AllowInstallments,
                product.AverageRating,
                product.RatingCount,
                product.ImageUrl,
                product.SecondaryImageUrl,
                Category = product.Category?.Name,
                Vendor = product.Vendor is null ? null : new { product.Vendor.BusinessName, product.Vendor.Slug, product.Vendor.VendorType },
                Variants = product.Variants.Select(v => new { v.Size, v.StockQuantity }),
                BulkTiers = product.BulkTiers.OrderBy(t => t.MinQuantity).Select(t => new { t.MinQuantity, t.UnitPrice }),
                Feedbacks = product.Feedbacks.OrderByDescending(f => f.CreatedAt).Take(10).Select(f => new { f.AuthorName, f.Rating, f.Comment, f.HasQualityIssue, f.CreatedAt })
            });
        }).WithGroupName("core").WithTags("Catalog & Search");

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
                .Take(8)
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

        app.MapGet("/api/categories", async (ApplicationDbContext db) =>
        {
            var categories = await db.Categories
                .Select(c => new
                {
                    c.Id,
                    c.Name,
                    c.Slug,
                    c.Description,
                    ProductCount = c.Products.Count(p => p.IsActive)
                })
                .OrderBy(c => c.Name)
                .ToListAsync();
            return Results.Ok(categories);
        }).WithGroupName("core").WithTags("Catalog & Search");

        app.MapPost("/api/products/{productId:int}/reviews", async (
            int productId,
            ApiProductReviewRequest req,
            ClaimsPrincipal principal,
            UserManager<ApplicationUser> userManager,
            ApplicationDbContext db) =>
        {
            var user = await userManager.GetUserAsync(principal);
            if (user is null) return Results.Unauthorized();

            var product = await db.Products.Include(p => p.Feedbacks).FirstOrDefaultAsync(p => p.Id == productId && p.IsActive);
            if (product is null) return Results.NotFound(new { ok = false, message = "Product not found." });

            var rating = Math.Clamp(req.Rating, 1, 5);
            db.ProductFeedbacks.Add(new ProductFeedback
            {
                ProductId = productId,
                UserId = user.Id,
                AuthorName = user.FullName,
                Rating = rating,
                Comment = req.Comment?.Trim() ?? string.Empty,
                HasQualityIssue = req.HasQualityIssue
            });

            if (req.HasQualityIssue) product.DefectCount++;
            var totalRatings = product.Feedbacks.Sum(f => f.Rating) + rating;
            var newCount = product.Feedbacks.Count + 1;
            product.RatingCount = newCount;
            product.AverageRating = Math.Round((decimal)totalRatings / newCount, 2);

            await db.SaveChangesAsync();
            return Results.Ok(new { ok = true, product.AverageRating, product.RatingCount, product.DefectCount });
        }).RequireAuthorization().WithGroupName("core").WithTags("Catalog & Search");

        // 3. Cart & Promos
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

        app.MapGet("/api/promos/active", async (ApplicationDbContext db) =>
        {
            var now = DateTime.UtcNow;
            var promos = await db.DiscountCodes
                .Where(d => d.IsActive && (d.ExpiresAt == null || d.ExpiresAt > now) && (d.MaxUses == null || d.TimesUsed < d.MaxUses))
                .Select(d => new { d.Code, d.Description, Type = d.Type.ToString(), d.Value, d.MinOrderAmount, d.ExpiresAt })
                .ToListAsync();
            return Results.Ok(promos);
        }).WithGroupName("core").WithTags("Cart & Promos");

        // 4. Orders, API Checkout & Installments
        app.MapPost("/api/orders/checkout", async (
            HttpContext http,
            ApiCheckoutRequest req,
            ClaimsPrincipal principal,
            UserManager<ApplicationUser> userManager,
            ApplicationDbContext db,
            CartService cartSvc,
            PaymentService payments,
            OrderFinalizationService finalizer,
            EmailService emails) =>
        {
            var user = await userManager.GetUserAsync(principal);
            if (user is null) return Results.Unauthorized();

            var orderItems = new List<OrderItem>();
            decimal subtotal = 0m;
            decimal discountAmount = 0m;
            string? discountCode = req.PromoCode?.Trim().ToUpperInvariant();

            if (req.Items is { Count: > 0 })
            {
                foreach (var itemReq in req.Items)
                {
                    var prod = await db.Products.Include(p => p.Variants).Include(p => p.BulkTiers).FirstOrDefaultAsync(p => p.Id == itemReq.ProductId && p.IsActive);
                    if (prod is null) return Results.BadRequest(new { ok = false, message = $"Product #{itemReq.ProductId} not found." });
                    var qty = Math.Max(1, itemReq.Quantity);
                    var size = string.IsNullOrWhiteSpace(itemReq.Size) ? (prod.Variants.FirstOrDefault()?.Size ?? "One Size") : itemReq.Size.Trim();
                    if (prod.GetStockForSize(size) < qty)
                        return Results.BadRequest(new { ok = false, message = $"Insufficient stock for {prod.Name} (Size {size})." });

                    var unitPrice = prod.GetEffectiveUnitPrice(qty);
                    subtotal += unitPrice * qty;
                    orderItems.Add(new OrderItem
                    {
                        ProductId = prod.Id,
                        ProductName = prod.Name,
                        ProductImageUrl = prod.ImageUrl,
                        SelectedSize = size,
                        UnitPrice = unitPrice,
                        Quantity = qty
                    });
                }

                if (!string.IsNullOrWhiteSpace(discountCode))
                {
                    var promo = await db.DiscountCodes.FirstOrDefaultAsync(d => d.Code == discountCode && d.IsActive);
                    if (promo is not null && (!promo.ExpiresAt.HasValue || promo.ExpiresAt > DateTime.UtcNow) && (!promo.MaxUses.HasValue || promo.TimesUsed < promo.MaxUses) && subtotal >= promo.MinOrderAmount)
                    {
                        discountAmount = promo.Type switch
                        {
                            DiscountType.Percentage => Math.Round(subtotal * (promo.Value / 100m), 2),
                            DiscountType.FixedAmount => Math.Min(subtotal, promo.Value),
                            _ => 0m
                        };
                    }
                    else
                    {
                        discountCode = null;
                    }
                }
            }
            else
            {
                var cart = await cartSvc.GetCartAsync();
                if (cart.Items.Count == 0)
                    return Results.BadRequest(new { ok = false, message = "Provide items in the request body or add items to /api/cart first." });

                foreach (var c in cart.Items)
                {
                    var prod = await db.Products.Include(p => p.Variants).FirstOrDefaultAsync(p => p.Id == c.ProductId && p.IsActive);
                    if (prod is null || prod.GetStockForSize(c.SelectedSize) < c.Quantity)
                        return Results.BadRequest(new { ok = false, message = $"Insufficient stock for {c.ProductName} (Size {c.SelectedSize})." });

                    orderItems.Add(new OrderItem
                    {
                        ProductId = c.ProductId,
                        ProductName = c.ProductName,
                        ProductImageUrl = c.ImageUrl,
                        SelectedSize = c.SelectedSize,
                        UnitPrice = c.UnitPrice,
                        Quantity = c.Quantity
                    });
                }
                subtotal = cart.Subtotal;
                discountCode = cart.AppliedPromoCode;
                discountAmount = cart.DiscountAmount;
            }

            var discounted = Math.Max(0m, subtotal - discountAmount);
            var shipping = discounted >= 250m ? 0m : 18m;
            var tax = Math.Round(discounted * 0.08m, 2);
            var total = discounted + shipping + tax;

            var shipAddress = !string.IsNullOrWhiteSpace(req.ShippingAddress) ? req.ShippingAddress.Trim() : (user.DefaultShippingAddress ?? "");
            var city = !string.IsNullOrWhiteSpace(req.City) ? req.City.Trim() : (user.City ?? "");
            var postal = !string.IsNullOrWhiteSpace(req.PostalCode) ? req.PostalCode.Trim() : (user.PostalCode ?? "100001");
            var country = !string.IsNullOrWhiteSpace(req.Country) ? req.Country.Trim() : (user.Country ?? "Nigeria");
            if (string.IsNullOrWhiteSpace(shipAddress) || string.IsNullOrWhiteSpace(city))
                return Results.BadRequest(new { ok = false, message = "ShippingAddress and City are required (either in request or saved profile)." });

            var orderNumber = $"AV-{DateTime.UtcNow:yyyy}-{Random.Shared.Next(1000, 9999)}";
            var provider = string.IsNullOrWhiteSpace(req.PaymentProvider) ? "DemoCard" : req.PaymentProvider.Trim();
            var order = new Order
            {
                OrderNumber = orderNumber,
                UserId = user.Id,
                CustomerName = user.FullName,
                CustomerEmail = user.Email ?? string.Empty,
                ShippingAddress = shipAddress,
                City = city,
                PostalCode = postal,
                Country = country,
                Subtotal = subtotal,
                DiscountCode = discountCode,
                DiscountAmount = discountAmount,
                ShippingCost = shipping,
                TaxAmount = tax,
                TotalAmount = total,
                PaymentProvider = provider,
                Status = OrderStatus.PendingPayment,
                PaymentStatus = PaymentStatus.Unpaid,
                Items = orderItems
            };

            db.Orders.Add(order);
            await db.SaveChangesAsync();

            var origin = $"{http.Request.Scheme}://{http.Request.Host}";
            var paymentInit = await payments.InitializePaymentAsync(order, provider, origin);
            if (!paymentInit.Success)
                return Results.BadRequest(new { ok = false, message = paymentInit.ErrorMessage ?? "Payment initialization failed." });

            order.PaymentReference = paymentInit.Reference;
            await db.SaveChangesAsync();

            if (string.Equals(req.PaymentPlan, "Layaway3", StringComparison.OrdinalIgnoreCase))
            {
                var deposit = Math.Round(order.TotalAmount * 0.40m, 2);
                var plan = new InstallmentPlan
                {
                    OrderId = order.Id,
                    OrderNumber = order.OrderNumber,
                    UserId = user.Id,
                    TotalAmount = order.TotalAmount,
                    AmountPaid = deposit,
                    TotalInstallments = 3,
                    InstallmentsPaid = 1,
                    Status = InstallmentStatus.Active,
                    NextDueDate = DateTime.UtcNow.AddDays(14),
                    Payments = new List<InstallmentPayment>
                    {
                        new() { InstallmentNumber = 1, Amount = deposit, PaymentProvider = provider, PaymentReference = paymentInit.Reference }
                    }
                };
                db.InstallmentPlans.Add(plan);
                await db.SaveChangesAsync();
                await emails.SendAsync(order.CustomerEmail, $"Safe Layaway Started — {order.OrderNumber}", $"<p>Deposit ${deposit:N2} received for {order.OrderNumber}.</p>");
                await cartSvc.ClearCartAsync();
                return Results.Ok(new { ok = true, paymentPlan = "Layaway3", order.OrderNumber, depositPaid = deposit, remainingBalance = order.TotalAmount - deposit, installmentPlanId = plan.Id });
            }

            if (paymentInit.RequiresRedirect && !string.IsNullOrEmpty(paymentInit.RedirectUrl))
                return Results.Ok(new { ok = true, requiresRedirect = true, order.OrderNumber, redirectUrl = paymentInit.RedirectUrl, paymentReference = paymentInit.Reference });

            var agentRef = !string.IsNullOrWhiteSpace(req.AgentCode) ? req.AgentCode : http.Request.Cookies["atelier_agent_ref"];
            await finalizer.FinalizePaidOrderAsync(order.OrderNumber, paymentInit.Reference, agentRef);
            await cartSvc.ClearCartAsync();

            return Results.Ok(new { ok = true, order.OrderNumber, status = "Paid", order.TotalAmount, order.PaymentReference });
        }).RequireAuthorization().WithGroupName("core").WithTags("Orders & Checkout");

        app.MapGet("/api/orders/my", async (ClaimsPrincipal principal, ApplicationDbContext db) =>
        {
            var uid = principal.FindFirstValue(ClaimTypes.NameIdentifier);
            if (string.IsNullOrEmpty(uid)) return Results.Unauthorized();

            var orders = await db.Orders
                .Include(o => o.Items)
                .Where(o => o.UserId == uid)
                .OrderByDescending(o => o.CreatedAt)
                .Select(o => new
                {
                    o.OrderNumber,
                    Status = o.Status.ToString(),
                    PaymentStatus = o.PaymentStatus.ToString(),
                    o.TotalAmount,
                    o.DiscountCode,
                    o.CarrierName,
                    o.TrackingNumber,
                    o.CreatedAt,
                    ItemCount = o.Items.Sum(i => i.Quantity)
                })
                .ToListAsync();

            return Results.Ok(orders);
        }).RequireAuthorization().WithGroupName("core").WithTags("Orders & Checkout");

        app.MapGet("/api/orders/track/{orderNumber}", async (string orderNumber, string email, ApplicationDbContext db) =>
        {
            if (string.IsNullOrWhiteSpace(email))
                return Results.BadRequest(new { ok = false, message = "Customer email query parameter is required to verify tracking lookup." });

            var order = await db.Orders
                .Include(o => o.Items)
                .FirstOrDefaultAsync(o => o.OrderNumber == orderNumber.Trim() && o.CustomerEmail.ToLower() == email.Trim().ToLower());

            if (order is null)
                return Results.NotFound(new { ok = false, message = "No matching order found for that order number and email." });

            return Results.Ok(new
            {
                order.OrderNumber,
                Status = order.Status.ToString(),
                PaymentStatus = order.PaymentStatus.ToString(),
                order.CarrierName,
                order.TrackingNumber,
                order.ShippedAt,
                order.DeliveredAt,
                order.City,
                order.Country,
                Items = order.Items.Select(i => new { i.ProductName, i.SelectedSize, i.Quantity })
            });
        }).WithGroupName("core").WithTags("Orders & Checkout");

        app.MapGet("/api/orders/{orderNumber}", async (string orderNumber, ClaimsPrincipal principal, ApplicationDbContext db) =>
        {
            var uid = principal.FindFirstValue(ClaimTypes.NameIdentifier);
            var isAdmin = principal.IsInRole("SuperAdmin") || principal.IsInRole("Admin") || principal.IsInRole("Manager");
            var order = await db.Orders.Include(o => o.Items).FirstOrDefaultAsync(o => o.OrderNumber == orderNumber.Trim());
            if (order is null) return Results.NotFound(new { ok = false, message = "Order not found." });
            if (!isAdmin && order.UserId != uid) return Results.Forbid();

            return Results.Ok(new
            {
                order.OrderNumber,
                order.CustomerName,
                order.CustomerEmail,
                Status = order.Status.ToString(),
                PaymentStatus = order.PaymentStatus.ToString(),
                order.Subtotal,
                order.DiscountCode,
                order.DiscountAmount,
                order.ShippingCost,
                order.TaxAmount,
                order.TotalAmount,
                order.CarrierName,
                order.TrackingNumber,
                order.CreatedAt,
                Items = order.Items.Select(i => new { i.ProductId, i.ProductName, i.SelectedSize, i.UnitPrice, i.Quantity })
            });
        }).RequireAuthorization().WithGroupName("core").WithTags("Orders & Checkout");

        app.MapPost("/api/orders/{orderNumber}/cancel", async (string orderNumber, ClaimsPrincipal principal, ApplicationDbContext db) =>
        {
            var uid = principal.FindFirstValue(ClaimTypes.NameIdentifier);
            var order = await db.Orders.Include(o => o.Items).FirstOrDefaultAsync(o => o.OrderNumber == orderNumber.Trim() && o.UserId == uid);
            if (order is null) return Results.NotFound(new { ok = false, message = "Order not found." });
            if (order.Status is OrderStatus.Shipped or OrderStatus.Delivered or OrderStatus.Cancelled)
                return Results.BadRequest(new { ok = false, message = $"Cannot cancel order in {order.Status} state." });

            if (order.PaymentStatus == PaymentStatus.Paid)
            {
                foreach (var line in order.Items)
                {
                    var prod = await db.Products.Include(p => p.Variants).FirstOrDefaultAsync(p => p.Id == line.ProductId);
                    if (prod is not null)
                    {
                        var v = prod.Variants.FirstOrDefault(x => x.Size.Equals(line.SelectedSize, StringComparison.OrdinalIgnoreCase));
                        if (v is not null) { v.StockQuantity += line.Quantity; prod.SyncTotalStock(); }
                        else { prod.StockQuantity += line.Quantity; }
                    }
                }
                order.PaymentStatus = PaymentStatus.Refunded;
            }
            order.Status = OrderStatus.Cancelled;
            await db.SaveChangesAsync();
            return Results.Ok(new { ok = true, order.OrderNumber, status = order.Status.ToString(), paymentStatus = order.PaymentStatus.ToString() });
        }).RequireAuthorization().WithGroupName("core").WithTags("Orders & Checkout");

        app.MapGet("/api/installments/my", async (ClaimsPrincipal principal, ApplicationDbContext db) =>
        {
            var uid = principal.FindFirstValue(ClaimTypes.NameIdentifier);
            var plans = await db.InstallmentPlans
                .Include(p => p.Payments)
                .Where(p => p.UserId == uid)
                .OrderByDescending(p => p.CreatedAt)
                .Select(p => new
                {
                    p.Id,
                    p.OrderNumber,
                    Status = p.Status.ToString(),
                    p.TotalAmount,
                    p.AmountPaid,
                    Remaining = p.TotalAmount - p.AmountPaid,
                    p.InstallmentsPaid,
                    p.TotalInstallments,
                    p.NextDueDate,
                    Payments = p.Payments.Select(pay => new { pay.InstallmentNumber, pay.Amount, pay.PaidAt })
                })
                .ToListAsync();
            return Results.Ok(plans);
        }).RequireAuthorization().WithGroupName("core").WithTags("Orders & Checkout");

        app.MapPost("/api/installments/{planId:int}/pay", async (
            int planId,
            ClaimsPrincipal principal,
            ApplicationDbContext db,
            OrderFinalizationService finalizer) =>
        {
            var uid = principal.FindFirstValue(ClaimTypes.NameIdentifier);
            var plan = await db.InstallmentPlans.Include(p => p.Payments).FirstOrDefaultAsync(p => p.Id == planId && p.UserId == uid);
            if (plan is null) return Results.NotFound(new { ok = false, message = "Installment plan not found." });
            if (plan.Status != InstallmentStatus.Active)
                return Results.BadRequest(new { ok = false, message = $"Installment plan is {plan.Status}." });

            var remaining = Math.Max(0m, plan.TotalAmount - plan.AmountPaid);
            var isFinal = plan.InstallmentsPaid + 1 >= plan.TotalInstallments;
            var paymentAmt = isFinal ? remaining : Math.Min(remaining, Math.Round(plan.TotalAmount * 0.30m, 2));

            plan.InstallmentsPaid++;
            plan.AmountPaid += paymentAmt;
            plan.NextDueDate = DateTime.UtcNow.AddDays(14);
            plan.Payments.Add(new InstallmentPayment
            {
                InstallmentNumber = plan.InstallmentsPaid,
                Amount = paymentAmt,
                PaymentProvider = "DemoCard",
                PaymentReference = $"INST-{plan.OrderNumber}-{plan.InstallmentsPaid}"
            });

            if (plan.AmountPaid >= plan.TotalAmount)
            {
                plan.Status = InstallmentStatus.Completed;
                await db.SaveChangesAsync();
                await finalizer.FinalizePaidOrderAsync(plan.OrderNumber, $"LAYAWAY-COMPLETE-{plan.Id}");
            }
            else
            {
                await db.SaveChangesAsync();
            }

            return Results.Ok(new { ok = true, plan.Id, paidAmount = paymentAmt, plan.AmountPaid, remaining = plan.TotalAmount - plan.AmountPaid, status = plan.Status.ToString() });
        }).RequireAuthorization().WithGroupName("core").WithTags("Orders & Checkout");

        // 5. Wishlist & Stock Alerts
        app.MapGet("/api/wishlist", async (ClaimsPrincipal user, ApplicationDbContext db) =>
        {
            var userId = user.FindFirstValue(ClaimTypes.NameIdentifier);
            var items = await db.WishlistItems
                .Include(w => w.Product)
                .Where(w => w.UserId == userId && w.Product != null)
                .OrderByDescending(w => w.CreatedAt)
                .Select(w => new { w.ProductId, w.Product!.Name, w.Product.Slug, w.Product.Price, w.Product.ImageUrl, w.CreatedAt })
                .ToListAsync();
            return Results.Ok(items);
        }).RequireAuthorization().WithGroupName("core").WithTags("Customer");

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

        // 6. AI Shopping Concierge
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

        // 7. Payment Webhooks
        app.MapPost("/api/webhooks/stripe", async (HttpRequest request, PaymentService payments, OrderFinalizationService finalizer) =>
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
                    await finalizer.FinalizePaidOrderAsync(orderNum, sessionId);
            }
            return Results.Ok();
        }).WithGroupName("core").WithTags("Webhooks");

        app.MapPost("/api/webhooks/paystack", async (HttpRequest request, PaymentService payments, OrderFinalizationService finalizer) =>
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
                    await finalizer.FinalizePaidOrderAsync(reference, reference);
            }
            return Results.Ok();
        }).WithGroupName("core").WithTags("Webhooks");

        return app;
    }
}

public record CartAddRequest(int ProductId, string? Size, int Quantity = 1);
public record CartUpdateRequest(int CartItemId, int Quantity);
public record CartRemoveRequest(int CartItemId);
public record PromoRequest(string? Code);
public record WishlistToggleRequest(int ProductId);
public record StockAlertRequest(int ProductId, string? Size, string? Email);
public record AssistantChatRequest(string? Message, bool AdminMode = false, List<AiTurnDto>? History = null);
public record ApiProductReviewRequest(int Rating, string? Comment, bool HasQualityIssue = false);
public record ApiCheckoutItemRequest(int ProductId, string? Size, int Quantity = 1);
public record ApiCheckoutRequest(
    List<ApiCheckoutItemRequest>? Items = null,
    string? PromoCode = null,
    string? ShippingAddress = null,
    string? City = null,
    string? PostalCode = null,
    string? Country = null,
    string? PaymentProvider = "DemoCard",
    string? PaymentPlan = "Full",
    string? AgentCode = null);
