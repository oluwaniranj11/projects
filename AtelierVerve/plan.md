# AtelierVerve Marketplace — Execution Plan

## Vision
Evolve **AtelierVerve** from a single-brand ASP.NET Core 10 e-commerce storefront into a verified, profit-protected **Multi-Vendor Marketplace + B2B Wholesale + Safe Layaway** platform combining:
- **Alibaba-style B2B capabilities:** Verified suppliers/industries, Minimum Order Quantities (MOQ), and tiered bulk pricing.
- **CDcare-style consumer affordability:** Safe pre-shipment installment/layaway plans (item ships once 100% funded—zero uncollateralized credit-default risk).
- **Profit, Promo & Quality Intelligence Agent:** Deterministic financial guardrails + AI guidance that tracks losses from micro-decisions, calculates the maximum advisable voucher percentage per product, and balances promos against net profit and product quality.
- **Role-specific UX Dashboards:** Consumer Dashboard, Vendor/Agent Portal, and Admin/SuperAdmin Governance Studio—all running at **$0/month** locally and ready for free cloud tiers / GitHub Student Pack.

---

## Phased Rollout

### Phase 0 — Documentation & Baseline (Completed First)
- Document implementation roadmap in `plan.md` and system blueprint in `architecture.md`.

### Phase 1 — Profit, Promo & Quality Intelligence Agent + Micro-Decision Ledger
**Goal:** Eliminate silent margin erosion from stacked promos, shipping subsidies, and faulty/high-return items before opening to external vendors.
- **Product Unit Economics & Quality Metrics (`Product.cs`):**
  - Add `CostPrice`, `PackagingCost`, `PaymentFeePercent`, `PlatformCommissionPercent`, `TargetMinMarginPercent`, `AverageRating`, `UnitsSold`, `ReturnCount`, `DefectCount`.
- **Micro-Decision Loss Ledger (`MarginLedgerEntry`):**
  - Record per-order-line `GrossRevenue`, `PromoDiscountLoss`, `ShippingSubsidyLoss`, `GatewayAndPlatformFees`, `TotalUnitCost`, `NetProfit`, and `IsLossOrBelowTarget`.
- **Deterministic `MarginIntelligenceService`:**
  - Computes safe max voucher percentage:
    `d_max = 1 - C / (P * (1 - f - m_target))`
  - Computes break-even discount ceiling (`m = 0`), return rate, quality-adjusted promo advice (`SafeToPromo`, `HoldQualityAudit`, `ThinMarginUseMinSpend`), and storewide micro-decision losses.
- **UI & Guardrails:**
  - `/Admin/Margins` (Profit & Loss Radar dashboard: micro-decision leaks, per-SKU safe max discount %, quality-vs-promo advisor, and customer feedback/return logging).
  - Update `/Admin/ProductForm` with cost & target margin fields + live safe-voucher preview.
  - Enforce margin safety checks in `/Admin/Discounts` (warns/blocks unsafe vouchers unless overridden by `SuperAdmin`).
  - Upgrade `AiAssistantService` so Admin Copilot queries live margin/leakage data directly.

### Phase 2 — Vendor / Agent Onboarding, Strict KYB Security & Escrow Portal
**Goal:** Allow external vendors, industries, and agents to register, undergo strict KYB verification, manage only their own products/orders, and earn via delivery-gated escrow.
- **Roles & Security Hardening:**
  - Add `"Vendor"` role to `AppPermissions` and `DbInitializer` with tenant-isolated vendor permissions.
  - Harden Identity lockout (`MaxFailedAccessAttempts = 5`, `DefaultLockoutTimeSpan = 15m`), stronger password policy for new accounts, and built-in TOTP 2FA setup page (`/Account/Security`) mandatory/strongly enforced for `SuperAdmin`, `Admin`, and `Vendor` roles.
- **Vendor / Industry KYB Model (`VendorProfile`):**
  - Business/Industry Legal Name, Vendor Type (`RetailVendor`, `Manufacturer`, `Distributor`, `FieldAgent`), Business Registration Number (CAC/EIN/VAT), Contact Phone, Warehouse City/Country, Payout Bank Name & Account, Private KYB Document Path (stored outside `wwwroot/` in `PrivateKybDocs/`), and `VendorVerificationStatus` (`PendingReview`, `Approved`, `Rejected`, `Suspended`).
- **Tenant Isolation & Escrow Ledger (`VendorOrder`, `VendorPayout`):**
  - Link `Product.VendorId` (nullable for house-brand items, set for vendor items).
  - Split checkout orders into per-vendor `VendorOrder` fulfillment records calculating `GrossAmount`, `PlatformCommission`, `NetVendorEarnings`, and `EscrowStatus` (`HeldInEscrow`, `Released`, `Disputed`).
- **Portals & Approval Queue:**
  - `/Vendor/Register` — strict KYB onboarding form with private document upload.
  - `/Vendor` — clean Vendor Dashboard (Pending Escrow vs. Released Earnings, Safe Max Discount % per SKU, their own products & sub-orders only).
  - `/Admin/Vendors` — Admin/SuperAdmin KYB Review Queue (inspect uploaded verification metadata, Approve / Suspend / Reject, release escrow payouts after delivery).

### Phase 3 — B2B Wholesale Tiers, Safe Layaway Installments & Consumer Dashboard
**Goal:** Bring Alibaba-style bulk buying and CDcare-style installment affordability together with a crystal-clear Consumer Dashboard and global feedback loop.
- **B2B Wholesale Tiers (`ProductBulkTier`):**
  - Per-product `MinOrderQuantity` + tiered quantity pricing (e.g., `1–9 units: $100`, `10–49 units: $85`, `50+ units: $72`) automatically applied in `CartService` and displayed on `/Product/{slug}` & `/Vendor/Products`.
- **Safe Pre-Shipment Installments / Layaway (`InstallmentPlan`, `InstallmentPayment`):**
  - Customers can split eligible orders into 2–4 scheduled payments (e.g., 30% deposit + remaining milestones) with zero credit-default risk (order transitions to `ReadyToShip` once 100% funded).
  - Customers can make next milestone payments directly from `/Account/Dashboard` or `/Orders/Track`.
- **Consumer Experience & Global Feedback (`ProductFeedback`):**
  - `/Account/Dashboard` — unified Consumer Hub: active installment plans, visual order timelines, saved wishlist, 1-click saved address, and feedback/rating submission on delivered items (feeding directly into Phase 1's Quality & Return Risk signals!).
  - Verified buyer review & defect reporting form on `/Product/{slug}` and `/Account/Dashboard`.

### Verification Gates
After every phase:
1. Safely upgrade existing `atelier.db` schema via idempotent SQLite checks in `DbInitializer.cs`.
2. Build cleanly (`dotnet build`) with 0 errors.
3. Run live HTTP & DB integration verification across all new routes, security isolation boundaries, and financial math.
