using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using AtelierVerve.Data;
using AtelierVerve.Models;
using Microsoft.EntityFrameworkCore;

namespace AtelierVerve.Services;

public record AiTurnDto(string Role, string Text);

public record AiUploadedAttachment(string FileName, string ContentType, byte[] Bytes, string? SavedPublicUrl);

public record AssistantProductCard(
    int Id,
    string Name,
    string Slug,
    decimal Price,
    string ImageUrl,
    string Category,
    string DefaultSize,
    int TotalStock
);

public record AssistantReply(
    string Answer,
    bool InScope,
    string ProviderUsed,
    List<AssistantProductCard> Products,
    CartSummaryDto? UpdatedCart = null,
    string? ActionExecuted = null
);

public record ProductCopyDraft(
    string Sku,
    string Slug,
    string ShortDescription,
    string Description
);

public class AiAssistantService
{
    private readonly ApplicationDbContext _db;
    private readonly IConfiguration _config;
    private readonly IHttpClientFactory _httpFactory;
    private readonly PermissionService _permissions;
    private readonly MarginIntelligenceService _margins;
    private readonly CartService _cart;
    private readonly AuditService _audit;

    private static readonly string[] OffTopicSignals =
    {
        "president", "capital of", "weather in", "write a python", "write javascript", "solve integral",
        "recipe for", "bitcoin price", "stock market", "horoscope", "football match", "election",
        "homework", "essay about", "translate poem", "who won the", "celebrity gossip", "joke about"
    };

    private static readonly string[] StoreDomainSignals =
    {
        "coat", "overcoat", "trench", "jacket", "knit", "cashmere", "sweater", "shirt", "merino",
        "trouser", "blazer", "suit", "boot", "shoe", "trainer", "sneaker", "tote", "bag", "scarf",
        "size", "stock", "available", "price", "cost", "cheap", "under", "budget", "color", "material",
        "wool", "leather", "silk", "cotton", "shipping", "delivery", "return", "refund", "promo",
        "discount", "coupon", "code", "order", "track", "status", "bag", "cart", "checkout",
        "pay", "stripe", "paystack", "product", "catalog", "recommend", "outfit", "wear", "low stock",
        "revenue", "sales", "admin", "inventory", "restock", "sku", "margin", "profit", "voucher",
        "agent", "commission", "referral", "vendor", "list", "upload", "create", "add", "apply", "layaway"
    };

    public AiAssistantService(
        ApplicationDbContext db,
        IConfiguration config,
        IHttpClientFactory httpFactory,
        PermissionService permissions,
        MarginIntelligenceService margins,
        CartService cart,
        AuditService audit)
    {
        _db = db;
        _config = config;
        _httpFactory = httpFactory;
        _permissions = permissions;
        _margins = margins;
        _cart = cart;
        _audit = audit;
    }

    public async Task<string?> GetConfigValueAsync(string key)
    {
        var dbVal = await _db.SystemSettings
            .Where(s => s.Key == key)
            .Select(s => s.Value)
            .FirstOrDefaultAsync();

        if (!string.IsNullOrWhiteSpace(dbVal))
            return dbVal.Trim();

        var cfgVal = _config[key];
        return string.IsNullOrWhiteSpace(cfgVal) ? null : cfgVal.Trim();
    }

