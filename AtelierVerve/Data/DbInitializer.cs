using AtelierVerve.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace AtelierVerve.Data;

public static class DbInitializer
{
    public static async Task SeedAsync(IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
        var config = scope.ServiceProvider.GetRequiredService<IConfiguration>();

        await db.Database.EnsureCreatedAsync();

        if (db.Database.IsSqlite())
        {
            await EnsureSqliteSchemaUpgradedAsync(db);
        }

        // Seed Roles
        foreach (var role in AppPermissions.AllRoles)
        {
            if (!await roleManager.RoleExistsAsync(role))
                await roleManager.CreateAsync(new IdentityRole(role));
        }

        // Seed Default Permissions per Role
        var existingPerms = await db.RolePermissions
            .Select(rp => new { rp.RoleName, rp.PermissionKey })
            .ToListAsync();
        var existingSet = existingPerms
            .Select(x => $"{x.RoleName}:{x.PermissionKey}")
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var newPerms = new List<RolePermission>();
        foreach (var role in AppPermissions.AllRoles)
        {
            foreach (var perm in AppPermissions.All)
            {
                if (!existingSet.Contains($"{role}:{perm.Key}"))
                {
                    newPerms.Add(new RolePermission
                    {
                        RoleName = role,
                        PermissionKey = perm.Key,
                        IsGranted = AppPermissions.IsDefaultGranted(role, perm.Key)
                    });
                }
            }
        }
        if (newPerms.Count > 0)
        {
            db.RolePermissions.AddRange(newPerms);
            await db.SaveChangesAsync();
        }

        // Seed SuperAdmin User from configuration / environment (not hardcoded in repo)
        var superAdminEmail = config["Seed:SuperAdmin:Email"];
        var superAdminPassword = config["Seed:SuperAdmin:Password"];
        var superAdminName = config["Seed:SuperAdmin:FullName"] ?? "Super Administrator";
        if (!string.IsNullOrWhiteSpace(superAdminEmail) && !string.IsNullOrWhiteSpace(superAdminPassword))
        {
            var superAdmin = await userManager.FindByEmailAsync(superAdminEmail);
            if (superAdmin is null)
            {
                superAdmin = new ApplicationUser
                {
                    UserName = superAdminEmail,
                    Email = superAdminEmail,
                    FullName = superAdminName,
                    EmailConfirmed = true,
                    Country = "Nigeria"
                };
                var createResult = await userManager.CreateAsync(superAdmin, superAdminPassword);
                if (createResult.Succeeded)
                {
                    await userManager.AddToRoleAsync(superAdmin, "SuperAdmin");
                }
            }
            else if (!await userManager.IsInRoleAsync(superAdmin, "SuperAdmin"))
            {
                await userManager.AddToRoleAsync(superAdmin, "SuperAdmin");
            }
        }

        // Seed Admin User
        var adminEmail = "admin@atelierverve.com";
        var admin = await userManager.FindByEmailAsync(adminEmail);
        if (admin is null)
        {
            admin = new ApplicationUser
            {
                UserName = adminEmail,
                Email = adminEmail,
                FullName = "Julian Vance (Creative Director)",
                EmailConfirmed = true,
                DefaultShippingAddress = "42 Mercer Street, Suite 4B",
                City = "New York",
                PostalCode = "10013",
                Country = "United States"
            };
            await userManager.CreateAsync(admin, "Admin123!");
            await userManager.AddToRoleAsync(admin, "Admin");
        }

        // Seed Demo Customer
        var customerEmail = "claire@atelierverve.com";
        var customer = await userManager.FindByEmailAsync(customerEmail);
        if (customer is null)
        {
            customer = new ApplicationUser
            {
                UserName = customerEmail,
                Email = customerEmail,
                FullName = "Claire Laurent",
                EmailConfirmed = true,
                DefaultShippingAddress = "18 Rue des Rosiers",
                City = "Paris",
                PostalCode = "75004",
                Country = "France"
            };
            await userManager.CreateAsync(customer, "Customer123!");
            await userManager.AddToRoleAsync(customer, "Customer");
        }

        if (!await db.Categories.AnyAsync())
        {
            await SeedInitialCatalogAndOrdersAsync(db, customer);
        }

        await EnsureProductVariantsAndDiscountsAsync(db, userManager);
    }

