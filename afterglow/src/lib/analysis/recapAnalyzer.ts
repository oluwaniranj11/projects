import { sanitizeText } from "@/lib/security";
import type {
  AestheticMode,
  ChapterQuote,
  ChapterSlide,
  MediaAsset,
  MoodBlend,
  ParsedMessage,
  YearAnalysis,
} from "@/types/recap";

const STOPWORDS = new Set([
  "the", "and", "that", "have", "for", "not", "with", "you", "this", "but",
  "his", "from", "they", "say", "her", "she", "will", "one", "all", "would",
  "there", "their", "what", "out", "about", "who", "get", "which", "when",
  "make", "can", "like", "time", "just", "know", "take", "into", "year",
  "your", "good", "some", "could", "them", "see", "other", "than", "then",
  "now", "look", "only", "come", "its", "over", "think", "also", "back",
  "after", "use", "two", "how", "our", "work", "first", "well", "way",
  "even", "new", "want", "because", "any", "these", "give", "day", "most",
  "are", "was", "were", "been", "being", "has", "had", "did", "does", "dont",
  "don't", "i'm", "it's", "that's", "yeah", "okay", "lol", "haha", "bro",
  "hey", "yes", "really", "very", "much", "more", "here", "still", "got",
]);

const MODE_PALETTES: Record<
  AestheticMode,
  { bg: string; ink: string; accent: string; transition: ChapterSlide["transitionEffect"] }
> = {
  scrapbook: {
    bg: "#F4EFE6",
    ink: "#1E1B18",
    accent: "#B85D3B",
    transition: "paper-fold",
  },
  kinetic: {
    bg: "#111215",
    ink: "#F7F6F2",
    accent: "#E8FF47",
    transition: "kinetic-whip",
  },
  cinema: {
    bg: "#0B0C10",
    ink: "#EAE6DF",
    accent: "#C99A5B",
    transition: "film-dissolve",
  },
};

function computeBlend(warmth: number, energy: number, depth: number): MoodBlend {
  const total = Math.max(0.01, warmth + energy + depth);
  const s = Math.round((warmth / total) * 100);
  const k = Math.round((energy / total) * 100);
  const c = Math.max(0, 100 - s - k);
  return { scrapbook: s, kinetic: k, cinema: c };
}

function dominantFromBlend(blend: MoodBlend): AestheticMode {
  if (blend.kinetic >= blend.scrapbook && blend.kinetic >= blend.cinema) return "kinetic";
  if (blend.cinema >= blend.scrapbook && blend.cinema >= blend.kinetic) return "cinema";
  return "scrapbook";
}

function formatHourLabel(hour: number): string {
  const h = ((hour % 24) + 24) % 24;
  const suffix = h >= 12 ? "PM" : "AM";
  const hr12 = h % 12 === 0 ? 12 : h % 12;
  return `${hr12}:00 ${suffix}`;
}

function pickBestQuote(
  pool: ParsedMessage[],
  preference: "warmth" | "energy" | "depth"
): ChapterQuote | undefined {
  if (pool.length === 0) return undefined;
  const candidates = pool
    .filter((m) => m.text.length >= 18 && m.text.length <= 220 && !/^http/i.test(m.text))
    .sort((a, b) => b.sentiment[preference] - a.sentiment[preference]);

  const top = candidates[0] || pool[0];
  if (!top) return undefined;

  return {
    text: top.text,
    author: top.sender,
    platform: top.platform,
    dateLabel: new Date(top.timestamp).toLocaleDateString("en-US", {
      month: "short",
      day: "numeric",
    }),
  };
}

function computeLongestStreak(dayKeys: string[]): number {
  if (dayKeys.length === 0) return 0;
  const sorted = Array.from(new Set(dayKeys)).sort();
  let best = 1;
  let current = 1;
  for (let i = 1; i < sorted.length; i++) {
    const prev = new Date(sorted[i - 1]).getTime();
    const curr = new Date(sorted[i]).getTime();
    const diffDays = Math.round((curr - prev) / 86400_000);
    if (diffDays === 1) {
      current++;
      best = Math.max(best, current);
    } else if (diffDays > 1) {
      current = 1;
    }
  }
  return best;
}