    public async Task<AssistantReply> AskAsync(
        string message,
        List<AiTurnDto>? history,
        ClaimsPrincipal user,
        bool adminMode,
        AiUploadedAttachment? attachment = null)
    {
        var query = message?.Trim() ?? string.Empty;
        history ??= new List<AiTurnDto>();

        if (string.IsNullOrWhiteSpace(query) && attachment is null)
        {
            return new AssistantReply(
                "Hi! I'm Atelier AI. Ask me naturally about pieces, sizing, promos, your order, or tell me to add items, draft pitches, or list an uploaded product.",
                true,
                "Atelier-BuiltIn",
                new());
        }

        if (IsClearlyOffTopic(query))
        {
            return new AssistantReply(
                "I'm strictly scoped to AtelierVerve website tasks—helping with products, sizing, shopping bag actions, promo codes, layaway/orders, sales agent links, or store management. I can't help with unrelated topics.",
                false,
                "Atelier-Guardrail",
                new());
        }

        var isAdmin = adminMode || user.IsInRole("SuperAdmin") || user.IsInRole("Admin") || user.IsInRole("Manager");
        var canAdminInsights = isAdmin && await _permissions.HasPermissionAsync(user, AppPermissions.DashboardView);
        var canCreateProducts = await CanUserCreateProductAsync(user);
        var userId = user.FindFirstValue(ClaimTypes.NameIdentifier);
        var agentProfile = string.IsNullOrEmpty(userId)
            ? null
            : await _db.AgentProfiles.FirstOrDefaultAsync(a => a.UserId == userId);

        var products = await _db.Products
            .Include(p => p.Category)
            .Include(p => p.Variants)
            .Include(p => p.BulkTiers)
            .Where(p => p.IsActive)
            .ToListAsync();

        var activeDiscounts = await _db.DiscountCodes
            .Where(d => d.IsActive && (!d.ExpiresAt.HasValue || d.ExpiresAt >= DateTime.UtcNow))
            .ToListAsync();

        // 1) Check direct executable automations first (upload + create product, add to bag, apply promo, restock, agent referral pitch)
        var autoResult = await TryExecuteDirectAutomationAsync(query, history, user, canCreateProducts, canAdminInsights, agentProfile, products, activeDiscounts, attachment);
        if (autoResult is not null)
        {
            return autoResult;
        }

        var matchedProducts = FindRelevantProducts(query, products);
        var orderContext = await TryBuildOrderContextAsync(query, user, canAdminInsights);

        string? roleContext = null;
        if (canAdminInsights)
        {
            var lowStock = products.Where(p => p.StockQuantity <= 10).OrderBy(p => p.StockQuantity).Take(6).ToList();
            var orders = await _db.Orders.ToListAsync();
            var paidRevenue = orders.Where(o => o.PaymentStatus == PaymentStatus.Paid).Sum(o => o.TotalAmount);
            var ledger = await _db.MarginLedgerEntries.ToListAsync();
            var netProfit = ledger.Sum(l => l.NetProfit);
            var promoLeak = ledger.Sum(l => l.PromoDiscountLoss);
            var analyses = products.Select(p => _margins.AnalyzeProduct(p)).ToList();
            var avgSafe = analyses.Count > 0 ? Math.Round(analyses.Average(a => a.MaxSafeVoucherPercent), 1) : 0m;
            roleContext = $"ADMIN TELEMETRY: Paid Revenue=${paidRevenue:N2}, Orders={orders.Count}, NetProfit=${netProfit:N2}, PromoLeak=${promoLeak:N2}, AvgSafeVoucher={avgSafe}%, LowStock=[{string.Join(", ", lowStock.Select(p => $"{p.Name}({p.Sku}:{p.StockQuantity})"))}].";
        }
        else if (agentProfile is not null)
        {
            roleContext = $"SALES AGENT CONTEXT: Name={agentProfile.FullName}, Code={agentProfile.AgentCode}, Commission={agentProfile.CommissionRatePercent}%, Status={agentProfile.Status}, ReferralUrl=/?ref={agentProfile.AgentCode}.";
        }

        // 2) Try Free Cloud / Local LLMs for genuine human conversation + multimodal vision + optional action JSON
        var geminiKey = await GetConfigValueAsync("AI:GeminiApiKey");
        if (!string.IsNullOrWhiteSpace(geminiKey))
        {
            var llmRes = await TryCallGeminiAgentAsync(geminiKey, query, history, matchedProducts, products, activeDiscounts, orderContext, roleContext, attachment);
            if (llmRes is not null)
                return await ProcessLlmStructuredResponseAsync(llmRes, "Gemini-Free", user, canCreateProducts, matchedProducts, products);
        }

        var groqKey = await GetConfigValueAsync("AI:GroqApiKey");
        if (!string.IsNullOrWhiteSpace(groqKey))
        {
            var llmRes = await TryCallOpenAiCompatibleAsync(
                "https://api.groq.com/openai/v1/chat/completions",
                groqKey,
                await GetConfigValueAsync("AI:GroqModel") ?? "llama-3.3-70b-versatile",
                query, history, matchedProducts, products, activeDiscounts, orderContext, roleContext);
            if (llmRes is not null)
                return await ProcessLlmStructuredResponseAsync(llmRes, "Groq-Free", user, canCreateProducts, matchedProducts, products);
        }

        var ollamaUrl = await GetConfigValueAsync("AI:OllamaUrl");
        if (!string.IsNullOrWhiteSpace(ollamaUrl))
        {
            var ollamaModel = await GetConfigValueAsync("AI:OllamaModel") ?? "llama3.2";
            var llmRes = await TryCallOllamaChatAsync(ollamaUrl, ollamaModel, query, history, matchedProducts, products, activeDiscounts, orderContext, roleContext);
            if (llmRes is not null)
                return await ProcessLlmStructuredResponseAsync(llmRes, $"Ollama ({ollamaModel})", user, canCreateProducts, matchedProducts, products);
        }

        // 3) Natural conversational fallback (zero-key local engine)
        return BuildConversationalFallback(query, history, matchedProducts, products, activeDiscounts, orderContext, roleContext, canAdminInsights, agentProfile, attachment);
    }

    public async Task<ProductCopyDraft> DraftProductCopyAsync(string name, string categoryName, string material, decimal price)
    {
        var cleanName = string.IsNullOrWhiteSpace(name) ? "Atelier Signature Piece" : name.Trim();
        var slug = Regex.Replace(cleanName.ToLowerInvariant(), @"[^a-z0-9\s-]", "");
        slug = Regex.Replace(slug, @"\s+", "-").Trim('-');
        if (string.IsNullOrEmpty(slug)) slug = $"piece-{Random.Shared.Next(100, 999)}";

        var prefix = string.IsNullOrWhiteSpace(categoryName)
            ? "GEN"
            : new string(categoryName.Where(char.IsLetter).Take(3).ToArray()).ToUpperInvariant();
        if (string.IsNullOrEmpty(prefix)) prefix = "GEN";
        var sku = $"AV-{prefix}-{Random.Shared.Next(100, 999)}";

        var geminiKey = await GetConfigValueAsync("AI:GeminiApiKey");
        if (!string.IsNullOrWhiteSpace(geminiKey))
        {
            var prompt = $"Write luxury minimalist copy for AtelierVerve product '{cleanName}' ({categoryName}, {material}, ${price:N2}). Return ONLY JSON: {{\"shortDescription\":\"...\",\"description\":\"...\"}}.";
            var raw = await CallGeminiSinglePromptAsync(geminiKey, prompt, null);
            if (!string.IsNullOrWhiteSpace(raw))
            {
                try
                {
                    var cleaned = CleanJsonBlock(raw);
                    using var doc = JsonDocument.Parse(cleaned);
                    var sd = doc.RootElement.GetProperty("shortDescription").GetString() ?? "";
                    var desc = doc.RootElement.GetProperty("description").GetString() ?? "";
                    if (!string.IsNullOrWhiteSpace(sd) && !string.IsNullOrWhiteSpace(desc))
                        return new ProductCopyDraft(sku, slug, sd, desc);
                }
                catch { }
            }
        }

        var mat = string.IsNullOrWhiteSpace(material) ? "natural European textiles" : material.Trim();
        var shortDesc = $"Tailored {cleanName.ToLowerInvariant()} crafted from {mat.ToLowerInvariant()} for clean everyday proportions.";
        if (shortDesc.Length > 240) shortDesc = shortDesc[..237] + "...";
        var fullDesc = $"Designed in the AtelierVerve studio, the {cleanName} pairs architectural lines with {mat}. Built for enduring drape, quiet versatility, and effortless layering across seasons.";

        return new ProductCopyDraft(sku, slug, shortDesc, fullDesc);
    }

