import { parseChatInput } from "@/lib/parsers/chatParser";
import type { ChatSourceSummary, MediaAsset, ParsedMessage } from "@/types/recap";

const SAMPLE_WHATSAPP = `14/01/2026, 09:14 - Maya: Coffee by the window before the city wakes up. Honestly needed a quiet January reset ☕🌅
15/01/2026, 22:42 - You: Same. I think this year is about building things slowly and actually being present.
18/02/2026, 19:30 - Maya: Remember that handwritten list we made on the train? Already crossed off two!
03/04/2026, 14:15 - Jordan: Flights booked!! Lisbon in June is officially happening 🚀🔥
12/06/2026, 18:22 - Jordan: Sunset from Miradouro + street music everywhere, this summer is unreal 🎉✨
14/06/2026, 23:48 - You: Still thinking about tonight. Weird how a single trip changes the whole rhythm of a year.
22/07/2026, 16:05 - Maya: You shipped the project!! Let's gooo 🏆🔥 Proud of you!!
09/08/2026, 20:11 - Jordan: Rooftop dinner, zero signal, best night of August ❤️
17/08/2026, 23:54 - You: Late-night walk home. Quiet streets, heavy rain, clearest mind I've had all year 🌧️🌙
19/08/2026, 21:03 - Maya: Looking back at all our photos from summer—we really lived every week.
12/10/2026, 17:40 - You: Autumn light hits different. Slow mornings, warm bread, zero rush 🍂☕
28/11/2026, 23:19 - Maya: Honestly grateful for how much we grew without forcing anything 🥹❤️
06/12/2026, 22:08 - You: December reflection: less noise, deeper roots, better stories.`;

const SAMPLE_INSTAGRAM = JSON.stringify({
  participants: [{ name: "You" }, { name: "Elena" }],
  messages: [
    {
      sender_name: "Elena",
      timestamp_ms: new Date("2026-05-11T21:15:00Z").getTime(),
      content: "That gallery opening was pure cinema—every frame felt alive 🎬",
    },
    {
      sender_name: "You",
      timestamp_ms: new Date("2026-08-21T22:40:00Z").getTime(),
      content: "August energy was unmatched. Three cities, two launches, endless midnight talks 🔥",
    },
    {
      sender_name: "Elena",
      timestamp_ms: new Date("2026-11-14T23:10:00Z").getTime(),
      content: "Save this moment for your year recap—the quiet breakthrough nobody saw coming 🌙",
    },
  ],
});

interface SampleArtSpec {
  name: string;
  title: string;
  subtitle: string;
  colors: [string, string, string];
  moodTag: "scrapbook" | "kinetic" | "cinema";
}

const SAMPLE_ARTS: SampleArtSpec[] = [
  {
    name: "january_morning_coffee.png",
    title: "JAN · QUIET RESET",
    subtitle: "Morning light & analog notes",
    colors: ["#EFE5D8", "#C87D55", "#3A2D24"],
    moodTag: "scrapbook",
  },
  {
    name: "lisbon_golden_hour.png",
    title: "JUN · GOLDEN HOUR",
    subtitle: "Miradouro overlooking the river",
    colors: ["#F4B860", "#D95D39", "#241914"],
    moodTag: "scrapbook",
  },
  {
    name: "august_launch_night.png",
    title: "AUG · FULL MOTION",
    subtitle: "Peak momentum & neon skyline",
    colors: ["#13151A", "#E8FF47", "#3A86FF"],
    moodTag: "kinetic",
  },
  {
    name: "midnight_rain_walk.png",
    title: "SEP · AFTER HOURS",
    subtitle: "Rain reflections on empty asphalt",
    colors: ["#0B0E14", "#4A6FA5", "#C99A5B"],
    moodTag: "cinema",
  },
  {
    name: "december_epilogue.png",
    title: "DEC · STILLNESS",
    subtitle: "Closing the chapter with clarity",
    colors: ["#1B1917", "#A98467", "#EDE6DB"],
    moodTag: "cinema",
  },
];

function renderSampleMemoryImage(spec: SampleArtSpec, index: number): MediaAsset {
  const canvas = document.createElement("canvas");
  canvas.width = 720;
  canvas.height = 960;
  const ctx = canvas.getContext("2d");

  if (ctx) {
    const grad = ctx.createLinearGradient(0, 0, 720, 960);
    grad.addColorStop(0, spec.colors[0]);
    grad.addColorStop(0.55, spec.colors[1]);
    grad.addColorStop(1, spec.colors[2]);
    ctx.fillStyle = grad;
    ctx.fillRect(0, 0, 720, 960);

    // Abstract organic light orbs / lens flares
    for (let i = 0; i < 5; i++) {
      const cx = 140 + ((index * 173 + i * 137) % 480);
      const cy = 180 + ((index * 211 + i * 163) % 600);
      const r = 120 + (i % 3) * 70;
      const radial = ctx.createRadialGradient(cx, cy, 8, cx, cy, r);
      radial.addColorStop(0, "rgba(255,255,255,0.28)");
      radial.addColorStop(1, "rgba(255,255,255,0)");
      ctx.fillStyle = radial;
      ctx.beginPath();
      ctx.arc(cx, cy, r, 0, Math.PI * 2);
      ctx.fill();
    }

    // Subtle film/paper texture lines
    ctx.strokeStyle = "rgba(255,255,255,0.12)";
    ctx.lineWidth = 1;
    ctx.strokeRect(42, 42, 636, 876);

    ctx.fillStyle = "rgba(255,255,255,0.9)";
    ctx.font = "600 22px monospace";
    ctx.fillText(spec.title, 68, 820);
    ctx.fillStyle = "rgba(255,255,255,0.72)";
    ctx.font = "400 28px Georgia, serif";
    ctx.fillText(spec.subtitle, 68, 864);
  }

  const dataUrl = canvas.toDataURL("image/png");
  return {
    id: `sample-img-${index}`,
    kind: "image",
    name: spec.name,
    mimeType: "image/png",
    sizeBytes: Math.round(dataUrl.length * 0.75),
    url: dataUrl,
    thumbnailUrl: dataUrl,
    dominantColor: spec.colors[1],
    palette: spec.colors,
    timestamp: new Date(2026, index * 2 + 1, 14).getTime(),
    moodTag: spec.moodTag,
  };
}

export function buildSample2026Pack(): {
  messages: ParsedMessage[];
  chatSummaries: ChatSourceSummary[];
  media: MediaAsset[];
  note: string;
} {
  const wa = parseChatInput({
    rawContent: SAMPLE_WHATSAPP,
    sourceName: "WhatsApp_2026_Close_Circle.txt",
    platformHint: "whatsapp",
  });

  const ig = parseChatInput({
    rawContent: SAMPLE_INSTAGRAM,
    sourceName: "instagram_message_1.json",
    platformHint: "instagram",
  });

  const media = SAMPLE_ARTS.map((spec, idx) => renderSampleMemoryImage(spec, idx));

  return {
    messages: [...wa.messages, ...ig.messages].sort((a, b) => a.timestamp - b.timestamp),
    chatSummaries: [wa.summary, ig.summary],
    media,
    note: "A year of slow mornings, one unforgettable summer flight, and quiet breakthroughs after dark.",
  };
}