    private static async Task SeedInitialCatalogAndOrdersAsync(ApplicationDbContext db, ApplicationUser customer)
    {

        var outerwear = new Category { Name = "Outerwear", Slug = "outerwear", Description = "Architectural coats, wool overcoats, and weatherproof shells.", DisplayOrder = 1 };
        var knitwear = new Category { Name = "Knitwear & Tops", Slug = "knitwear-tops", Description = "Merino, cashmere, and heavyweight organic jersey.", DisplayOrder = 2 };
        var tailoring = new Category { Name = "Tailoring", Slug = "tailoring", Description = "Relaxed double-breasted suiting and pleated trousers.", DisplayOrder = 3 };
        var footwear = new Category { Name = "Footwear", Slug = "footwear", Description = "Italian calfskin boots and minimalist leather trainers.", DisplayOrder = 4 };
        var accessories = new Category { Name = "Leather & Objects", Slug = "leather-objects", Description = "Structured totes, silk scarves, and tactile everyday objects.", DisplayOrder = 5 };

        db.Categories.AddRange(outerwear, knitwear, tailoring, footwear, accessories);
        await db.SaveChangesAsync();

        var products = new List<Product>
        {
            new()
            {
                Name = "Mercer Double-Faced Wool Overcoat",
                Slug = "mercer-double-faced-wool-overcoat",
                Sku = "AV-OUT-001",
                ShortDescription = "Unlined hand-finished virgin wool coat with dropped shoulders and horn buttons.",
                Description = "Cut from a weighty 680gsm Italian double-faced virgin wool, the Mercer Overcoat drapes cleanly from a relaxed shoulder into a calf-skimming silhouette. Finished with hand-stitched seams, deep welt pockets, and genuine corozo horn buttons.",
                Price = 485m,
                CompareAtPrice = 560m,
                CategoryId = outerwear.Id,
                ImageUrl = "/images/products/wool-overcoat.jpg",
                AvailableSizes = "XS,S,M,L,XL",
                ColorName = "Camel Sand",
                ColorHex = "#C2A685",
                Material = "100% Italian Virgin Wool",
                StockQuantity = 18,
                IsFeatured = true
            },
            new()
            {
                Name = "Studio Technical Trench Coat",
                Slug = "studio-technical-trench-coat",
                Sku = "AV-OUT-002",
                ShortDescription = "Water-repellent Japanese cotton gabardine trench with storm welt.",
                Description = "Engineered from tightly woven water-repellent cotton gabardine, featuring a concealed storm placket, adjustable cuff tabs, and a fluid A-line drape built for transitional city weather.",
                Price = 420m,
                CategoryId = outerwear.Id,
                ImageUrl = "/images/products/trench-coat.svg",
                AvailableSizes = "XS,S,M,L",
                ColorName = "Deep Olive",
                ColorHex = "#3E4739",
                Material = "100% Japanese Cotton Gabardine",
                StockQuantity = 14,
                IsFeatured = true
            },
            new()
            {
                Name = "Cropped Shearling Aviator Jacket",
                Slug = "cropped-shearling-aviator-jacket",
                Sku = "AV-OUT-003",
                ShortDescription = "Supple matte lambskin blouson with plush tonal shearling collar.",
                Description = "A refined take on the heritage flight jacket. Crafted in vegetable-tanned matte lambskin with brushed gunmetal hardware and an insulated cupro lining.",
                Price = 690m,
                CategoryId = outerwear.Id,
                ImageUrl = "/images/products/leather-jacket.svg",
                AvailableSizes = "S,M,L,XL",
                ColorName = "Espresso",
                ColorHex = "#362721",
                Material = "100% Lambskin & Shearling",
                StockQuantity = 7,
                IsFeatured = false
            },
            new()
            {
                Name = "Ribbed Cashmere Crewneck Knit",
                Slug = "ribbed-cashmere-crewneck-knit",
                Sku = "AV-KNT-004",
                ShortDescription = "Grade-A Inner Mongolian cashmere knitted in a lofty 5-gauge English rib.",
                Description = "Spun from two-ply Grade-A cashmere for exceptional warmth without bulk. Designed with a slightly boxy torso, saddle shoulders, and wide ribbed cuffs.",
                Price = 265m,
                CompareAtPrice = 310m,
                CategoryId = knitwear.Id,
                ImageUrl = "/images/products/cashmere-knit.jpg",
                AvailableSizes = "XS,S,M,L,XL",
                ColorName = "Oatmeal Melange",
                ColorHex = "#DDD3C5",
                Material = "100% Grade-A Cashmere",
                StockQuantity = 26,
                IsFeatured = true
            },
            new()
            {
                Name = "Heavyweight Atelier Poplin Shirt",
                Slug = "heavyweight-atelier-poplin-shirt",
                Sku = "AV-KNT-005",
                ShortDescription = "Crisp organic cotton shirting with elongated cuffs and mother-of-pearl buttons.",
                Description = "Tailored in Portugal from high-twist organic cotton poplin with a subtle architectural stiffness. Features a dropped back yoke and curved shirttail hem.",
                Price = 165m,
                CategoryId = knitwear.Id,
                ImageUrl = "/images/products/poplin-shirt.jpg",
                AvailableSizes = "XS,S,M,L,XL",
                ColorName = "Optic Ivory",
                ColorHex = "#F5F2EB",
                Material = "100% Organic Cotton Poplin",
                StockQuantity = 34,
                IsFeatured = false
            },
            new()
            {
                Name = "Sculpted Merino Mock-Neck Tee",
                Slug = "sculpted-merino-mock-neck-tee",
                Sku = "AV-KNT-006",
                ShortDescription = "Fine-gauge superfine merino knit for effortless layering beneath suiting.",
                Description = "Breathable, naturally thermoregulating merino wool knitted in a silky 18-gauge jersey stitch. Holds a clean line at the neckline wash after wash.",
                Price = 135m,
                CategoryId = knitwear.Id,
                ImageUrl = "/images/products/merino-tee.svg",
                AvailableSizes = "XS,S,M,L,XL",
                ColorName = "Charcoal Slate",
                ColorHex = "#2E3033",
                Material = "100% Extrafine Merino Wool",
                StockQuantity = 40,
                IsFeatured = false
            },
            new()
            {
                Name = "Pleated Wide-Leg Wool Trousers",
                Slug = "pleated-wide-leg-wool-trousers",
                Sku = "AV-TLR-007",
                ShortDescription = "High-waisted double-pleated trousers in fluid tropical-weight wool.",
                Description = "Cut with generous volume through the leg and a crisp front crease that elongates the silhouette. Finished with internal horn waist tabs and half-lined cupro interior.",
                Price = 245m,
                CategoryId = tailoring.Id,
                ImageUrl = "/images/products/wool-trousers.svg",
                AvailableSizes = "XS,S,M,L,XL",
                ColorName = "Obsidian Black",
                ColorHex = "#18181A",
                Material = "100% Virgin Wool Barathea",
                StockQuantity = 22,
                IsFeatured = true
            },
            new()
            {
                Name = "Relaxed Double-Breasted Blazer",
                Slug = "relaxed-double-breasted-blazer",
                Sku = "AV-TLR-008",
                ShortDescription = "Soft-shouldered tailored blazer in charcoal melange flannel.",
                Description = "Deconstructed canvas chest construction creates effortless movement while preserving sharp peak lapels. Pairs seamlessly with denim or matching pleated trousers.",
                Price = 395m,
                CompareAtPrice = 450m,
                CategoryId = tailoring.Id,
                ImageUrl = "/images/products/tailored-blazer.svg",
                AvailableSizes = "XS,S,M,L,XL",
                ColorName = "Graphite",
                ColorHex = "#45464A",
                Material = "98% Wool, 2% Elastane Flannel",
                StockQuantity = 12,
                IsFeatured = true
            },
            new()
            {
                Name = "Verve Calfskin Chelsea Boots",
                Slug = "verve-calfskin-chelsea-boots",
                Sku = "AV-FTW-009",
                ShortDescription = "Goodyear-welted Italian leather boots with sculpted stacked sole.",
                Description = "Handcrafted in Marche, Italy using full-grain box calfskin that patinates gracefully. Equipped with tonal elastic gussets and a storm-welted Vibram rubber outsole.",
                Price = 360m,
                CategoryId = footwear.Id,
                ImageUrl = "/images/products/chelsea-boots.jpg",
                AvailableSizes = "38,39,40,41,42,43,44",
                ColorName = "Noir Calfskin",
                ColorHex = "#141414",
                Material = "100% Italian Box Calfskin",
                StockQuantity = 16,
                IsFeatured = true
            },
            new()
            {
                Name = "Minimalist Suede Court Trainers",
                Slug = "minimalist-suede-court-trainers",
                Sku = "AV-FTW-010",
                ShortDescription = "Low-profile Italian suede sneakers on a tonal Margom cup sole.",
                Description = "Understated everyday footwear featuring water-resistant calf suede uppers, supple calfskin lining, and waxed organic cotton laces.",
                Price = 230m,
                CategoryId = footwear.Id,
                ImageUrl = "/images/products/suede-trainers.jpg",
                AvailableSizes = "38,39,40,41,42,43,44",
                ColorName = "Warm Stone",
                ColorHex = "#C8BFA8",
                Material = "Italian Suede & Margom Rubber",
                StockQuantity = 24,
                IsFeatured = false
            },
            new()
            {
                Name = "Architectural Leather Atelier Tote",
                Slug = "architectural-leather-atelier-tote",
                Sku = "AV-ACC-011",
                ShortDescription = "Structured vegetable-tanned tote designed to house a 16-inch laptop.",
                Description = "Molded from smooth full-grain bridle leather with hand-painted edges, an interior suede zip pocket, and discreet embossed foil branding.",
                Price = 340m,
                CategoryId = accessories.Id,
                ImageUrl = "/images/products/leather-tote.svg",
                AvailableSizes = "One Size",
                ColorName = "Cognac Saddle",
                ColorHex = "#8F5333",
                Material = "100% Vegetable-Tanned Bridle Leather",
                StockQuantity = 15,
                IsFeatured = true
            },
            new()
            {
                Name = "Hand-Rolled Mulberry Silk Scarf",
                Slug = "hand-rolled-mulberry-silk-scarf",
                Sku = "AV-ACC-012",
                ShortDescription = "90x90cm printed Como silk twill scarf with hand-rolled edges.",
                Description = "Woven and screen-printed in Como, Italy featuring an abstract geometric motif inspired by mid-century brutalist architecture.",
                Price = 145m,
                CategoryId = accessories.Id,
                ImageUrl = "/images/products/silk-scarf.svg",
                AvailableSizes = "One Size",
                ColorName = "Terracotta & Ivory",
                ColorHex = "#B56145",
                Material = "100% 16-Momme Mulberry Silk",
                StockQuantity = 30,
                IsFeatured = false
            }
        };

        db.Products.AddRange(products);
        await db.SaveChangesAsync();

        // Seed 2 realistic historical orders for Claire & Demo dashboard analytics
        var order1 = new Order
        {
            OrderNumber = "AV-2026-1001",
            UserId = customer.Id,
            CustomerEmail = customer.Email!,
            CustomerName = customer.FullName,
            ShippingAddress = "18 Rue des Rosiers",
            City = "Paris",
            PostalCode = "75004",
            Country = "France",
            Subtotal = 485m,
            ShippingCost = 0m,
            TaxAmount = 38.80m,
            TotalAmount = 523.80m,
            Status = OrderStatus.Delivered,
            PaymentStatus = PaymentStatus.Paid,
            PaymentProvider = "Stripe",
            PaymentReference = "cs_test_a1b2c3d4",
            CreatedAt = DateTime.UtcNow.AddDays(-14),
            Items = new List<OrderItem>
            {
                new()
                {
                    ProductId = products[0].Id,
                    ProductName = products[0].Name,
                    ProductImageUrl = products[0].ImageUrl,
                    SelectedSize = "M",
                    UnitPrice = products[0].Price,
                    Quantity = 1
                }
            }
        };

        var order2 = new Order
        {
            OrderNumber = "AV-2026-1002",
            UserId = customer.Id,
            CustomerEmail = customer.Email!,
            CustomerName = customer.FullName,
            ShippingAddress = "18 Rue des Rosiers",
            City = "Paris",
            PostalCode = "75004",
            Country = "France",
            Subtotal = 410m,
            ShippingCost = 0m,
            TaxAmount = 32.80m,
            TotalAmount = 442.80m,
            Status = OrderStatus.Shipped,
            PaymentStatus = PaymentStatus.Paid,
            PaymentProvider = "DemoCard",
            PaymentReference = "SIM-99284A1B",
            CreatedAt = DateTime.UtcNow.AddDays(-3),
            Items = new List<OrderItem>
            {
                new()
                {
                    ProductId = products[3].Id,
                    ProductName = products[3].Name,
                    ProductImageUrl = products[3].ImageUrl,
                    SelectedSize = "S",
                    UnitPrice = products[3].Price,
                    Quantity = 1
                },
                new()
                {
                    ProductId = products[11].Id,
                    ProductName = products[11].Name,
                    ProductImageUrl = products[11].ImageUrl,
                    SelectedSize = "One Size",
                    UnitPrice = products[11].Price,
                    Quantity = 1
                }
            }
        };

        db.Orders.AddRange(order1, order2);
        await db.SaveChangesAsync();
    }