    private async Task<AssistantReply?> TryExecuteDirectAutomationAsync(
        string query,
        List<AiTurnDto> history,
        ClaimsPrincipal user,
        bool canCreateProducts,
        bool canAdminInsights,
        AgentProfile? agent,
        List<Product> products,
        List<DiscountCode> discounts,
        AiUploadedAttachment? attachment)
    {
        var lower = query.ToLowerInvariant();

        // Automation 1: Upload photo & create/list product (for Admin/Approved Vendor)
        if ((attachment?.SavedPublicUrl is not null && (lower.Contains("list") || lower.Contains("create") || lower.Contains("add product") || lower.Contains("upload") || lower.Contains("publish") || string.IsNullOrWhiteSpace(query)))
            || (lower.Contains("create product") || lower.Contains("list product") || lower.Contains("add a new product")))
        {
            if (!canCreateProducts)
            {
                if (attachment?.SavedPublicUrl is not null)
                {
                    // Shopper uploaded an outfit photo -> match catalog styles!
                    var featured = products.Where(p => p.IsFeatured).Take(3).ToList();
                    return new AssistantReply(
                        $"Thanks for sharing \"{attachment.FileName}\"! Here are the closest AtelierVerve pieces in stock to pair with that look. (Connect a free Gemini Vision key in /Admin/AiSettings for visual garment matching.)",
                        true,
                        "Atelier-BuiltIn",
                        ToCards(featured));
                }
                return new AssistantReply(
                    "Only approved Vendors, Admins, or SuperAdmins can create or upload catalog products.",
                    true,
                    "Atelier-Guardrail",
                    new());
            }

            // Parse product details from natural text: e.g. "List this Silk Trench at $340, cost $160, sizes S,M,L, stock 12"
            var priceMatch = Regex.Match(query, @"(?:price|at|for|\$)\s*(\d+(?:\.\d{1,2})?)", RegexOptions.IgnoreCase);
            var costMatch = Regex.Match(query, @"cost\s*\$?\s*(\d+(?:\.\d{1,2})?)", RegexOptions.IgnoreCase);
            var stockMatch = Regex.Match(query, @"(?:stock|qty|quantity)\s*(\d+)", RegexOptions.IgnoreCase);
            var price = priceMatch.Success && decimal.TryParse(priceMatch.Groups[1].Value, out var pr) ? pr : 220m;
            var cost = costMatch.Success && decimal.TryParse(costMatch.Groups[1].Value, out var cs) ? cs : Math.Round(price * 0.50m, 2);
            var stock = stockMatch.Success && int.TryParse(stockMatch.Groups[1].Value, out var st) ? Math.Max(1, st) : 15;

            var name = ExtractProductNameFromCommand(query, attachment?.FileName);
            var cat = products.FirstOrDefault()?.Category ?? await _db.Categories.OrderBy(c => c.DisplayOrder).FirstAsync();
            foreach (var c in await _db.Categories.ToListAsync())
            {
                if (lower.Contains(c.Name.Split(' ')[0].ToLowerInvariant()))
                {
                    cat = c;
                    break;
                }
            }

            var draft = await DraftProductCopyAsync(name, cat.Name, "Italian Natural Blend", price);
            var uniqueSlug = await _db.Products.AnyAsync(p => p.Slug == draft.Slug) ? $"{draft.Slug}-{Random.Shared.Next(100, 999)}" : draft.Slug;

            var userId = user.FindFirstValue(ClaimTypes.NameIdentifier);
            var vendor = string.IsNullOrEmpty(userId) ? null : await _db.VendorProfiles.FirstOrDefaultAsync(v => v.UserId == userId && v.Status == VendorVerificationStatus.Approved);

            var newProd = new Product
            {
                Name = name,
                Slug = uniqueSlug,
                Sku = draft.Sku,
                CategoryId = cat.Id,
                VendorId = vendor?.Id,
                PlatformCommissionPercent = vendor?.CommissionRatePercent ?? 0m,
                Price = price,
                CostPrice = cost,
                StockQuantity = stock,
                AvailableSizes = "S,M,L,XL",
                Material = "100% Natural Atelier Blend",
                ColorName = "Sandstone",
                ColorHex = "#C8BFA8",
                ShortDescription = draft.ShortDescription,
                Description = draft.Description,
                ImageUrl = attachment?.SavedPublicUrl ?? "/images/products/placeholder.svg",
                IsActive = true
            };

            foreach (var sz in new[] { "S", "M", "L", "XL" })
            {
                newProd.Variants.Add(new ProductVariant { Size = sz, Sku = $"{draft.Sku}-{sz}", StockQuantity = Math.Max(1, stock / 4) });
            }
            newProd.SyncTotalStock();

            _db.Products.Add(newProd);
            await _db.SaveChangesAsync();
            await _audit.LogAsync(user, "AiCreateProduct", "Product", newProd.Sku, $"AI created {newProd.Name} (${newProd.Price:N2})");

            var analysis = _margins.AnalyzeProduct(newProd);
            return new AssistantReply(
                $"Done! I created and published \"{newProd.Name}\" (SKU {newProd.Sku}) at ${newProd.Price:N2} with {newProd.StockQuantity} units across S–XL. Safe Max Voucher: {analysis.MaxSafeVoucherPercent}%.",
                true,
                "Atelier-Automation",
                ToCards(new List<Product> { newProd }),
                null,
                "create_product");
        }

        // Automation 2: Add item to shopping bag via natural text ("add ... to my bag/cart")
        if ((lower.Contains("add ") || lower.Contains("put ")) && (lower.Contains("bag") || lower.Contains("cart")))
        {
            var matched = FindRelevantProducts(query, products);
            if (matched.Count == 0 && history.Count > 0)
            {
                // Check previous conversation turn for product context!
                var lastBot = string.Join(" ", history.TakeLast(3).Select(h => h.Text));
                matched = FindRelevantProducts(lastBot, products);
            }

            if (matched.Count > 0)
            {
                var target = matched[0];
                var size = ExtractRequestedSize(lower) ?? target.Variants.FirstOrDefault(v => v.StockQuantity > 0)?.Size ?? "M";
                var qtyMatch = Regex.Match(lower, @"\b(\d+)\b");
                var qty = qtyMatch.Success && int.TryParse(qtyMatch.Groups[1].Value, out var q) && q <= 20 ? q : 1;

                var addRes = await _cart.AddItemAsync(target.Id, size, qty);
                return new AssistantReply(
                    addRes.Ok
                        ? $"Added {qty}x {target.Name} (Size {size}) to your bag. Your subtotal is now ${addRes.Cart.Subtotal:N2}."
                        : addRes.Message,
                    true,
                    "Atelier-Automation",
                    ToCards(new List<Product> { target }),
                    addRes.Cart,
                    "add_to_cart");
            }
        }

        // Automation 3: Apply promo code naturally ("apply ATELIER10" / "use code FREESHIP")
        if ((lower.Contains("apply") || lower.Contains("use")) && (lower.Contains("code") || lower.Contains("promo") || discounts.Any(d => lower.Contains(d.Code.ToLowerInvariant()))))
        {
            var foundPromo = discounts.FirstOrDefault(d => lower.Contains(d.Code.ToLowerInvariant()));
            if (foundPromo is not null)
            {
                var res = await _cart.ApplyPromoCodeAsync(foundPromo.Code);
                return new AssistantReply(
                    $"{res.Message} Updated bag total: ${res.Cart.Total:N2}.",
                    true,
                    "Atelier-Automation",
                    new(),
                    res.Cart,
                    "apply_promo");
            }
        }

        // Automation 4: Sales Agent referral link & pitch automation
        if (agent is not null && (lower.Contains("pitch") || lower.Contains("referral") || lower.Contains("share link") || lower.Contains("whatsapp") || lower.Contains("commission")))
        {
            var matched = FindRelevantProducts(query, products);
            if (matched.Count == 0) matched = products.Where(p => p.IsFeatured).Take(2).ToList();
            var p = matched[0];
            var analysis = _margins.AnalyzeProduct(p);
            var safeComm = analysis.MaxSafeVoucherPercent >= agent.CommissionRatePercent
                ? Math.Round(p.Price * (agent.CommissionRatePercent / 100m), 2)
                : 0m;
            var link = $"/?ref={agent.AgentCode}";
            var prodLink = $"/Product/{p.Slug}?ref={agent.AgentCode}";
            return new AssistantReply(
                $"Here's your ready-to-share pitch for {p.Name} (${p.Price:N2}, your 5% commission: ${safeComm:N2}): \"Hi! Check out the {p.Name} in {p.Material} on AtelierVerve—available now with 3-milestone Safe Layaway: {prodLink}\" (General store link: {link}).",
                true,
                "Atelier-Agent-Automation",
                ToCards(matched),
                null,
                "generate_agent_pitch");
        }

        // Automation 5: Admin Restock via chat ("restock AV-OUT-001 to 30")
        if (canAdminInsights && await _permissions.HasPermissionAsync(user, AppPermissions.CatalogCreateEdit) && lower.Contains("restock"))
        {
            var skuMatch = Regex.Match(query, @"\bAV-[A-Z]{3}-\d{3}\b", RegexOptions.IgnoreCase);
            var numMatch = Regex.Match(query, @"(?:to|by|\+)\s*(\d+)");
            if (skuMatch.Success && numMatch.Success && int.TryParse(numMatch.Groups[1].Value, out var qty))
            {
                var sku = skuMatch.Value.ToUpperInvariant();
                var prod = await _db.Products.Include(p => p.Variants).FirstOrDefaultAsync(p => p.Sku == sku);
                if (prod is not null)
                {
                    var isAdd = lower.Contains(" by ") || query.Contains('+');
                    var targetTotal = isAdd ? prod.StockQuantity + qty : qty;
                    if (prod.Variants.Count > 0)
                    {
                        var per = targetTotal / prod.Variants.Count;
                        var rem = targetTotal % prod.Variants.Count;
                        for (var i = 0; i < prod.Variants.Count; i++)
                        {
                            prod.Variants[i].StockQuantity = per + (i < rem ? 1 : 0);
                            prod.Variants[i].Version++;
                        }
                        prod.SyncTotalStock();
                    }
                    else
                    {
                        prod.StockQuantity = targetTotal;
                    }
                    await _db.SaveChangesAsync();
                    await _audit.LogAsync(user, "AiRestockProduct", "Product", prod.Sku, $"Stock updated to {prod.StockQuantity}");
                    return new AssistantReply(
                        $"Restocked {prod.Name} ({prod.Sku}) — total inventory is now {prod.StockQuantity} units across sizes.",
                        true,
                        "Atelier-Admin-Automation",
                        ToCards(new List<Product> { prod }),
                        null,
                        "restock_product");
                }
            }
        }

        return null;
    }

