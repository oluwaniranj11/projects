import { sanitizeText } from "@/lib/security";
import type { ChatPlatform, ChatSourceSummary, ParsedMessage } from "@/types/recap";

const WARMTH_WORDS = new Set([
  "love", "miss", "grateful", "thankful", "thank", "home", "family", "cozy",
  "dinner", "coffee", "sunset", "memory", "memories", "remember", "heart",
  "smile", "happy", "peace", "warm", "morning", "hug", "proud", "bless",
  "weekend", "sunday", "picnic", "photo", "photos", "hugged", "always",
]);

const ENERGY_WORDS = new Set([
  "win", "won", "let's", "lets", "go", "party", "trip", "flight", "booked",
  "crazy", "wild", "insane", "launch", "launched", "shipped", "promote",
  "promoted", "congrats", "celebrate", "concert", "festival", "dance", "run",
  "gym", "goal", "goals", "yes", "hype", "excited", "omg", "fire", "lit",
  "roadtrip", "vibes", "made", "milestone", "done", "ready",
]);

const DEPTH_WORDS = new Set([
  "think", "thinking", "honestly", "realized", "change", "changed", "growth",
  "alone", "quiet", "night", "midnight", "late", "fear", "scared", "hope",
  "dream", "dreams", "future", "life", "why", "meaning", "hard", "tough",
  "breath", "breathe", "heal", "healing", "chapter", "reflect", "reflection",
  "learn", "learned", "truth", "soul", "patience", "stillness",
]);

