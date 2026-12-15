import JSZip from "jszip";
import { inspectImageFile, inspectVideoFile } from "@/lib/analysis/mediaInspector";
import { parseChatInput } from "@/lib/parsers/chatParser";
import {
  classifyUploadFile,
  isSafeZipEntryPath,
  sanitizeFilename,
  validateMediaAgainstTier,
  verifyMagicBytes,
} from "@/lib/security";
import {
  TIER_LIMITS,
  type ChatSourceSummary,
  type MediaAsset,
  type ParsedMessage,
  type TierPlan,
} from "@/types/recap";

export interface ZipExtractionResult {
  messages: ParsedMessage[];
  chatSummaries: ChatSourceSummary[];
  media: MediaAsset[];
  warnings: string[];
  trimIssues: Array<{
    id: string;
    asset: MediaAsset;
    reason: string;
    canTrimToFree: boolean;
  }>;
  stats: {
    chatFilesCount: number;
    mediaAcceptedCount: number;
    skippedUnsupportedCount: number;
  };
}

function guessMimeFromName(name: string): string {
  const lower = name.toLowerCase();
  if (lower.endsWith(".jpg") || lower.endsWith(".jpeg")) return "image/jpeg";
  if (lower.endsWith(".png")) return "image/png";
  if (lower.endsWith(".webp")) return "image/webp";
  if (lower.endsWith(".gif")) return "image/gif";
  if (lower.endsWith(".mp4")) return "video/mp4";
  if (lower.endsWith(".mov")) return "video/quicktime";
  if (lower.endsWith(".webm")) return "video/webm";
  if (lower.endsWith(".json")) return "application/json";
  return "text/plain";
}

export async function extractZipArchive(params: {
  file: File;
  plan: TierPlan;
  remainingMediaSlots: number;
  onProgress?: (label: string) => void;
}): Promise<ZipExtractionResult> {
  const { file, plan, remainingMediaSlots, onProgress } = params;
  const limits = TIER_LIMITS[plan];

  onProgress?.(`Reading ${file.name}…`);
  const zip = await JSZip.loadAsync(file);

  const entries = Object.values(zip.files).filter((entry) => !entry.dir);
  if (entries.length > limits.maxZipEntries) {
    throw new Error(
      `Archive has ${entries.length} files, exceeding ${limits.label} cap of ${limits.maxZipEntries} entries.`
    );
  }

  const messages: ParsedMessage[] = [];
  const chatSummaries: ChatSourceSummary[] = [];
  const media: MediaAsset[] = [];
  const warnings: string[] = [];
  const trimIssues: ZipExtractionResult["trimIssues"] = [];

  let chatFilesCount = 0;
  let skippedUnsupportedCount = 0;
  let mediaSlotsLeft = remainingMediaSlots;

  // Process chat text/json files first so users immediately see message context
  const sortedEntries = [...entries].sort((a, b) => {
    const aKind = classifyUploadFile({ name: a.name });
    const bKind = classifyUploadFile({ name: b.name });
    if (aKind === "text" && bKind !== "text") return -1;
    if (bKind === "text" && aKind !== "text") return 1;
    return a.name.localeCompare(b.name);
  });

  for (let i = 0; i < sortedEntries.length; i++) {
    const entry = sortedEntries[i];
    if (!isSafeZipEntryPath(entry.name)) continue;

    const baseName = sanitizeFilename(entry.name.split("/").pop() || entry.name);
    const kind = classifyUploadFile({ name: baseName });

    if (kind === "unsupported" || kind === "zip") {
      // WhatsApp voice notes (.opus/.ogg) or stickers (.webp handled above) are safely skipped
      skippedUnsupportedCount++;
      continue;
    }

    onProgress?.(
      `Unpacking ${file.name} (${i + 1}/${sortedEntries.length}): ${baseName}`
    );

    if (kind === "text") {
      const rawText = await entry.async("string");
      const parsed = parseChatInput({
        rawContent: rawText,
        sourceName: `${file.name} / ${baseName}`,
      });
      if (parsed.messages.length > 0) {
        messages.push(...parsed.messages);
        chatSummaries.push(parsed.summary);
        chatFilesCount++;
      }
      continue;
    }

    if (mediaSlotsLeft <= 0) {
      warnings.push(
        `Stopped importing extra media after reaching ${limits.label} item cap (${limits.maxTotalItems}).`
      );
      break;
    }

    const blob = await entry.async("blob");
    const mime = guessMimeFromName(baseName);
    const extractedFile = new File([blob], baseName, { type: mime });

    const sig = await verifyMagicBytes(extractedFile, kind);
    if (!sig.valid) {
      warnings.push(`Skipped "${baseName}" inside ZIP: ${sig.reason}`);
      continue;
    }

    if (kind === "image") {
      const check = validateMediaAgainstTier(
        { kind: "image", sizeBytes: extractedFile.size },
        plan
      );
      if (!check.allowed) {
        warnings.push(`Skipped "${baseName}": ${check.reason}`);
        continue;
      }
      const asset = await inspectImageFile(extractedFile);
      media.push(asset);
      mediaSlotsLeft--;
      continue;
    }

    if (kind === "video") {
      const asset = await inspectVideoFile(extractedFile);
      const check = validateMediaAgainstTier(
        {
          kind: "video",
          sizeBytes: asset.sizeBytes,
          durationSec: asset.durationSec,
        },
        plan
      );
      if (!check.allowed) {
        trimIssues.push({
          id: asset.id,
          asset,
          reason: check.reason || "Video exceeds tier limits.",
          canTrimToFree: Boolean(check.canTrimToFree),
        });
      } else {
        media.push(asset);
        mediaSlotsLeft--;
      }
    }
  }

  return {
    messages,
    chatSummaries,
    media,
    warnings,
    trimIssues,
    stats: {
      chatFilesCount,
      mediaAcceptedCount: media.length,
      skippedUnsupportedCount,
    },
  };
}