    private async Task<AssistantReply> ProcessLlmStructuredResponseAsync(
        string rawText,
        string providerName,
        ClaimsPrincipal user,
        bool canCreateProducts,
        List<Product> matchedProducts,
        List<Product> allProducts)
    {
        var text = rawText.Trim();
        var inScope = !text.Contains("strictly scoped to AtelierVerve", StringComparison.OrdinalIgnoreCase)
            && !text.Contains("only help with AtelierVerve", StringComparison.OrdinalIgnoreCase);

        // If LLM returned JSON wrapper {"answer":"...", "action":...}, parse and execute!
        if (text.StartsWith("{") || text.StartsWith("```json", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                var clean = CleanJsonBlock(text);
                using var doc = JsonDocument.Parse(clean);
                var answer = doc.RootElement.TryGetProperty("answer", out var ansEl) ? ansEl.GetString() ?? text : text;
                CartSummaryDto? updatedCart = null;
                string? executed = null;

                if (doc.RootElement.TryGetProperty("action", out var actEl) && actEl.ValueKind == JsonValueKind.Object)
                {
                    var actType = actEl.TryGetProperty("type", out var tEl) ? tEl.GetString() : null;
                    if (actType == "add_to_cart" && actEl.TryGetProperty("productId", out var pidEl))
                    {
                        var pid = pidEl.GetInt32();
                        var sz = actEl.TryGetProperty("size", out var szEl) ? szEl.GetString() ?? "M" : "M";
                        var q = actEl.TryGetProperty("quantity", out var qEl) ? qEl.GetInt32() : 1;
                        var res = await _cart.AddItemAsync(pid, sz, q);
                        updatedCart = res.Cart;
                        executed = "add_to_cart";
                    }
                    else if (actType == "apply_promo" && actEl.TryGetProperty("code", out var codeEl))
                    {
                        var res = await _cart.ApplyPromoCodeAsync(codeEl.GetString() ?? "");
                        updatedCart = res.Cart;
                        executed = "apply_promo";
                    }
                }

                return new AssistantReply(answer, inScope, providerName, ToCards(matchedProducts), updatedCart, executed);
            }
            catch { /* Return as normal conversational text */ }
        }

        return new AssistantReply(text, inScope, providerName, ToCards(matchedProducts));
    }

