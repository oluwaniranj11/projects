# AFTERGLOW — Adaptive Year-in-Review Studio

A TypeScript + Next.js seasonal recap studio that turns WhatsApp, Instagram, Facebook, and everyday text threads alongside photos and short video clips into:
1. **An Adaptive Interactive Web Story** blending **Scrapbook**, **Bold Kinetic**, and **Cinema** aesthetics per chapter based on analyzed sentiment and media mood.
2. **A Downloadable 9:16 Edited Video Reel** (`.mp4` / `.webm`) + **Archive Receipt Poster (`.png`)** rendered with mood-matched visual effects, Ken Burns motion, beat-cut video clips, and a synthesized Web Audio score.

## Security & Tier Guardrails
- **Strict TypeScript + Zod Validation** on API payloads (`/api/analyze`).
- **Magic-Byte File Signature Verification** + XSS-safe text sanitization (`src/lib/security.ts`).
- **CSP & Security Headers** configured in `next.config.ts`.
- **Free Tier Enforcement:** Videos capped at **2:00 max** and **50 MB max** (with instant auto-trim or Season Pass Pro toggle).

## Run Locally
```bash
npm run dev
```
Optional: set `GEMINI_API_KEY` in `.env.local` to enable Gemini-enriched narrative summaries (falls back cleanly to deterministic analysis when unset).
