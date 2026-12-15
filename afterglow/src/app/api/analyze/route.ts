import { NextResponse } from "next/server";
import { z } from "zod";
import { sanitizeText } from "@/lib/security";

const AnalyzeRequestSchema = z.object({
  year: z.number().int().min(2000).max(2035).default(2026),
  dominantMood: z.enum(["scrapbook", "kinetic", "cinema"]),
  overallBlend: z.object({
    scrapbook: z.number().min(0).max(100),
    kinetic: z.number().min(0).max(100),
    cinema: z.number().min(0).max(100),
  }),
  peakMonth: z.string().max(32),
  peakHourLabel: z.string().max(32),
  totalMessages: z.number().int().min(0).max(500_000),
  totalMedia: z.number().int().min(0).max(1000),
  topWords: z.array(z.string().max(40)).max(8),
  userNote: z.string().max(400).optional(),
});

export async function POST(request: Request) {
  try {
    const contentLength = Number(request.headers.get("content-length") || "0");
    if (contentLength > 32_768) {
      return NextResponse.json(
        { error: "Payload too large." },
        { status: 413 }
      );
    }

    const body = await request.json();
    const parsed = AnalyzeRequestSchema.safeParse(body);
    if (!parsed.success) {
      return NextResponse.json(
        { error: "Invalid analysis payload.", details: parsed.error.flatten() },
        { status: 400 }
      );
    }

    const data = parsed.data;
    const cleanWords = data.topWords.map((w) => sanitizeText(w, 40)).filter(Boolean);
    const cleanNote = data.userNote ? sanitizeText(data.userNote, 300) : "";

    // Optional Gemini API server-side narrative enrichment when GEMINI_API_KEY is configured
    const apiKey = process.env.GEMINI_API_KEY;
    if (apiKey) {
      try {
        const prompt = `Write a concise, mature, poetic 2-sentence summary for a ${data.year} personal year recap. Mood blend: ${data.overallBlend.scrapbook}% Scrapbook, ${data.overallBlend.kinetic}% Bold Kinetic, ${data.overallBlend.cinema}% Cinema. Peak month: ${data.peakMonth} around ${data.peakHourLabel}. Recurring words: ${cleanWords.join(", ") || "memories"}. User reflection: ${cleanNote || "none"}. Do not use clichés or exclamation marks.`;
        const res = await fetch(
          `https://generativelanguage.googleapis.com/v1beta/models/gemini-2.5-flash:generateContent?key=${encodeURIComponent(apiKey)}`,
          {
            method: "POST",
            headers: { "Content-Type": "application/json" },
            body: JSON.stringify({
              contents: [{ parts: [{ text: prompt }] }],
              generationConfig: { maxOutputTokens: 120, temperature: 0.7 },
            }),
          }
        );
        if (res.ok) {
          const json = (await res.json()) as {
            candidates?: Array<{
              content?: { parts?: Array<{ text?: string }> };
            }>;
          };
          const aiText = json.candidates?.[0]?.content?.parts?.[0]?.text;
          if (aiText) {
            return NextResponse.json({
              enrichedBy: "gemini",
              archetypeSummary: sanitizeText(aiText, 360),
            });
          }
        }
      } catch {
        // Fall through gracefully to deterministic narrative
      }
    }

    return NextResponse.json({
      enrichedBy: "deterministic",
      archetypeSummary:
        data.dominantMood === "kinetic"
          ? `Defined by ${data.peakMonth} momentum and ${data.totalMessages.toLocaleString()} captured exchanges, your ${data.year} moved with decisive speed and unmistakable clarity.`
          : data.dominantMood === "cinema"
            ? `Unfolding around ${data.peakHourLabel} in ${data.peakMonth}, your ${data.year} carried quiet gravity—turning ${data.totalMedia} frames and late-night threads into a cohesive arc.`
            : `Anchored by ${cleanWords[0] ? `"${cleanWords[0]}"` : "small rituals"} and ${data.totalMedia} keepsake frames, your ${data.year} lingered in warm light and unhurried presence.`,
    });
  } catch {
    return NextResponse.json(
      { error: "Unable to process analysis request." },
      { status: 500 }
    );
  }
}
