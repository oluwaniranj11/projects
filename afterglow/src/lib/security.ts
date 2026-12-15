import { TIER_LIMITS, type TierPlan } from "@/types/recap";

const ALLOWED_IMAGE_MIMES = new Set([
  "image/jpeg",
  "image/jpg",
  "image/png",
  "image/webp",
  "image/gif",
]);

const ALLOWED_VIDEO_MIMES = new Set([
  "video/mp4",
  "video/webm",
  "video/quicktime",
]);

const ALLOWED_TEXT_EXTS = [".txt", ".json", ".csv", ".md"];

export function sanitizeFilename(raw: string): string {
  const base = raw.replace(/[^a-zA-Z0-9._-]/g, "_").slice(0, 96);
  return base || "upload_item";
}

export function sanitizeText(raw: string, maxLen = 1000): string {
  // Strip control characters (except newlines/tabs) and neutralize HTML angle brackets
  return raw
    .replace(/[\u0000-\u0008\u000B\u000C\u000E-\u001F\u007F]/g, "")
    .replace(/[<>]/g, "")
    .trim()
    .slice(0, maxLen);
}

export function isSafeZipEntryPath(entryPath: string): boolean {
  if (!entryPath) return false;
  if (entryPath.startsWith("/") || entryPath.startsWith("\\")) return false;
  if (entryPath.includes("..")) return false;
  if (entryPath.startsWith("__MACOSX/") || entryPath.endsWith(".DS_Store")) return false;
  return true;
}

export async function verifyMagicBytes(
  file: Blob,
  expectedKind: "image" | "video" | "text" | "zip"
): Promise<{ valid: boolean; reason?: string }> {
  const headerSlice = file.slice(0, 32);
  const buffer = await headerSlice.arrayBuffer();
  const bytes = new Uint8Array(buffer);

  if (bytes.length === 0) {
    return { valid: false, reason: "File is empty." };
  }

  if (expectedKind === "zip") {
    const isPkZip =
      bytes[0] === 0x50 &&
      bytes[1] === 0x4b &&
      ((bytes[2] === 0x03 && bytes[3] === 0x04) ||
        (bytes[2] === 0x05 && bytes[3] === 0x06) ||
        (bytes[2] === 0x07 && bytes[3] === 0x08));
    if (isPkZip) return { valid: true };
    return { valid: false, reason: "Invalid ZIP archive signature." };
  }

  if (expectedKind === "text") {
    for (let i = 0; i < bytes.length; i++) {
      if (bytes[i] === 0) {
        return { valid: false, reason: "Binary payload rejected for text/chat input." };
      }
    }
    return { valid: true };
  }

  if (expectedKind === "image") {
    const isJpeg = bytes[0] === 0xff && bytes[1] === 0xd8 && bytes[2] === 0xff;
    const isPng =
      bytes[0] === 0x89 &&
      bytes[1] === 0x50 &&
      bytes[2] === 0x4e &&
      bytes[3] === 0x47;
    const isGif = bytes[0] === 0x47 && bytes[1] === 0x49 && bytes[2] === 0x46;
    const isWebp =
      bytes[0] === 0x52 &&
      bytes[1] === 0x49 &&
      bytes[2] === 0x46 &&
      bytes[3] === 0x46 &&
      bytes[8] === 0x57 &&
      bytes[9] === 0x45 &&
      bytes[10] === 0x42 &&
      bytes[11] === 0x50;

    if (isJpeg || isPng || isGif || isWebp) {
      return { valid: true };
    }
    return {
      valid: false,
      reason: "Unsupported or unrecognized image signature (use JPG, PNG, WebP, or GIF).",
    };
  }

  if (expectedKind === "video") {
    const isFtyp =
      bytes[4] === 0x66 &&
      bytes[5] === 0x74 &&
      bytes[6] === 0x79 &&
      bytes[7] === 0x70;
    const isWebm =
      bytes[0] === 0x1a &&
      bytes[1] === 0x45 &&
      bytes[2] === 0xdf &&
      bytes[3] === 0xa3;

    if (isFtyp || isWebm) {
      return { valid: true };
    }
    return {
      valid: false,
      reason: "Unsupported video signature (use MP4, MOV, or WebM).",
    };
  }

  return { valid: false, reason: "Unknown file category." };
}