export function analyzeYearData(params: {
  messages: ParsedMessage[];
  media: MediaAsset[];
  userNote?: string;
  year?: number;
}): YearAnalysis {
  const { messages, media, year = 2026 } = params;
  const cleanNote = sanitizeText(params.userNote || "", 400);

  // Aggregate message telemetry
  const monthCounts = new Array<number>(12).fill(0);
  const hourCounts = new Array<number>(24).fill(0);
  const senderCounts = new Map<string, number>();
  const wordCounts = new Map<string, number>();
  const emojiCounts = new Map<string, number>();
  const dayKeys: string[] = [];
  const platforms = new Set(messages.map((m) => m.platform));

  let totalWarmth = 0;
  let totalEnergy = 0;
  let totalDepth = 0;

  for (const m of messages) {
    const d = new Date(m.timestamp);
    monthCounts[d.getMonth()]++;
    hourCounts[d.getHours()]++;
    dayKeys.push(d.toISOString().slice(0, 10));

    senderCounts.set(m.sender, (senderCounts.get(m.sender) || 0) + 1);
    totalWarmth += m.sentiment.warmth;
    totalEnergy += m.sentiment.energy;
    totalDepth += m.sentiment.depth;

    const words = m.text.toLowerCase().match(/[a-z]{3,}/g) || [];
    for (const w of words) {
      if (!STOPWORDS.has(w)) {
        wordCounts.set(w, (wordCounts.get(w) || 0) + 1);
      }
    }

    const emojis = m.text.match(/\p{Extended_Pictographic}/gu) || [];
    for (const em of emojis) {
      emojiCounts.set(em, (emojiCounts.get(em) || 0) + 1);
    }
  }

  // Factor media color moods into overall blend
  for (const asset of media) {
    if (asset.moodTag === "scrapbook") totalWarmth += 0.9;
    if (asset.moodTag === "kinetic") totalEnergy += 0.9;
    if (asset.moodTag === "cinema") totalDepth += 0.9;
  }

  if (cleanNote) {
    const noteLower = cleanNote.toLowerCase();
    if (/calm|peace|family|home|memory|warm/.test(noteLower)) totalWarmth += 1.5;
    if (/fast|launch|travel|party|win|crazy|big/.test(noteLower)) totalEnergy += 1.5;
    if (/night|change|deep|film|quiet|reflect/.test(noteLower)) totalDepth += 1.5;
  }

  // Ensure non-zero baseline if only media or only text was supplied
  if (totalWarmth + totalEnergy + totalDepth < 0.5) {
    totalWarmth = 1.2;
    totalEnergy = 1.0;
    totalDepth = 1.1;
  }

  const overallBlend = computeBlend(totalWarmth, totalEnergy, totalDepth);
  const dominantMood = dominantFromBlend(overallBlend);

  const monthNames = [
    "January", "February", "March", "April", "May", "June",
    "July", "August", "September", "October", "November", "December",
  ];
  let peakMonthIdx = 0;
  for (let i = 1; i < 12; i++) {
    if (monthCounts[i] > monthCounts[peakMonthIdx]) peakMonthIdx = i;
  }
  const peakMonth = messages.length > 0 ? monthNames[peakMonthIdx] : "August";

  let peakHourIdx = 21;
  for (let i = 0; i < 24; i++) {
    if (hourCounts[i] > hourCounts[peakHourIdx]) peakHourIdx = i;
  }
  const peakHourLabel = messages.length > 0 ? formatHourLabel(peakHourIdx) : "10:00 PM";

  const topSenders = Array.from(senderCounts.entries())
    .sort((a, b) => b[1] - a[1])
    .slice(0, 4)
    .map(([name, count]) => ({ name, count }));

  const topWords = Array.from(wordCounts.entries())
    .sort((a, b) => b[1] - a[1])
    .slice(0, 6)
    .map(([word, count]) => ({ word, count }));

  const topEmojis = Array.from(emojiCounts.entries())
    .sort((a, b) => b[1] - a[1])
    .slice(0, 5)
    .map(([emoji, count]) => ({ emoji, count }));

  const activeDays = new Set(dayKeys).size || Math.max(media.length * 3, 12);
  const longestStreakDays = computeLongestStreak(dayKeys) || Math.min(activeDays, 9);

  // Archetype synthesis
  let archetype = "The Golden-Hour Chronicler";
  let archetypeSummary =
    "Your year moved with warm intimacy—anchored in shared moments, tactile keepsakes, and unhurried conversations.";
  let headline = `${year}: Kept in Warm Light`;

  if (dominantMood === "kinetic") {
    archetype = "The Kinetic Architect";
    archetypeSummary =
      "High-velocity milestones, sharp pivots, and electric energy defined your year. You didn't just watch months pass—you drove them.";
    headline = `${year}: In Full Motion`;
  } else if (dominantMood === "cinema") {
    archetype = "The Midnight Auteur";
    archetypeSummary =
      "Your most defining moments unfolded after dark—reflective conversations, quiet breakthroughs, and frames with real weight.";
    headline = `${year}: After Hours`;
  }

  // Slice messages into chapters to compute per-chapter adaptive moods
  const totalMsgs = messages.length;
  const earlyPool = messages.slice(0, Math.max(1, Math.floor(totalMsgs * 0.35)));
  const midPool = messages.slice(
    Math.floor(totalMsgs * 0.35),
    Math.max(2, Math.floor(totalMsgs * 0.72))
  );
  const latePool = messages.slice(Math.floor(totalMsgs * 0.72));

  const sliceBlend = (pool: ParsedMessage[], fallback: AestheticMode): MoodBlend => {
    if (pool.length === 0) {
      return fallback === "scrapbook"
        ? { scrapbook: 64, kinetic: 20, cinema: 16 }
        : fallback === "kinetic"
          ? { scrapbook: 18, kinetic: 66, cinema: 16 }
          : { scrapbook: 22, kinetic: 14, cinema: 64 };
    }
    const w = pool.reduce((acc, m) => acc + m.sentiment.warmth, 0);
    const e = pool.reduce((acc, m) => acc + m.sentiment.energy, 0);
    const d = pool.reduce((acc, m) => acc + m.sentiment.depth, 0);
    return computeBlend(w, e, d);
  };

  const mediaIds = media.map((m) => m.id);
  const pickMedia = (offset: number, count = 2): string[] => {
    if (mediaIds.length === 0) return [];
    const out: string[] = [];
    for (let i = 0; i < Math.min(count, mediaIds.length); i++) {
      out.push(mediaIds[(offset + i) % mediaIds.length]);
    }
    return out;
  };

  const ch1Mode = dominantMood;
  const ch2Blend = sliceBlend(earlyPool, "scrapbook");
  const ch2Mode = dominantFromBlend(ch2Blend);
  const ch3Mode: AestheticMode = messages.length > 15 || media.length > 4 ? "kinetic" : dominantMood;
  const ch4Blend = sliceBlend(midPool, "kinetic");
  const ch4Mode = dominantFromBlend(ch4Blend);
  const ch5Blend = sliceBlend(latePool, "cinema");
  const ch5Mode = "cinema"; // Late-night / inner-monologue chapter gets atmospheric Cinema treatment
  const ch6Mode: AestheticMode = overallBlend.scrapbook >= 30 ? "scrapbook" : dominantMood;

  const paletteSet = Array.from(
    new Set(
      media.flatMap((m) => m.palette).concat([
        MODE_PALETTES[dominantMood].accent,
        "#18181B",
        "#F4EFE6",
      ])
    )
  ).slice(0, 5);

  const topWordLabel = topWords[0]?.word
    ? `"${topWords[0].word}"`
    : "presence";

  const chapters: ChapterSlide[] = [
    {
      id: "ch-1-opening",
      index: 0,
      eyebrow: `PROLOGUE · ${year}`,
      title: headline,
      narrative:
        cleanNote ||
        `Built from ${messages.length.toLocaleString()} messages and ${media.length} captured frames across ${platforms.size || 1} source${platforms.size === 1 ? "" : "s"}.`,
      statLabel: "Mood Signature",
      statValue: `${overallBlend.scrapbook}% Scrapbook · ${overallBlend.kinetic}% Kinetic · ${overallBlend.cinema}% Cinema`,
      dominantMode: ch1Mode,
      blendWeights: overallBlend,
      accentColor: MODE_PALETTES[ch1Mode].accent,
      bgColor: MODE_PALETTES[ch1Mode].bg,
      inkColor: MODE_PALETTES[ch1Mode].ink,
      mediaIds: pickMedia(0, 1),
      transitionEffect: MODE_PALETTES[ch1Mode].transition,
      durationSec: 4.0,
    },
    {
      id: "ch-2-origins",
      index: 1,
      eyebrow: "ACT I · THE OPENING CHAPTER",
      title: ch2Mode === "scrapbook" ? "Small Moments That Anchored You" : "Setting the Pace Early",
      narrative:
        earlyPool.length > 0
          ? `Your earliest threads carried a distinct tone—led by ${topSenders[0]?.name || "your circle"} and a recurring pull toward ${topWordLabel}.`
          : "Even in quiet frames, the opening months set the visual palette for everything that followed.",
      quote: pickBestQuote(earlyPool, "warmth"),
      statLabel: "Active Days Logged",
      statValue: `${activeDays} days`,
      dominantMode: ch2Mode,
      blendWeights: ch2Blend,
      accentColor: MODE_PALETTES[ch2Mode].accent,
      bgColor: MODE_PALETTES[ch2Mode].bg,
      inkColor: MODE_PALETTES[ch2Mode].ink,
      mediaIds: pickMedia(1, 2),
      transitionEffect: MODE_PALETTES[ch2Mode].transition,
      durationSec: 4.5,
    },
    {
      id: "ch-3-telemetry",
      index: 2,
      eyebrow: "ACT II · PEAK VELOCITY",
      title: `${peakMonth} Hit Different`,
      narrative: `Your rhythm spiked in ${peakMonth}, peaking around ${peakHourLabel} with a ${longestStreakDays}-day unbroken momentum streak.`,
      statLabel: "Peak Hour & Streak",
      statValue: `${peakHourLabel} · ${longestStreakDays}d streak`,
      dominantMode: ch3Mode,
      blendWeights: { scrapbook: 15, kinetic: 68, cinema: 17 },
      accentColor: MODE_PALETTES[ch3Mode].accent,
      bgColor: MODE_PALETTES[ch3Mode].bg,
      inkColor: MODE_PALETTES[ch3Mode].ink,
      mediaIds: pickMedia(2, 1),
      transitionEffect: MODE_PALETTES[ch3Mode].transition,
      durationSec: 4.0,
    },
    {
      id: "ch-4-crest",
      index: 3,
      eyebrow: "ACT III · HIGH FREQUENCY",
      title: "The Energy You Refused to Mute",
      narrative:
        topEmojis.length > 0
          ? `Mid-year conversations surged around ${topWords.slice(0, 3).map((w) => w.word).join(", ") || "motion"}, punctuated by ${topEmojis.slice(0, 3).map((e) => e.emoji).join(" ")}.`
          : "Every cut in this stretch carries higher saturation, louder contrast, and forward momentum.",
      quote: pickBestQuote(midPool.length ? midPool : messages, "energy"),
      statLabel: "Most Repeated Signal",
      statValue: topWords[0] ? `${topWords[0].word} (${topWords[0].count}×)` : `${media.length} frames`,
      dominantMode: ch4Mode,
      blendWeights: ch4Blend,
      accentColor: MODE_PALETTES[ch4Mode].accent,
      bgColor: MODE_PALETTES[ch4Mode].bg,
      inkColor: MODE_PALETTES[ch4Mode].ink,
      mediaIds: pickMedia(3, 2),
      transitionEffect: MODE_PALETTES[ch4Mode].transition,
      durationSec: 4.5,
    },
    {
      id: "ch-5-cinema",
      index: 4,
      eyebrow: "ACT IV · AFTER HOURS",
      title: "The Quiet Turning Point",
      narrative:
        "When the noise dropped, your tone shifted—longer thoughts, deeper honesty, and frames that linger long after the cut.",
      quote: pickBestQuote(latePool.length ? latePool : messages, "depth"),
      statLabel: "Inner Voice",
      statValue: topSenders[1] ? `With ${topSenders[1].name}` : "Late-night clarity",
      dominantMode: ch5Mode,
      blendWeights: ch5Blend,
      accentColor: MODE_PALETTES[ch5Mode].accent,
      bgColor: MODE_PALETTES[ch5Mode].bg,
      inkColor: MODE_PALETTES[ch5Mode].ink,
      mediaIds: pickMedia(4, 1),
      transitionEffect: MODE_PALETTES[ch5Mode].transition,
      durationSec: 4.8,
    },
    {
      id: "ch-6-closing",
      index: 5,
      eyebrow: `EPILOGUE · ${year} ARCHETYPE`,
      title: archetype,
      narrative: archetypeSummary,
      statLabel: "Year Archive",
      statValue: `${messages.length.toLocaleString()} msgs · ${media.length} clips & frames`,
      dominantMode: ch6Mode,
      blendWeights: overallBlend,
      accentColor: MODE_PALETTES[ch6Mode].accent,
      bgColor: MODE_PALETTES[ch6Mode].bg,
      inkColor: MODE_PALETTES[ch6Mode].ink,
      mediaIds: pickMedia(0, 2),
      transitionEffect: MODE_PALETTES[ch6Mode].transition,
      durationSec: 4.5,
    },
  ];

  return {
    id: `analysis-${Date.now()}`,
    year,
    headline,
    subheadline: `${overallBlend.scrapbook}% Scrapbook · ${overallBlend.kinetic}% Kinetic · ${overallBlend.cinema}% Cinema`,
    archetype,
    archetypeSummary,
    overallBlend,
    dominantMood,
    stats: {
      totalMessages: messages.length,
      totalMedia: media.length,
      totalVideos: media.filter((m) => m.kind === "video").length,
      totalImages: media.filter((m) => m.kind === "image").length,
      activeDays,
      peakMonth,
      peakHourLabel,
      topSenders,
      topWords,
      topEmojis,
      longestStreakDays,
      platformsUsed: Array.from(platforms),
    },
    chapters,
    palette: paletteSet,
    generatedAt: Date.now(),
  };
}
