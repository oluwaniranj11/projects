# AtelierVerve Marketplace — System Architecture

## 1. High-Level Stack ($0 Local / Free Cloud Ready)
- **Runtime & Web Framework:** ASP.NET Core 10 Razor Pages + Minimal JSON APIs (`Program.cs`).
- **Persistence:** Entity Framework Core 10 + SQLite (`atelier.db` anchored to `ContentRootPath`) with idempotent schema upgrades in `DbInitializer.cs` and clean migration readiness for PostgreSQL (`Neon.tech` / `Supabase` free tier).
- **Authentication & Authorization:** ASP.NET Core Identity with Role-Based + Granular Permission Matrix (`RolePermissions` table + `PermissionService`), account lockout protection, and TOTP Authenticator 2FA.
- **AI Layer:** `AiAssistantService` + `MarginIntelligenceService`:
  - Financial calculations (max safe discount, margin leakage, quality-adjusted recommendations) execute **deterministically in C#**—never delegated to an LLM.
  - Natural-language Concierge & Admin/Vendor Copilot uses strict website-only guardrails (`Atelier-Guardrail`) with a free zero-key grounded engine default and optional **Google Gemini Free Tier** or **local Ollama** integration.
- **Payments & Messaging:**
  - `PaymentService` supports Sandbox `DemoCard`, Stripe Checkout + signed HMAC-SHA256 webhooks, and Paystack + signed HMAC-SHA512 webhooks.
  - `EmailService` writes all transactional emails to `EmailOutbox` (free local inbox preview in `/Admin/AuditLog`) with optional free SMTP (`Brevo` / Gmail).

---

## 2. Domain Model & Data Architecture

```
AspNetUsers (ApplicationUser)
 ├── 1:1 ──> VendorProfile (KYB docs, Status, Bank info, CommissionRate)
 ├── 1:N ──> Order
 │            ├── 1:N ──> OrderItem
 │            ├── 1:N ──> VendorOrder (EscrowStatus, Commission, NetVendorPayout)
 │            ├── 1:1 ──> InstallmentPlan ──> 1:N InstallmentPayment
 │            └── 1:N ──> MarginLedgerEntry (Gross, PromoLoss, ShipLoss, NetProfit)
 ├── 1:N ──> WishlistItem
 └── 1:N ──> ProductFeedback (Rating, DefectFlag, Comment)

Category ── 1:N ──> Product (VendorId?, CostPrice, Fees, TargetMinMargin%, MOQ)
                     ├── 1:N ──> ProductVariant (Size, Sku, StockQuantity, Version)
                     ├── 1:N ──> ProductBulkTier (MinQty, UnitPrice)
                     ├── 1:N ──> ProductImage
                     └── 1:N ──> StockAlert

DiscountCode (Code, Type, Value, MinOrderAmount, VendorId?, MaxAllowedOverride)
RolePermission (RoleName, PermissionKey, IsGranted)
AdminAuditLog (ActorEmail, Action, EntityType, EntityId, Details)
EmailOutbox (ToEmail, Subject, HtmlBody, Status)
```

---

## 3. Security & Multi-Tenant Isolation Boundaries

| Boundary | Enforcement Mechanism |
|---|---|
| **SuperAdmin / Admin / Manager RBAC** | `RequireAdmin` folder policy + granular per-action checks via `PermissionService` (`Users.Manage`, `Roles.ManagePermissions`, `Vendors.Approve`, `Margins.View`, etc.). |
| **Vendor Tenant Isolation** | `RequireVendor` policy + strict server-side `VendorId == currentVendorId` filtering on every `/Vendor/*` query and mutation; vendors cannot view or modify other vendors' SKUs, costs, or sub-orders. |
| **KYB Document Privacy** | Vendor registration documents are stored in `PrivateKybDocs/` **outside `wwwroot/`**, never directly downloadable via static file middleware; served only through an authorized `/Admin/Vendors?handler=DownloadDoc` endpoint. |
| **Account Hardening** | Identity lockout (`5` failed attempts → `15 min` lockout), stronger password rules (`>= 8` chars, upper, lower, digit), and TOTP 2FA enrollment (`/Account/Security`) for staff & vendor accounts. |
| **API Abuse & Payment Integrity** | `AddRateLimiter` on `/api/assistant/chat`; HMAC webhook signature verification on `/api/webhooks/stripe` and `/api/webhooks/paystack`; transactional variant stock decrement with `[ConcurrencyCheck]` on `ProductVariant.Version`. |

---

## 4. Profit, Promo & Quality Intelligence Engine (`MarginIntelligenceService`)

For each product with selling price $P$, unit cost $C = \text{CostPrice} + \text{PackagingCost}$, fee rate $f = (\text{PaymentFeePercent} + \text{PlatformCommissionPercent}) / 100$, and target minimum margin $m_{\text{target}} = \text{TargetMinMarginPercent} / 100$:

- **Safe Maximum Voucher % ($d_{\max}$):**
  $$d_{\max} = \max\left(0,\; 1 - \frac{C}{P \cdot (1 - f - m_{\text{target}})}\right)$$
- **Break-Even Discount Ceiling ($d_{\text{breakeven}}$):**
  $$d_{\text{breakeven}} = \max\left(0,\; 1 - \frac{C}{P \cdot (1 - f)}\right)$$
- **Quality & Return Gate:**
  - Tracks `ReturnRate = ReturnCount / max(1, UnitsSold)` and `AverageRating`.
  - If `ReturnRate >= 5%` or `AverageRating < 3.5` (with feedback logged), the product enters **`HoldQualityAudit`**: discounting is flagged/discouraged so promos don't amplify return losses.
  - Otherwise, if $d_{\max} \le 5\%$, the engine advises **`MinSpendOrBundle`** instead of flat percentage vouchers.
  - Healthy items with $d_{\max} > 5\%$ get an exact **`RecommendedMaxVoucherPercent`** safely below $d_{\max}$.

---

## 5. Role-Focused Dashboards

1. **Consumer Dashboard (`/Account/Dashboard`)**: Installment layaway progress + next payment button, visual 4-step order tracker, 1-click saved address, wishlist, and verified buyer quality feedback.
2. **Vendor / Agent Portal (`/Vendor`)**: KYB verification status banner, Escrow vs. Available Payout balance, product manager with live **Safe Max Voucher %** indicator & B2B bulk tiers, and vendor-scoped order fulfillment.
3. **Admin / SuperAdmin Studio (`/Admin`)**: KPI overview, `/Admin/Margins` (Profit & Loss Radar), `/Admin/Vendors` (KYB approval & escrow release), `/Admin/Discounts` (margin-checked promo creation), `/Admin/Products`, `/Admin/Users` (RBAC matrix), and `/Admin/AuditLog`.