    private static async Task EnsureProductVariantsAndDiscountsAsync(ApplicationDbContext db, UserManager<ApplicationUser> userManager)
    {
        var productsWithoutVariants = await db.Products
            .Include(p => p.Variants)
            .Where(p => !p.Variants.Any())
            .ToListAsync();

        if (productsWithoutVariants.Count > 0)
        {
            foreach (var p in productsWithoutVariants)
            {
                var sizes = p.AvailableSizes.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                if (sizes.Length == 0) sizes = new[] { "One Size" };

                var total = Math.Max(sizes.Length * 2, p.StockQuantity);
                var baseQty = total / sizes.Length;
                var rem = total % sizes.Length;

                for (var i = 0; i < sizes.Length; i++)
                {
                    var qty = baseQty + (i < rem ? 1 : 0);
                    p.Variants.Add(new ProductVariant
                    {
                        Size = sizes[i],
                        Sku = $"{p.Sku}-{sizes[i].Replace(" ", "").ToUpperInvariant()}",
                        StockQuantity = qty
                    });
                }
                p.StockQuantity = p.Variants.Sum(v => v.StockQuantity);
            }
            await db.SaveChangesAsync();
        }

        if (!await db.DiscountCodes.AnyAsync())
        {
            db.DiscountCodes.AddRange(
                new DiscountCode
                {
                    Code = "ATELIER10",
                    Description = "10% off Autumn / Winter pieces over $150",
                    Type = DiscountType.Percentage,
                    Value = 10m,
                    MinOrderAmount = 150m,
                    IsActive = true
                },
                new DiscountCode
                {
                    Code = "FREESHIP",
                    Description = "Complimentary express shipping on any order",
                    Type = DiscountType.FreeShipping,
                    Value = 0m,
                    MinOrderAmount = 0m,
                    IsActive = true
                }
            );
            await db.SaveChangesAsync();
        }

        // Populate CostPrice on existing products if 0
        var productsNeedingCost = await db.Products.Where(p => p.CostPrice <= 0).ToListAsync();
        if (productsNeedingCost.Count > 0)
        {
            foreach (var p in productsNeedingCost)
            {
                // Realistic wholesale/COGS ratio varying between ~46% and ~62% of retail price
                var ratio = (p.Id % 3) switch
                {
                    0 => 0.48m,
                    1 => 0.54m,
                    _ => 0.62m
                };
                p.CostPrice = Math.Round(p.Price * ratio, 2);
                if (p.PackagingCost <= 0) p.PackagingCost = 4.00m;
                if (p.PaymentFeePercent <= 0) p.PaymentFeePercent = 2.90m;
                if (p.TargetMinMarginPercent <= 0) p.TargetMinMarginPercent = 20.00m;
                if (p.AverageRating <= 0) p.AverageRating = 4.80m;
            }
            await db.SaveChangesAsync();
        }

        // Backfill MarginLedgerEntries for existing paid orders if empty
        if (!await db.MarginLedgerEntries.AnyAsync())
        {
            var marginSvc = new AtelierVerve.Services.MarginIntelligenceService(db);
            var paidOrders = await db.Orders
                .Include(o => o.Items)
                .Where(o => o.PaymentStatus == PaymentStatus.Paid)
                .ToListAsync();
            foreach (var ord in paidOrders)
            {
                await marginSvc.RecordOrderMarginsAsync(ord);
            }
        }

        // Seed Sample Verified Vendor ("Vance & Co. Knitwear")
        var vendorEmail = "vendor@atelierverve.com";
        var vendorUser = await userManager.FindByEmailAsync(vendorEmail);
        if (vendorUser is null)
        {
            vendorUser = new ApplicationUser
            {
                UserName = vendorEmail,
                Email = vendorEmail,
                FullName = "Marcus Vance",
                EmailConfirmed = true,
                PhoneNumber = "+44 20 7946 0192",
                Country = "United Kingdom"
            };
            var vRes = await userManager.CreateAsync(vendorUser, "Vendor123!");
            if (vRes.Succeeded)
            {
                await userManager.AddToRoleAsync(vendorUser, "Vendor");
            }
        }
        else if (!await userManager.IsInRoleAsync(vendorUser, "Vendor"))
        {
            await userManager.AddToRoleAsync(vendorUser, "Vendor");
        }

        var vendorProfile = await db.VendorProfiles.FirstOrDefaultAsync(v => v.UserId == vendorUser.Id);
        if (vendorProfile is null)
        {
            vendorProfile = new VendorProfile
            {
                UserId = vendorUser.Id,
                BusinessName = "Vance & Co. Knitwear",
                Slug = "vance-co-knitwear",
                VendorType = VendorType.Manufacturer,
                RegistrationNumber = "UK-CO-0948124",
                TaxId = "GB-884120911",
                ContactPhone = "+44 20 7946 0192",
                WarehouseCity = "London",
                WarehouseCountry = "United Kingdom",
                BankName = "Monzo Business UK",
                BankAccountName = "Vance & Co. Knitwear Ltd",
                BankAccountLast4 = "4821",
                CommissionRatePercent = 8.00m,
                Status = VendorVerificationStatus.Approved,
                ReviewedByEmail = "system@atelierverve.com",
                ReviewedAt = DateTime.UtcNow,
                ReviewNotes = "Verified heritage knitwear manufacturer."
            };
            db.VendorProfiles.Add(vendorProfile);
            await db.SaveChangesAsync();
        }

        // Attach Ribbed Cashmere Crewneck Knit & Leather Tote to sample vendor if unowned
        var vendorSkus = new[] { "AV-KNT-004", "AV-ACC-011" };
        var vendorProds = await db.Products.Where(p => vendorSkus.Contains(p.Sku) && p.VendorId == null).ToListAsync();
        if (vendorProds.Count > 0)
        {
            foreach (var vp in vendorProds)
            {
                vp.VendorId = vendorProfile.Id;
                vp.PlatformCommissionPercent = vendorProfile.CommissionRatePercent;
            }
            await db.SaveChangesAsync();
        }

        if (!await db.VendorOrders.AnyAsync())
        {
            var escrowSvc = new AtelierVerve.Services.VendorEscrowService(db);
            var paidOrders = await db.Orders
                .Include(o => o.Items)
                .Where(o => o.PaymentStatus == PaymentStatus.Paid)
                .ToListAsync();
            foreach (var ord in paidOrders)
            {
                await escrowSvc.CreateVendorSubOrdersAsync(ord);
            }
        }

        // Seed B2B Wholesale Bulk Tiers on key items
        if (!await db.ProductBulkTiers.AnyAsync())
        {
            var poplin = await db.Products.FirstOrDefaultAsync(p => p.Sku == "AV-KNT-005");
            var cashmere = await db.Products.FirstOrDefaultAsync(p => p.Sku == "AV-KNT-004");
            var tote = await db.Products.FirstOrDefaultAsync(p => p.Sku == "AV-ACC-011");

            if (poplin is not null)
            {
                db.ProductBulkTiers.AddRange(
                    new ProductBulkTier { ProductId = poplin.Id, MinQuantity = 5, UnitPrice = 140m },
                    new ProductBulkTier { ProductId = poplin.Id, MinQuantity = 15, UnitPrice = 120m }
                );
            }
            if (cashmere is not null)
            {
                db.ProductBulkTiers.AddRange(
                    new ProductBulkTier { ProductId = cashmere.Id, MinQuantity = 4, UnitPrice = 235m },
                    new ProductBulkTier { ProductId = cashmere.Id, MinQuantity = 10, UnitPrice = 215m }
                );
            }
            if (tote is not null)
            {
                db.ProductBulkTiers.AddRange(
                    new ProductBulkTier { ProductId = tote.Id, MinQuantity = 3, UnitPrice = 305m },
                    new ProductBulkTier { ProductId = tote.Id, MinQuantity = 10, UnitPrice = 275m }
                );
            }
            await db.SaveChangesAsync();
        }

        // Seed Sample Verified Buyer Feedback
        if (!await db.ProductFeedbacks.AnyAsync())
        {
            var overcoat = await db.Products.FirstOrDefaultAsync(p => p.Sku == "AV-OUT-001");
            if (overcoat is not null)
            {
                db.ProductFeedbacks.Add(new ProductFeedback
                {
                    ProductId = overcoat.Id,
                    AuthorName = "Claire Laurent",
                    Rating = 5,
                    Comment = "Impeccable 680gsm wool drape and hand-finished seams. Worth every penny.",
                    HasQualityIssue = false
                });
                overcoat.AverageRating = 5.0m;
                overcoat.RatingCount = 1;
                await db.SaveChangesAsync();
            }
        }

        // Seed Sample JForce-style Sales Agent ("Amara Okafor" / AGT-JFORCE1)
        var agentEmail = "agent@atelierverve.com";
        var agentUser = await userManager.FindByEmailAsync(agentEmail);
        if (agentUser is null)
        {
            agentUser = new ApplicationUser
            {
                UserName = agentEmail,
                Email = agentEmail,
                FullName = "Amara Okafor",
                EmailConfirmed = true,
                PhoneNumber = "+234 803 555 0199",
                City = "Lagos",
                Country = "Nigeria"
            };
            var aRes = await userManager.CreateAsync(agentUser, "Agent123!");
            if (aRes.Succeeded)
            {
                await userManager.AddToRoleAsync(agentUser, "Agent");
            }
        }
        else if (!await userManager.IsInRoleAsync(agentUser, "Agent"))
        {
            await userManager.AddToRoleAsync(agentUser, "Agent");
        }

        if (!await db.AgentProfiles.AnyAsync(a => a.UserId == agentUser.Id))
        {
            db.AgentProfiles.Add(new AgentProfile
            {
                UserId = agentUser.Id,
                AgentCode = "AGT-JFORCE1",
                FullName = agentUser.FullName,
                PhoneNumber = agentUser.PhoneNumber ?? "+234 803 555 0199",
                City = "Lagos",
                Country = "Nigeria",
                BankName = "GTBank",
                BankAccountName = "Amara Okafor",
                BankAccountLast4 = "7742",
                CommissionRatePercent = 5.00m,
                Status = AgentVerificationStatus.Approved,
                TotalClicks = 18
            });
            await db.SaveChangesAsync();
        }
    }