export function classifyUploadFile(
  file: { name: string; type?: string }
): "image" | "video" | "text" | "zip" | "unsupported" {
  const lower = file.name.toLowerCase();
  const mime = (file.type || "").toLowerCase();

  if (
    mime === "application/zip" ||
    mime === "application/x-zip-compressed" ||
    lower.endsWith(".zip")
  ) {
    return "zip";
  }
  if (ALLOWED_IMAGE_MIMES.has(mime) || /\.(jpe?g|png|webp|gif)$/i.test(lower)) {
    return "image";
  }
  if (ALLOWED_VIDEO_MIMES.has(mime) || /\.(mp4|mov|webm)$/i.test(lower)) {
    return "video";
  }
  if (
    mime === "text/plain" ||
    mime === "application/json" ||
    mime === "text/csv" ||
    ALLOWED_TEXT_EXTS.some((ext) => lower.endsWith(ext))
  ) {
    return "text";
  }
  return "unsupported";
}

export function validateZipAgainstTier(
  sizeBytes: number,
  plan: TierPlan
): { allowed: boolean; reason?: string } {
  const limits = TIER_LIMITS[plan];
  if (!Number.isFinite(limits.maxZipBytes)) {
    return { allowed: true };
  }
  if (sizeBytes > limits.maxZipBytes) {
    const maxMb = Math.round(limits.maxZipBytes / (1024 * 1024));
    return {
      allowed: false,
      reason: `ZIP size (${formatBytes(sizeBytes)}) exceeds ${limits.label} max of ${maxMb} MB.`,
    };
  }
  return { allowed: true };
}

export function validateMediaAgainstTier(
  params: {
    kind: "image" | "video";
    sizeBytes: number;
    durationSec?: number;
  },
  plan: TierPlan
): { allowed: boolean; reason?: string; canTrimToFree?: boolean } {
  const limits = TIER_LIMITS[plan];

  if (params.kind === "image") {
    if (Number.isFinite(limits.maxImageBytes) && params.sizeBytes > limits.maxImageBytes) {
      const maxMb = Math.round(limits.maxImageBytes / (1024 * 1024));
      return {
        allowed: false,
        reason: `Image exceeds ${limits.label} limit of ${maxMb} MB.`,
      };
    }
    return { allowed: true };
  }

  if (Number.isFinite(limits.maxVideoBytes) && params.sizeBytes > limits.maxVideoBytes) {
    const maxMb = Math.round(limits.maxVideoBytes / (1024 * 1024));
    return {
      allowed: false,
      reason: `Video size (${formatBytes(params.sizeBytes)}) exceeds ${limits.label} max of ${maxMb} MB.`,
    };
  }

  if (
    Number.isFinite(limits.maxVideoDurationSec) &&
    typeof params.durationSec === "number" &&
    params.durationSec > limits.maxVideoDurationSec
  ) {
    const maxMin = Math.round(limits.maxVideoDurationSec / 60);
    return {
      allowed: false,
      reason: `Video length (${formatDuration(params.durationSec)}) exceeds ${limits.label} limit of ${maxMin} min.`,
      canTrimToFree: plan === "free",
    };
  }

  return { allowed: true };
}

export function formatDuration(seconds: number): string {
  const s = Math.max(0, Math.round(seconds));
  const mins = Math.floor(s / 60);
  const secs = s % 60;
  return `${mins}:${secs.toString().padStart(2, "0")}`;
}

export function formatBytes(bytes: number): string {
  if (bytes < 1024) return `${bytes} B`;
  if (bytes < 1024 * 1024) return `${(bytes / 1024).toFixed(1)} KB`;
  return `${(bytes / (1024 * 1024)).toFixed(1)} MB`;
}