    private AssistantReply BuildConversationalFallback(
        string query,
        List<AiTurnDto> history,
        List<Product> matched,
        List<Product> all,
        List<DiscountCode> discounts,
        string? orderContext,
        string? roleContext,
        bool canAdminInsights,
        AgentProfile? agent,
        AiUploadedAttachment? attachment)
    {
        var lower = query.ToLowerInvariant();

        if (attachment?.SavedPublicUrl is not null)
        {
            return new AssistantReply(
                $"I received \"{attachment.FileName}\" and saved it to {attachment.SavedPublicUrl}. Tell me how you'd like to use it—for example: \"List this Wool Trench at $320, cost $150, stock 12\".",
                true,
                "Atelier-BuiltIn",
                ToCards(matched.Take(2).ToList()));
        }

        if (!string.IsNullOrEmpty(orderContext))
            return new AssistantReply(orderContext, true, "Atelier-BuiltIn", new());

        if (lower is "hi" or "hello" or "hey" or "good morning" or "good afternoon" or "good evening" ||
            lower.Contains("how are you") || lower.Contains("who are you"))
        {
            var roleHint = canAdminInsights
                ? "I'm ready to help with your profit margins, low-stock restocks, product uploads, and store analytics."
                : agent is not null
                    ? $"Your agent code is {agent.AgentCode}. I can generate client referral pitches, check safe commissions, or help place client orders."
                    : "I can chat with you about any AtelierVerve piece, check size stock, apply promo codes, explain Safe Layaway, or add items straight to your bag.";
            return new AssistantReply(
                $"Hello! Doing great and ready to assist you on AtelierVerve. {roleHint}",
                true,
                "Atelier-BuiltIn",
                ToCards(all.Where(p => p.IsFeatured).Take(3).ToList()));
        }

        if (lower.Contains("thank") || lower.Contains("awesome") || lower.Contains("great"))
        {
            return new AssistantReply(
                "You're very welcome! Let me know if you want to check another size, apply a promo code like ATELIER10, or track an order.",
                true,
                "Atelier-BuiltIn",
                new());
        }

        if (canAdminInsights && (lower.Contains("low stock") || lower.Contains("revenue") || lower.Contains("sales") || lower.Contains("inventory") || lower.Contains("margin") || lower.Contains("profit") || lower.Contains("loss") || lower.Contains("voucher")))
        {
            return new AssistantReply($"Here is your live store & margin snapshot: {roleContext}", true, "Atelier-BuiltIn", ToCards(matched));
        }

        if (lower.Contains("layaway") || lower.Contains("installment") || lower.Contains("pay small"))
        {
            return new AssistantReply(
                "With 3-Milestone Safe Layaway, you pay 40% at checkout and fund the remaining balance in 2 milestones from /Account/Dashboard. As soon as your order reaches 100%, we dispatch it immediately—with zero interest or credit checks.",
                true,
                "Atelier-BuiltIn",
                new());
        }

        if (lower.Contains("shipping") || lower.Contains("delivery") || lower.Contains("return") || lower.Contains("refund"))
        {
            return new AssistantReply(
                "Orders over $250 ship free via express courier (otherwise $15 flat rate, or apply code FREESHIP in your bag). Unworn pieces qualify for 30-day returns or exchanges.",
                true,
                "Atelier-BuiltIn",
                new());
        }

        if (lower.Contains("promo") || lower.Contains("discount") || lower.Contains("coupon") || lower.Contains("code"))
        {
            var list = string.Join("; ", discounts.Select(d => $"{d.Code} ({d.Description})"));
            return new AssistantReply(
                discounts.Count == 0
                    ? "There are no active promo codes right now."
                    : $"Active promo codes you can apply right here (just say \"apply ATELIER10\"): {list}.",
                true,
                "Atelier-BuiltIn",
                new());
        }

        if (matched.Count > 0)
        {
            var summary = string.Join(" · ", matched.Select(p =>
            {
                var stockNote = p.Variants.Count > 0
                    ? string.Join(", ", p.Variants.Where(v => v.StockQuantity > 0).Select(v => $"{v.Size}:{v.StockQuantity}"))
                    : $"{p.StockQuantity} left";
                return $"{p.Name} (${p.Price:N2} — {stockNote})";
            }));
            return new AssistantReply(
                $"Here's what we have in stock for you: {summary}. You can click Add below or say \"add {matched[0].Name} in size M to my bag\".",
                true,
                "Atelier-BuiltIn",
                ToCards(matched));
        }

        return new AssistantReply(
            "I'm your AtelierVerve store assistant. I can answer naturally when you connect a free Gemini or Groq key in /Admin/AiSettings, or right now I can find products, add items to your bag, apply promo codes, track orders (e.g. AV-2026-1001), generate agent pitches, or create/restock products.",
            true,
            "Atelier-BuiltIn",
            new());
    }

