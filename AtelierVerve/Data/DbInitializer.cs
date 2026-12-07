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

        // Ensure RolePermissions table exists even if atelier.db was created earlier
        await db.Database.ExecuteSqlRawAsync("""
            CREATE TABLE IF NOT EXISTS "RolePermissions" (
                "Id" INTEGER NOT NULL CONSTRAINT "PK_RolePermissions" PRIMARY KEY AUTOINCREMENT,
                "RoleName" TEXT NOT NULL,
                "PermissionKey" TEXT NOT NULL,
                "IsGranted" INTEGER NOT NULL
            );
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_RolePermissions_RoleName_PermissionKey"
                ON "RolePermissions" ("RoleName", "PermissionKey");
            """);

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

        if (await db.Categories.AnyAsync())
            return;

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
}
