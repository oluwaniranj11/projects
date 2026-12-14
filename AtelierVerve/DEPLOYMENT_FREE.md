# Zero-Cost Production & GitHub Student Pack Deployment Guide

AtelierVerve is engineered to run at **$0/month** locally and scale smoothly on free cloud & GitHub Student Pack tiers without code changes.

## 1. Free Website-Scoped AI Agent
Right now the AI Concierge & Admin Copilot works out-of-the-box at **$0** using the built-in grounded store engine (`Atelier-Local-Engine`). To upgrade to an LLM for $0:
- **Option A — Google AI Studio (Free Tier, no card required):**
  1. Get a free API key at https://aistudio.google.com/apikey
  2. Set `AI:GeminiApiKey` in `appsettings.Development.json` (or environment variable `AI__GeminiApiKey`).
- **Option B — Local Ollama ($0 forever, private):**
  1. Install Ollama and pull a small model (`ollama pull llama3.2`).
  2. Set `AI:OllamaUrl = "http://localhost:11434"` and `AI:OllamaModel = "llama3.2"`.

## 2. Free Cloud Database (PostgreSQL)
When online and ready to move from local SQLite (`atelier.db`) to a free managed PostgreSQL instance (e.g., **Neon.tech** or **Supabase** free tier):
1. Run `dotnet add package Npgsql.EntityFrameworkCore.PostgreSQL --version 10.0.0`.
2. Switch `UseSqlite(...)` to `UseNpgsql(...)` in `Program.cs` and set `ConnectionStrings:DefaultConnection`:
```json
"ConnectionStrings": { "DefaultConnection": "Host=...;Database=...;Username=...;Password=...;SSL Mode=Require" }
```

## 3. Free Hosting + Your Unclaimed GitHub Student Pack Domain
- **App Hosting ($0):**
  - **Azure for Students** ($100 free credit, no card via GitHub Student Pack) → Azure App Service / Container Apps, OR
  - **Koyeb / Render / Fly.io** free tier with `/health` configured as the health-check path.
- **Custom Domain + Free SSL ($0):**
  1. Claim a free `.me` (Namecheap), `.tech`, or `.live` (Name.com) domain from your **GitHub Student Developer Pack**.
  2. Point your domain nameservers to **Cloudflare (Free plan)** for free SSL, CDN caching, DDoS protection, and DNS routing to your host.
- **Transactional Emails ($0):**
  - Every order & shipping email is recorded in `/Admin/AuditLog` (Email Outbox) locally.
  - For real inbox delivery at $0, configure **Brevo** (300 free emails/day) or a **Gmail App Password** in `Email:SmtpHost`, `Email:SmtpUser`, `Email:SmtpPass`.
- **Payments ($0 upfront — pay-as-you-sell only):**
  - Enable **Stripe Test/Live** (`Payments:Stripe:SecretKey` + `Payments:Stripe:WebhookSecret`, webhook URL `/api/webhooks/stripe`) or **Paystack** (`Payments:Paystack:SecretKey`, webhook URL `/api/webhooks/paystack`).