    private static async Task EnsureSqliteSchemaUpgradedAsync(ApplicationDbContext db)
    {
        await db.Database.ExecuteSqlRawAsync("""
            CREATE TABLE IF NOT EXISTS "RolePermissions" (
                "Id" INTEGER NOT NULL CONSTRAINT "PK_RolePermissions" PRIMARY KEY AUTOINCREMENT,
                "RoleName" TEXT NOT NULL,
                "PermissionKey" TEXT NOT NULL,
                "IsGranted" INTEGER NOT NULL
            );
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_RolePermissions_RoleName_PermissionKey"
                ON "RolePermissions" ("RoleName", "PermissionKey");

            CREATE TABLE IF NOT EXISTS "ProductVariants" (
                "Id" INTEGER NOT NULL CONSTRAINT "PK_ProductVariants" PRIMARY KEY AUTOINCREMENT,
                "ProductId" INTEGER NOT NULL,
                "Size" TEXT NOT NULL,
                "Sku" TEXT NOT NULL,
                "StockQuantity" INTEGER NOT NULL,
                "Version" INTEGER NOT NULL DEFAULT 1,
                CONSTRAINT "FK_ProductVariants_Products_ProductId" FOREIGN KEY ("ProductId") REFERENCES "Products" ("Id") ON DELETE CASCADE
            );
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_ProductVariants_ProductId_Size"
                ON "ProductVariants" ("ProductId", "Size");

            CREATE TABLE IF NOT EXISTS "ProductImages" (
                "Id" INTEGER NOT NULL CONSTRAINT "PK_ProductImages" PRIMARY KEY AUTOINCREMENT,
                "ProductId" INTEGER NOT NULL,
                "ImageUrl" TEXT NOT NULL,
                "AltText" TEXT NULL,
                "SortOrder" INTEGER NOT NULL,
                CONSTRAINT "FK_ProductImages_Products_ProductId" FOREIGN KEY ("ProductId") REFERENCES "Products" ("Id") ON DELETE CASCADE
            );

            CREATE TABLE IF NOT EXISTS "DiscountCodes" (
                "Id" INTEGER NOT NULL CONSTRAINT "PK_DiscountCodes" PRIMARY KEY AUTOINCREMENT,
                "Code" TEXT NOT NULL,
                "Description" TEXT NOT NULL,
                "Type" INTEGER NOT NULL,
                "Value" TEXT NOT NULL,
                "MinOrderAmount" TEXT NOT NULL,
                "MaxUses" INTEGER NULL,
                "TimesUsed" INTEGER NOT NULL,
                "ExpiresAt" TEXT NULL,
                "IsActive" INTEGER NOT NULL,
                "CreatedAt" TEXT NOT NULL
            );
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_DiscountCodes_Code" ON "DiscountCodes" ("Code");

            CREATE TABLE IF NOT EXISTS "WishlistItems" (
                "Id" INTEGER NOT NULL CONSTRAINT "PK_WishlistItems" PRIMARY KEY AUTOINCREMENT,
                "UserId" TEXT NOT NULL,
                "ProductId" INTEGER NOT NULL,
                "CreatedAt" TEXT NOT NULL,
                CONSTRAINT "FK_WishlistItems_Products_ProductId" FOREIGN KEY ("ProductId") REFERENCES "Products" ("Id") ON DELETE CASCADE
            );
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_WishlistItems_UserId_ProductId"
                ON "WishlistItems" ("UserId", "ProductId");

            CREATE TABLE IF NOT EXISTS "StockAlerts" (
                "Id" INTEGER NOT NULL CONSTRAINT "PK_StockAlerts" PRIMARY KEY AUTOINCREMENT,
                "ProductId" INTEGER NOT NULL,
                "Size" TEXT NOT NULL,
                "Email" TEXT NOT NULL,
                "IsNotified" INTEGER NOT NULL,
                "CreatedAt" TEXT NOT NULL,
                CONSTRAINT "FK_StockAlerts_Products_ProductId" FOREIGN KEY ("ProductId") REFERENCES "Products" ("Id") ON DELETE CASCADE
            );

            CREATE TABLE IF NOT EXISTS "AdminAuditLogs" (
                "Id" INTEGER NOT NULL CONSTRAINT "PK_AdminAuditLogs" PRIMARY KEY AUTOINCREMENT,
                "ActorEmail" TEXT NOT NULL,
                "Action" TEXT NOT NULL,
                "EntityType" TEXT NOT NULL,
                "EntityId" TEXT NULL,
                "Details" TEXT NOT NULL,
                "CreatedAt" TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS "EmailOutbox" (
                "Id" INTEGER NOT NULL CONSTRAINT "PK_EmailOutbox" PRIMARY KEY AUTOINCREMENT,
                "ToEmail" TEXT NOT NULL,
                "Subject" TEXT NOT NULL,
                "HtmlBody" TEXT NOT NULL,
                "Status" TEXT NOT NULL,
                "ErrorMessage" TEXT NULL,
                "CreatedAt" TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS "MarginLedgerEntries" (
                "Id" INTEGER NOT NULL CONSTRAINT "PK_MarginLedgerEntries" PRIMARY KEY AUTOINCREMENT,
                "OrderId" INTEGER NOT NULL,
                "OrderNumber" TEXT NOT NULL,
                "ProductId" INTEGER NOT NULL,
                "ProductName" TEXT NOT NULL,
                "Sku" TEXT NOT NULL,
                "Quantity" INTEGER NOT NULL,
                "GrossRevenue" TEXT NOT NULL,
                "PromoDiscountLoss" TEXT NOT NULL,
                "ShippingSubsidyLoss" TEXT NOT NULL,
                "GatewayAndPlatformFees" TEXT NOT NULL,
                "TotalUnitCost" TEXT NOT NULL,
                "NetProfit" TEXT NOT NULL,
                "TargetMinProfit" TEXT NOT NULL,
                "LeakageAmount" TEXT NOT NULL,
                "DecisionNote" TEXT NOT NULL,
                "CreatedAt" TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS "VendorProfiles" (
                "Id" INTEGER NOT NULL CONSTRAINT "PK_VendorProfiles" PRIMARY KEY AUTOINCREMENT,
                "UserId" TEXT NOT NULL,
                "BusinessName" TEXT NOT NULL,
                "Slug" TEXT NOT NULL,
                "VendorType" INTEGER NOT NULL,
                "RegistrationNumber" TEXT NOT NULL,
                "TaxId" TEXT NULL,
                "ContactPhone" TEXT NOT NULL,
                "WarehouseCity" TEXT NOT NULL,
                "WarehouseCountry" TEXT NOT NULL,
                "BankName" TEXT NOT NULL,
                "BankAccountName" TEXT NOT NULL,
                "BankAccountLast4" TEXT NOT NULL,
                "KybDocumentPath" TEXT NULL,
                "KybDocumentOriginalName" TEXT NULL,
                "CommissionRatePercent" TEXT NOT NULL,
                "Status" INTEGER NOT NULL,
                "ReviewNotes" TEXT NULL,
                "ReviewedByEmail" TEXT NULL,
                "ReviewedAt" TEXT NULL,
                "CreatedAt" TEXT NOT NULL
            );
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_VendorProfiles_UserId" ON "VendorProfiles" ("UserId");
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_VendorProfiles_Slug" ON "VendorProfiles" ("Slug");

            CREATE TABLE IF NOT EXISTS "VendorOrders" (
                "Id" INTEGER NOT NULL CONSTRAINT "PK_VendorOrders" PRIMARY KEY AUTOINCREMENT,
                "OrderId" INTEGER NOT NULL,
                "OrderNumber" TEXT NOT NULL,
                "VendorId" INTEGER NOT NULL,
                "GrossAmount" TEXT NOT NULL,
                "PlatformCommission" TEXT NOT NULL,
                "NetVendorPayout" TEXT NOT NULL,
                "FulfillmentStatus" INTEGER NOT NULL,
                "EscrowStatus" INTEGER NOT NULL,
                "CarrierName" TEXT NULL,
                "TrackingNumber" TEXT NULL,
                "DeliveredAt" TEXT NULL,
                "ReleasedAt" TEXT NULL,
                "CreatedAt" TEXT NOT NULL,
                CONSTRAINT "FK_VendorOrders_VendorProfiles_VendorId" FOREIGN KEY ("VendorId") REFERENCES "VendorProfiles" ("Id") ON DELETE CASCADE
            );

            CREATE TABLE IF NOT EXISTS "ProductBulkTiers" (
                "Id" INTEGER NOT NULL CONSTRAINT "PK_ProductBulkTiers" PRIMARY KEY AUTOINCREMENT,
                "ProductId" INTEGER NOT NULL,
                "MinQuantity" INTEGER NOT NULL,
                "UnitPrice" TEXT NOT NULL,
                CONSTRAINT "FK_ProductBulkTiers_Products_ProductId" FOREIGN KEY ("ProductId") REFERENCES "Products" ("Id") ON DELETE CASCADE
            );

            CREATE TABLE IF NOT EXISTS "InstallmentPlans" (
                "Id" INTEGER NOT NULL CONSTRAINT "PK_InstallmentPlans" PRIMARY KEY AUTOINCREMENT,
                "OrderId" INTEGER NOT NULL,
                "OrderNumber" TEXT NOT NULL,
                "UserId" TEXT NULL,
                "TotalAmount" TEXT NOT NULL,
                "AmountPaid" TEXT NOT NULL,
                "TotalInstallments" INTEGER NOT NULL,
                "InstallmentsPaid" INTEGER NOT NULL,
                "Status" INTEGER NOT NULL,
                "NextDueDate" TEXT NOT NULL,
                "CreatedAt" TEXT NOT NULL,
                CONSTRAINT "FK_InstallmentPlans_Orders_OrderId" FOREIGN KEY ("OrderId") REFERENCES "Orders" ("Id") ON DELETE CASCADE
            );

            CREATE TABLE IF NOT EXISTS "InstallmentPayments" (
                "Id" INTEGER NOT NULL CONSTRAINT "PK_InstallmentPayments" PRIMARY KEY AUTOINCREMENT,
                "InstallmentPlanId" INTEGER NOT NULL,
                "InstallmentNumber" INTEGER NOT NULL,
                "Amount" TEXT NOT NULL,
                "PaymentProvider" TEXT NOT NULL,
                "PaymentReference" TEXT NULL,
                "PaidAt" TEXT NOT NULL,
                CONSTRAINT "FK_InstallmentPayments_InstallmentPlans_InstallmentPlanId" FOREIGN KEY ("InstallmentPlanId") REFERENCES "InstallmentPlans" ("Id") ON DELETE CASCADE
            );

            CREATE TABLE IF NOT EXISTS "ProductFeedbacks" (
                "Id" INTEGER NOT NULL CONSTRAINT "PK_ProductFeedbacks" PRIMARY KEY AUTOINCREMENT,
                "ProductId" INTEGER NOT NULL,
                "UserId" TEXT NULL,
                "AuthorName" TEXT NOT NULL,
                "Rating" INTEGER NOT NULL,
                "Comment" TEXT NOT NULL,
                "HasQualityIssue" INTEGER NOT NULL,
                "CreatedAt" TEXT NOT NULL,
                CONSTRAINT "FK_ProductFeedbacks_Products_ProductId" FOREIGN KEY ("ProductId") REFERENCES "Products" ("Id") ON DELETE CASCADE
            );

            CREATE TABLE IF NOT EXISTS "AgentProfiles" (
                "Id" INTEGER NOT NULL CONSTRAINT "PK_AgentProfiles" PRIMARY KEY AUTOINCREMENT,
                "UserId" TEXT NOT NULL,
                "AgentCode" TEXT NOT NULL,
                "FullName" TEXT NOT NULL,
                "PhoneNumber" TEXT NOT NULL,
                "City" TEXT NOT NULL,
                "Country" TEXT NOT NULL,
                "BankName" TEXT NOT NULL,
                "BankAccountName" TEXT NOT NULL,
                "BankAccountLast4" TEXT NOT NULL,
                "IdDocumentPath" TEXT NULL,
                "IdDocumentOriginalName" TEXT NULL,
                "CommissionRatePercent" TEXT NOT NULL,
                "Status" INTEGER NOT NULL,
                "TotalClicks" INTEGER NOT NULL,
                "CreatedAt" TEXT NOT NULL
            );
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_AgentProfiles_UserId" ON "AgentProfiles" ("UserId");
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_AgentProfiles_AgentCode" ON "AgentProfiles" ("AgentCode");

            CREATE TABLE IF NOT EXISTS "AgentCommissionOrders" (
                "Id" INTEGER NOT NULL CONSTRAINT "PK_AgentCommissionOrders" PRIMARY KEY AUTOINCREMENT,
                "AgentId" INTEGER NOT NULL,
                "OrderId" INTEGER NOT NULL,
                "OrderNumber" TEXT NOT NULL,
                "ClientName" TEXT NOT NULL,
                "ClientEmail" TEXT NOT NULL,
                "OrderTotal" TEXT NOT NULL,
                "CommissionAmount" TEXT NOT NULL,
                "Status" INTEGER NOT NULL,
                "IsSafeMarginVerified" INTEGER NOT NULL,
                "CreatedAt" TEXT NOT NULL,
                CONSTRAINT "FK_AgentCommissionOrders_AgentProfiles_AgentId" FOREIGN KEY ("AgentId") REFERENCES "AgentProfiles" ("Id") ON DELETE CASCADE
            );

            CREATE TABLE IF NOT EXISTS "SystemSettings" (
                "Id" INTEGER NOT NULL CONSTRAINT "PK_SystemSettings" PRIMARY KEY AUTOINCREMENT,
                "Key" TEXT NOT NULL,
                "Value" TEXT NOT NULL,
                "UpdatedAt" TEXT NOT NULL
            );
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_SystemSettings_Key" ON "SystemSettings" ("Key");

            CREATE TABLE IF NOT EXISTS "UserRefreshTokens" (
                "Id" INTEGER NOT NULL CONSTRAINT "PK_UserRefreshTokens" PRIMARY KEY AUTOINCREMENT,
                "UserId" TEXT NOT NULL,
                "TokenHash" TEXT NOT NULL,
                "DeviceName" TEXT NOT NULL,
                "IpAddress" TEXT NOT NULL,
                "IssuedAt" TEXT NOT NULL,
                "ExpiresAt" TEXT NOT NULL,
                "RevokedAt" TEXT NULL,
                CONSTRAINT "FK_UserRefreshTokens_AspNetUsers_UserId" FOREIGN KEY ("UserId") REFERENCES "AspNetUsers" ("Id") ON DELETE CASCADE
            );
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_UserRefreshTokens_TokenHash" ON "UserRefreshTokens" ("TokenHash");
            CREATE INDEX IF NOT EXISTS "IX_UserRefreshTokens_UserId" ON "UserRefreshTokens" ("UserId");
            """);

        // Add new columns on Orders table if upgrading from an older atelier.db
        var existingCols = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var conn = db.Database.GetDbConnection();
        if (conn.State != System.Data.ConnectionState.Open)
            await conn.OpenAsync();
        await using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "PRAGMA table_info('Orders');";
            await using var reader = await cmd.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                existingCols.Add(reader.GetString(1));
            }
        }

        var alterStatements = new (string Col, string Sql)[]
        {
            ("DiscountCode", """ALTER TABLE "Orders" ADD COLUMN "DiscountCode" TEXT NULL;"""),
            ("DiscountAmount", """ALTER TABLE "Orders" ADD COLUMN "DiscountAmount" TEXT NOT NULL DEFAULT '0';"""),
            ("CarrierName", """ALTER TABLE "Orders" ADD COLUMN "CarrierName" TEXT NULL;"""),
            ("TrackingNumber", """ALTER TABLE "Orders" ADD COLUMN "TrackingNumber" TEXT NULL;"""),
            ("ShippedAt", """ALTER TABLE "Orders" ADD COLUMN "ShippedAt" TEXT NULL;"""),
            ("DeliveredAt", """ALTER TABLE "Orders" ADD COLUMN "DeliveredAt" TEXT NULL;""")
        };

        foreach (var (col, sql) in alterStatements)
        {
            if (!existingCols.Contains(col))
            {
                await db.Database.ExecuteSqlRawAsync(sql);
            }
        }

        // Add unit economics & quality columns on Products table if upgrading from older atelier.db
        var existingProdCols = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        await using (var pCmd = conn.CreateCommand())
        {
            pCmd.CommandText = "PRAGMA table_info('Products');";
            await using var pReader = await pCmd.ExecuteReaderAsync();
            while (await pReader.ReadAsync())
            {
                existingProdCols.Add(pReader.GetString(1));
            }
        }

        var prodAlters = new (string Col, string Sql)[]
        {
            ("CostPrice", """ALTER TABLE "Products" ADD COLUMN "CostPrice" TEXT NOT NULL DEFAULT '0';"""),
            ("PackagingCost", """ALTER TABLE "Products" ADD COLUMN "PackagingCost" TEXT NOT NULL DEFAULT '4.00';"""),
            ("PaymentFeePercent", """ALTER TABLE "Products" ADD COLUMN "PaymentFeePercent" TEXT NOT NULL DEFAULT '2.90';"""),
            ("PlatformCommissionPercent", """ALTER TABLE "Products" ADD COLUMN "PlatformCommissionPercent" TEXT NOT NULL DEFAULT '0';"""),
            ("TargetMinMarginPercent", """ALTER TABLE "Products" ADD COLUMN "TargetMinMarginPercent" TEXT NOT NULL DEFAULT '20.00';"""),
            ("AverageRating", """ALTER TABLE "Products" ADD COLUMN "AverageRating" TEXT NOT NULL DEFAULT '4.80';"""),
            ("RatingCount", """ALTER TABLE "Products" ADD COLUMN "RatingCount" INTEGER NOT NULL DEFAULT 0;"""),
            ("UnitsSold", """ALTER TABLE "Products" ADD COLUMN "UnitsSold" INTEGER NOT NULL DEFAULT 0;"""),
            ("ReturnCount", """ALTER TABLE "Products" ADD COLUMN "ReturnCount" INTEGER NOT NULL DEFAULT 0;"""),
            ("DefectCount", """ALTER TABLE "Products" ADD COLUMN "DefectCount" INTEGER NOT NULL DEFAULT 0;"""),
            ("VendorId", """ALTER TABLE "Products" ADD COLUMN "VendorId" INTEGER NULL;"""),
            ("MinOrderQuantity", """ALTER TABLE "Products" ADD COLUMN "MinOrderQuantity" INTEGER NOT NULL DEFAULT 1;"""),
            ("AllowInstallments", """ALTER TABLE "Products" ADD COLUMN "AllowInstallments" INTEGER NOT NULL DEFAULT 1;""")
        };

        foreach (var (col, sql) in prodAlters)
        {
            if (!existingProdCols.Contains(col))
            {
                await db.Database.ExecuteSqlRawAsync(sql);
            }
        }

        // Add email OTP columns on AspNetUsers table if upgrading from older atelier.db
        var existingUserCols = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        await using (var uCmd = conn.CreateCommand())
        {
            uCmd.CommandText = "PRAGMA table_info('AspNetUsers');";
            await using var uReader = await uCmd.ExecuteReaderAsync();
            while (await uReader.ReadAsync())
            {
                existingUserCols.Add(uReader.GetString(1));
            }
        }

        var userAlters = new (string Col, string Sql)[]
        {
            ("EmailOtpCode", """ALTER TABLE "AspNetUsers" ADD COLUMN "EmailOtpCode" TEXT NULL;"""),
            ("EmailOtpExpiresAt", """ALTER TABLE "AspNetUsers" ADD COLUMN "EmailOtpExpiresAt" TEXT NULL;"""),
            ("EmailOtpAttempts", """ALTER TABLE "AspNetUsers" ADD COLUMN "EmailOtpAttempts" INTEGER NOT NULL DEFAULT 0;""")
        };

        foreach (var (col, sql) in userAlters)
        {
            if (!existingUserCols.Contains(col))
            {
                await db.Database.ExecuteSqlRawAsync(sql);
            }
        }
    }
}