function scoreSentiment(text: string, timestamp: number): {
  warmth: number;
  energy: number;
  depth: number;
} {
  const lower = text.toLowerCase();
  const tokens = lower.split(/[^a-z0-9']+/);
  let warmth = 0.25;
  let energy = 0.2;
  let depth = 0.2;

  for (const t of tokens) {
    if (!t) continue;
    if (WARMTH_WORDS.has(t)) warmth += 0.35;
    if (ENERGY_WORDS.has(t)) energy += 0.38;
    if (DEPTH_WORDS.has(t)) depth += 0.38;
  }

  // Punctuation and time-of-day cues
  const exclamations = (text.match(/!/g) || []).length;
  energy += Math.min(0.4, exclamations * 0.14);

  if (/❤️|🧡|💛|🥹|🫂|☕|🌅|🌸|✨|🥰/.test(text)) warmth += 0.35;
  if (/🔥|🚀|🎉|🥳|⚡|💥|🏆|🙌|💃|🎶/.test(text)) energy += 0.4;
  if (/🌙|🖤|🎬|🌧️|🌊|🕰️|🕯️|💭/.test(text)) depth += 0.35;

  const hour = new Date(timestamp).getHours();
  if (hour >= 22 || hour <= 4) {
    depth += 0.28; // Late-night messages lean reflective/cinematic
  } else if (hour >= 11 && hour <= 18) {
    energy += 0.12;
  }

  if (text.length > 140) {
    depth += 0.22; // Longer messages tend to be deeper reflections
  }

  return {
    warmth: Math.min(2, warmth),
    energy: Math.min(2, energy),
    depth: Math.min(2, depth),
  };
}

/**
 * Meta (Instagram & Facebook) JSON exports encode UTF-8 bytes as escaped Latin-1.
 * This restores emojis and non-ASCII characters accurately.
 */
function decodeMetaMojibake(input: string): string {
  try {
    const bytes = new Uint8Array(input.length);
    for (let i = 0; i < input.length; i++) {
      const code = input.charCodeAt(i);
      if (code > 255) return input; // Already true UTF-16
      bytes[i] = code;
    }
    return new TextDecoder("utf-8", { fatal: true }).decode(bytes);
  } catch {
    return input;
  }
}

function parseFlexibleDate(datePart: string, timePart?: string): number {
  const cleanDate = datePart.trim();
  const cleanTime = (timePart || "12:00").trim();

  // Match DD/MM/YYYY or MM/DD/YYYY or YYYY-MM-DD
  const ymd = cleanDate.match(/^(\d{4})[-/](\d{1,2})[-/](\d{1,2})$/);
  const dmy = cleanDate.match(/^(\d{1,2})[/.-](\d{1,2})[/.-](\d{2,4})$/);

  let year = 2026;
  let month = 1;
  let day = 1;

  if (ymd) {
    year = Number(ymd[1]);
    month = Number(ymd[2]);
    day = Number(ymd[3]);
  } else if (dmy) {
    const a = Number(dmy[1]);
    const b = Number(dmy[2]);
    let y = Number(dmy[3]);
    if (y < 100) y += 2000;
    year = y;
    // Heuristic: if first number > 12, it's definitely DD/MM; otherwise assume DD/MM unless second > 12
    if (b > 12 && a <= 12) {
      month = a;
      day = b;
    } else {
      day = a;
      month = b;
    }
  } else {
    const parsed = Date.parse(`${cleanDate} ${cleanTime}`);
    if (!Number.isNaN(parsed)) return parsed;
  }

  let hours = 12;
  let minutes = 0;
  const tm = cleanTime.match(/(\d{1,2}):(\d{2})(?::(\d{2}))?\s*(am|pm)?/i);
  if (tm) {
    hours = Number(tm[1]);
    minutes = Number(tm[2]);
    const meridiem = tm[4]?.toLowerCase();
    if (meridiem === "pm" && hours < 12) hours += 12;
    if (meridiem === "am" && hours === 12) hours = 0;
  }

  const dt = new Date(year, Math.max(0, month - 1), Math.max(1, day), hours, minutes);
  return Number.isNaN(dt.getTime()) ? Date.now() : dt.getTime();
}

function isSystemWhatsAppLine(text: string): boolean {
  const lower = text.toLowerCase();
  return (
    lower.includes("messages and calls are end-to-end encrypted") ||
    lower === "<media omitted>" ||
    lower === "image omitted" ||
    lower === "video omitted" ||
    lower === "sticker omitted" ||
    lower === "this message was deleted"
  );
}

export function detectChatPlatform(
  rawContent: string,
  filename = ""
): ChatPlatform {
  const trimmed = rawContent.trim();
  const lowerName = filename.toLowerCase();

  if (trimmed.startsWith("{") || trimmed.startsWith("[")) {
    if (lowerName.includes("insta") || trimmed.includes("instagram")) {
      return "instagram";
    }
    if (lowerName.includes("fb") || lowerName.includes("facebook")) {
      return "facebook";
    }
    // Generic Meta export heuristic
    if (trimmed.includes('"sender_name"') && trimmed.includes('"timestamp_ms"')) {
      return lowerName.includes("facebook") ? "facebook" : "instagram";
    }
  }

  // WhatsApp timestamp line check
  if (
    /^\[?\d{1,4}[/.-]\d{1,2}[/.-]\d{2,4},?\s+\d{1,2}:\d{2}/m.test(trimmed) &&
    /(\s-\s|\])\s*[^:\n]+:\s/.test(trimmed)
  ) {
    return "whatsapp";
  }

  if (lowerName.includes("whatsapp")) return "whatsapp";
  if (lowerName.includes("instagram") || lowerName.includes("ig")) return "instagram";
  if (lowerName.includes("facebook") || lowerName.includes("messenger")) return "facebook";

  return "messages";
}

export function parseChatInput(params: {
  rawContent: string;
  sourceName: string;
  platformHint?: ChatPlatform;
}): {
  messages: ParsedMessage[];
  summary: ChatSourceSummary;
} {
  const { rawContent, sourceName } = params;
  const boundedRaw = rawContent.slice(0, 6_000_000); // Safety bound ~6MB text
  const platform = params.platformHint || detectChatPlatform(boundedRaw, sourceName);

  const messages: ParsedMessage[] = [];
  const participants = new Set<string>();

  if (platform === "instagram" || platform === "facebook") {
    try {
      const json = JSON.parse(boundedRaw) as {
        participants?: Array<{ name?: string }>;
        messages?: Array<{
          sender_name?: string;
          timestamp_ms?: number;
          content?: string;
          text?: string;
        }>;
      };

      const rows = Array.isArray(json.messages)
        ? json.messages
        : Array.isArray(json)
          ? (json as Array<{
              sender_name?: string;
              sender?: string;
              timestamp_ms?: number;
              timestamp?: number;
              content?: string;
              text?: string;
            }>)
          : [];

      for (let i = 0; i < rows.length && messages.length < 15000; i++) {
        const row = rows[i];
        const rawMsg = row.content ?? row.text ?? "";
        if (!rawMsg) continue;
        const decodedText = sanitizeText(decodeMetaMojibake(String(rawMsg)), 700);
        if (!decodedText) continue;

        const senderRaw = row.sender_name ?? ("sender" in row ? row.sender : undefined) ?? "Friend";
        const sender = sanitizeText(decodeMetaMojibake(String(senderRaw)), 60) || "Friend";
        const ts =
          typeof row.timestamp_ms === "number"
            ? row.timestamp_ms
            : typeof ("timestamp" in row ? row.timestamp : undefined) === "number"
              ? Number((row as { timestamp?: number }).timestamp)
              : Date.now() - i * 3600_000;

        participants.add(sender);
        messages.push({
          id: `${platform}-${i}-${ts}`,
          timestamp: ts,
          sender,
          text: decodedText,
          platform,
          sentiment: scoreSentiment(decodedText, ts),
        });
      }
    } catch {
      // Fallback to text parser if JSON was malformed
    }
  }

  if (messages.length === 0 && platform === "whatsapp") {
    const lines = boundedRaw.split(/\r?\n/);
    // Matches both "14/02/2026, 22:15 - Alex: Hey!" and "[2/14/26, 10:15:02 PM] Alex: Hey!"
    const waRegex =
      /^\[?(\d{1,4}[/.-]\d{1,2}[/.-]\d{2,4}),?\s+(\d{1,2}:\d{2}(?::\d{2})?(?:\s*[APap][Mm])?)\]?(?:\s*-\s*|\s+)([^:\n]{1,60}):\s(.+)$/;

    for (let i = 0; i < lines.length && messages.length < 15000; i++) {
      const line = lines[i].trim();
      if (!line) continue;

      const match = line.match(waRegex);
      if (match) {
        const [, dateStr, timeStr, rawSender, rawBody] = match;
        const cleanBody = sanitizeText(rawBody, 700);
        if (!cleanBody || isSystemWhatsAppLine(cleanBody)) continue;

        const sender = sanitizeText(rawSender, 60) || "Contact";
        const ts = parseFlexibleDate(dateStr, timeStr);
        participants.add(sender);
        messages.push({
          id: `wa-${i}-${ts}`,
          timestamp: ts,
          sender,
          text: cleanBody,
          platform: "whatsapp",
          sentiment: scoreSentiment(cleanBody, ts),
        });
      } else if (messages.length > 0 && !/^\d{1,4}[/.-]\d{1,2}/.test(line)) {
        // Multiline continuation
        const prev = messages[messages.length - 1];
        const joined = sanitizeText(`${prev.text} ${line}`, 700);
        prev.text = joined;
        prev.sentiment = scoreSentiment(joined, prev.timestamp);
      }
    }
  }

  // Normal messages / SMS / pasted conversation / personal notes fallback
  if (messages.length === 0) {
    const lines = boundedRaw.split(/\r?\n/).filter((l) => l.trim().length > 0);
    const speakerRegex = /^([A-Za-z][A-Za-z0-9 _.-]{0,30}):\s+(.+)$/;
    const baseYearStart = new Date(2026, 0, 5).getTime();

    for (let i = 0; i < lines.length && messages.length < 5000; i++) {
      const line = lines[i].trim();
      const speakerMatch = line.match(speakerRegex);

      const sender = speakerMatch
        ? sanitizeText(speakerMatch[1], 50)
        : "You";
      const text = sanitizeText(
        speakerMatch ? speakerMatch[2] : line,
        700
      );
      if (!text) continue;

      // Distribute entries cleanly across the year if no timestamps exist
      const syntheticTs =
        baseYearStart +
        Math.round((i / Math.max(1, lines.length)) * 340 * 86400_000);
      participants.add(sender);
      messages.push({
        id: `msg-${i}`,
        timestamp: syntheticTs,
        sender,
        text,
        platform: "messages",
        sentiment: scoreSentiment(text, syntheticTs),
      });
    }
  }

  messages.sort((a, b) => a.timestamp - b.timestamp);

  let dateRangeLabel = "2026";
  if (messages.length > 0) {
    const first = new Date(messages[0].timestamp);
    const last = new Date(messages[messages.length - 1].timestamp);
    const fmt = (d: Date) =>
      d.toLocaleDateString("en-US", { month: "short", year: "numeric" });
    dateRangeLabel =
      fmt(first) === fmt(last) ? fmt(first) : `${fmt(first)} – ${fmt(last)}`;
  }

  return {
    messages,
    summary: {
      id: `src-${Date.now()}-${Math.random().toString(36).slice(2, 7)}`,
      name: sanitizeText(sourceName, 80) || "Messages",
      platform,
      messageCount: messages.length,
      participants: Array.from(participants).slice(0, 12),
      dateRangeLabel,
    },
  };
}