    private async Task<string?> TryCallGeminiAgentAsync(
        string apiKey,
        string userMessage,
        List<AiTurnDto> history,
        List<Product> matched,
        List<Product> all,
        List<DiscountCode> discounts,
        string? orderContext,
        string? roleContext,
        AiUploadedAttachment? attachment)
    {
        var catalogContext = string.Join("\n", (matched.Count > 0 ? matched : all.Take(10)).Select(p =>
            $"- Id={p.Id}, Name={p.Name}, SKU={p.Sku}, Price=${p.Price:N2}, Material={p.Material}, Sizes=[{string.Join(",", p.Variants.Select(v => $"{v.Size}:{v.StockQuantity}"))}]"));
        var promoContext = string.Join(", ", discounts.Select(d => $"{d.Code}: {d.Description}"));

        var sysPrompt = $$$"""
            You are Atelier AI, the friendly, natural-speaking assistant inside the AtelierVerve e-commerce platform.
            STRICT SCOPE: You ONLY assist with tasks relevant to the AtelierVerve website (products, sizing, outfit pairing, shopping bag, promos, layaway, orders, sales agent referrals/commissions, vendor catalog & margin management). If asked anything unrelated to this site, politely decline in 1 sentence.
            Speak warmly and naturally like a real human concierge/copilot. Keep answers clear and concise.
            If the user explicitly asks to add an item to their cart or apply a promo code, you may return JSON:
            {"answer":"your friendly reply","action":{"type":"add_to_cart","productId":1,"size":"M","quantity":1}}
            or {"answer":"your friendly reply","action":{"type":"apply_promo","code":"ATELIER10"}}. Otherwise reply in plain conversational text.

            LIVE STORE CONTEXT:
            Promos: {{{promoContext}}}
            {{{(orderContext is not null ? $"Order: {orderContext}" : "")}}}
            {{{(roleContext is not null ? roleContext : "")}}}
            Catalog:
            {{{catalogContext}}}
            """;

        var contents = new List<object>();
        foreach (var turn in history.TakeLast(8))
        {
            contents.Add(new
            {
                role = turn.Role == "user" ? "user" : "model",
                parts = new object[] { new { text = turn.Text } }
            });
        }

        var currentParts = new List<object> { new { text = $"{sysPrompt}\n\nUSER: {userMessage}" } };
        if (attachment is not null && attachment.Bytes.Length > 0 && attachment.ContentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
        {
            currentParts.Add(new
            {
                inline_data = new
                {
                    mime_type = attachment.ContentType,
                    data = Convert.ToBase64String(attachment.Bytes)
                }
            });
        }
        contents.Add(new { role = "user", parts = currentParts });

        try
        {
            var model = await GetConfigValueAsync("AI:GeminiModel") ?? "gemini-2.5-flash";
            var client = _httpFactory.CreateClient();
            var url = $"https://generativelanguage.googleapis.com/v1beta/models/{model}:generateContent?key={apiKey}";
            var payload = new { contents, generationConfig = new { temperature = 0.5, maxOutputTokens = 450 } };
            var resp = await client.PostAsync(url, new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json"));
            if (!resp.IsSuccessStatusCode) return null;
            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
            return doc.RootElement.GetProperty("candidates")[0].GetProperty("content").GetProperty("parts")[0].GetProperty("text").GetString();
        }
        catch { return null; }
    }

    private async Task<string?> TryCallOpenAiCompatibleAsync(
        string endpoint,
        string apiKey,
        string model,
        string userMessage,
        List<AiTurnDto> history,
        List<Product> matched,
        List<Product> all,
        List<DiscountCode> discounts,
        string? orderContext,
        string? roleContext)
    {
        try
        {
            var catalogContext = string.Join("\n", (matched.Count > 0 ? matched : all.Take(10)).Select(p =>
                $"- Id={p.Id}, {p.Name} (${p.Price:N2}, {p.Material}, Sizes={string.Join(",", p.Variants.Select(v => $"{v.Size}:{v.StockQuantity}"))})"));
            var sys = $"You are Atelier AI on AtelierVerve. Speak warmly and naturally like a human assistant. ONLY answer questions or assist with tasks relevant to AtelierVerve store, shopping, orders, sales agents, or admin operations; politely refuse unrelated topics. Live promos: {string.Join(", ", discounts.Select(d => d.Code))}. {orderContext} {roleContext}\nCatalog:\n{catalogContext}";

            var messages = new List<object> { new { role = "system", content = sys } };
            foreach (var h in history.TakeLast(8))
                messages.Add(new { role = h.Role == "user" ? "user" : "assistant", content = h.Text });
            messages.Add(new { role = "user", content = userMessage });

            var client = _httpFactory.CreateClient();
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
            var payload = new { model, messages, temperature = 0.5, max_tokens = 450 };
            var resp = await client.PostAsync(endpoint, new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json"));
            if (!resp.IsSuccessStatusCode) return null;
            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
            return doc.RootElement.GetProperty("choices")[0].GetProperty("message").GetProperty("content").GetString();
        }
        catch { return null; }
    }

    private async Task<string?> TryCallOllamaChatAsync(
        string baseUrl,
        string model,
        string userMessage,
        List<AiTurnDto> history,
        List<Product> matched,
        List<Product> all,
        List<DiscountCode> discounts,
        string? orderContext,
        string? roleContext)
    {
        try
        {
            var catalogContext = string.Join("; ", (matched.Count > 0 ? matched : all.Take(8)).Select(p => $"{p.Name} ${p.Price:N2}"));
            var messages = new List<object>
            {
                new { role = "system", content = $"You are Atelier AI on AtelierVerve. Speak naturally like a human. Only answer AtelierVerve website tasks. Catalog: {catalogContext}. Promos: {string.Join(",", discounts.Select(d => d.Code))}. {orderContext} {roleContext}" }
            };
            foreach (var h in history.TakeLast(6))
                messages.Add(new { role = h.Role == "user" ? "user" : "assistant", content = h.Text });
            messages.Add(new { role = "user", content = userMessage });

            var client = _httpFactory.CreateClient();
            var payload = new { model, messages, stream = false };
            var resp = await client.PostAsync($"{baseUrl.TrimEnd('/')}/api/chat", new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json"));
            if (!resp.IsSuccessStatusCode) return null;
            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
            return doc.RootElement.GetProperty("message").GetProperty("content").GetString();
        }
        catch { return null; }
    }

    private async Task<string?> CallGeminiSinglePromptAsync(string apiKey, string prompt, AiUploadedAttachment? attachment)
    {
        try
        {
            var model = await GetConfigValueAsync("AI:GeminiModel") ?? "gemini-2.5-flash";
            var client = _httpFactory.CreateClient();
            var url = $"https://generativelanguage.googleapis.com/v1beta/models/{model}:generateContent?key={apiKey}";
            var parts = new List<object> { new { text = prompt } };
            if (attachment is not null && attachment.Bytes.Length > 0 && attachment.ContentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
            {
                parts.Add(new { inline_data = new { mime_type = attachment.ContentType, data = Convert.ToBase64String(attachment.Bytes) } });
            }
            var payload = new { contents = new[] { new { parts } }, generationConfig = new { temperature = 0.3, maxOutputTokens = 320 } };
            var resp = await client.PostAsync(url, new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json"));
            if (!resp.IsSuccessStatusCode) return null;
            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
            return doc.RootElement.GetProperty("candidates")[0].GetProperty("content").GetProperty("parts")[0].GetProperty("text").GetString();
        }
        catch { return null; }
    }

    private async Task<bool> CanUserCreateProductAsync(ClaimsPrincipal user)
    {
        if (user.Identity?.IsAuthenticated != true) return false;
        if (await _permissions.HasPermissionAsync(user, AppPermissions.CatalogCreateEdit)) return true;
        var uid = user.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!string.IsNullOrEmpty(uid) && user.IsInRole("Vendor"))
        {
            return await _db.VendorProfiles.AnyAsync(v => v.UserId == uid && v.Status == VendorVerificationStatus.Approved);
        }
        return false;
    }

    private static string ExtractProductNameFromCommand(string query, string? fileName)
    {
        var quoted = Regex.Match(query, "\"([^\"]+)\"");
        if (quoted.Success) return quoted.Groups[1].Value.Trim();

        var m = Regex.Match(query, @"(?:list|create|add)\s+(?:this\s+|a\s+new\s+|product\s+)?([a-zA-Z0-9\s-]{3,45}?)(?:\s+(?:at|for|price|cost|stock|sizes|\$)|$)", RegexOptions.IgnoreCase);
        if (m.Success && !string.IsNullOrWhiteSpace(m.Groups[1].Value))
            return System.Globalization.CultureInfo.CurrentCulture.TextInfo.ToTitleCase(m.Groups[1].Value.Trim().ToLowerInvariant());

        if (!string.IsNullOrWhiteSpace(fileName))
        {
            var baseName = Path.GetFileNameWithoutExtension(fileName).Replace('-', ' ').Replace('_', ' ');
            if (baseName.Length >= 3)
                return System.Globalization.CultureInfo.CurrentCulture.TextInfo.ToTitleCase(baseName.ToLowerInvariant());
        }

        return "Atelier Studio Release";
    }

    private static string? ExtractRequestedSize(string lower)
    {
        foreach (var sz in new[] { "xs", "xl", "s", "m", "l", "38", "39", "40", "41", "42", "43", "44" })
        {
            if (Regex.IsMatch(lower, $@"\bsize\s+{sz}\b") || Regex.IsMatch(lower, $@"\bin\s+{sz}\b"))
                return sz.ToUpperInvariant();
        }
        return null;
    }

    private static string CleanJsonBlock(string raw)
    {
        var t = raw.Trim();
        if (t.StartsWith("```"))
        {
            var firstNl = t.IndexOf('\n');
            if (firstNl > 0) t = t[(firstNl + 1)..];
            if (t.EndsWith("```")) t = t[..^3];
        }
        return t.Trim();
    }

    private static bool IsClearlyOffTopic(string query)
    {
        var lower = query.ToLowerInvariant();
        return OffTopicSignals.Any(s => lower.Contains(s)) && !StoreDomainSignals.Any(d => lower.Contains(d));
    }

    private static List<Product> FindRelevantProducts(string query, List<Product> all)
    {
        var lower = query.ToLowerInvariant();
        decimal? maxPrice = null;
        var priceMatch = Regex.Match(lower, @"(?:under|below|less than|<)\s*\$?\s*(\d+)");
        if (priceMatch.Success && decimal.TryParse(priceMatch.Groups[1].Value, out var mp))
            maxPrice = mp;

        var requestedSize = ExtractRequestedSize(lower);
        var tokens = Regex.Split(lower, @"[^a-z0-9]+")
            .Where(t => t.Length >= 3 && t is not ("the" or "and" or "for" or "with" or "have" or "you" or "are" or "can" or "under" or "size" or "what" or "show" or "add" or "bag" or "cart"))
            .ToList();

        var scored = all
            .Where(p => !maxPrice.HasValue || p.Price <= maxPrice.Value)
            .Where(p => requestedSize is null || p.GetStockForSize(requestedSize) > 0)
            .Select(p =>
            {
                var hay = $"{p.Name} {p.ShortDescription} {p.Material} {p.ColorName} {p.Category?.Name} {p.Sku}".ToLowerInvariant();
                var score = tokens.Count(t => hay.Contains(t));
                return new { Product = p, Score = score };
            })
            .Where(x => x.Score > 0 || maxPrice.HasValue || requestedSize is not null)
            .OrderByDescending(x => x.Score)
            .ThenByDescending(x => x.Product.IsFeatured)
            .Take(4)
            .Select(x => x.Product)
            .ToList();

        if (scored.Count == 0 && (lower.Contains("recommend") || lower.Contains("best") || lower.Contains("featured") || lower.Contains("popular")))
            scored = all.Where(p => p.IsFeatured).Take(4).ToList();

        return scored;
    }

    private async Task<string?> TryBuildOrderContextAsync(string query, ClaimsPrincipal user, bool canViewAllOrders)
    {
        var match = Regex.Match(query, @"\bAV-\d{4}-\d{4}\b", RegexOptions.IgnoreCase);
        if (!match.Success) return null;

        var orderNum = match.Value.ToUpperInvariant();
        var order = await _db.Orders.Include(o => o.Items).FirstOrDefaultAsync(o => o.OrderNumber == orderNum);
        if (order is null) return $"Order {orderNum} was not found.";

        var userId = user.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!canViewAllOrders && (string.IsNullOrEmpty(userId) || order.UserId != userId))
        {
            return $"For privacy, please sign in with the account that placed {orderNum} or check it in /Orders/Track with your email.";
        }

        var tracking = string.IsNullOrWhiteSpace(order.TrackingNumber) ? "Pending dispatch" : $"{order.CarrierName}: {order.TrackingNumber}";
        return $"Order {order.OrderNumber} is currently '{order.Status}' (Payment: {order.PaymentStatus}, Total: ${order.TotalAmount:N2}, Tracking: {tracking}).";
    }

    private static List<AssistantProductCard> ToCards(List<Product> products) =>
        products.Select(p =>
        {
            var firstInStock = p.Variants.FirstOrDefault(v => v.StockQuantity > 0)?.Size
                ?? p.GetSizeList().FirstOrDefault()
                ?? "One Size";
            return new AssistantProductCard(
                p.Id,
                p.Name,
                p.Slug,
                p.Price,
                p.ImageUrl,
                p.Category?.Name ?? string.Empty,
                firstInStock,
                p.StockQuantity
            );
        }).ToList();
}
