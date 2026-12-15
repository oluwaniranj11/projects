"use client";

import { useCallback, useEffect, useRef, useState } from "react";
import { AnimatePresence, motion } from "framer-motion";
import {
  AlertTriangle,
  BarChart3,
  CheckCircle2,
  Download,
  FileText,
  Film,
  Image as ImageIcon,
  Layers,
  Loader2,
  MessageSquarePlus,
  Scissors,
  Sparkles,
  Trash2,
  UploadCloud,
  Video,
} from "lucide-react";
import { WebStoryPlayer } from "@/components/WebStoryPlayer";
import { inspectImageFile, inspectVideoFile } from "@/lib/analysis/mediaInspector";
import { analyzeYearData } from "@/lib/analysis/recapAnalyzer";
import { parseChatInput } from "@/lib/parsers/chatParser";
import { extractZipArchive } from "@/lib/parsers/zipExtractor";
import { buildSample2026Pack } from "@/lib/sample/sampleData";
import {
  classifyUploadFile,
  formatBytes,
  formatDuration,
  validateMediaAgainstTier,
  validateZipAgainstTier,
  verifyMagicBytes,
} from "@/lib/security";
import {
  renderDownloadableReel,
  renderPosterPng,
  type RenderedReelResult,
} from "@/lib/video/reelRenderer";
import {
  TIER_LIMITS,
  type AestheticMode,
  type ChatPlatform,
  type ChatSourceSummary,
  type MediaAsset,
  type ParsedMessage,
  type TierPlan,
  type YearAnalysis,
} from "@/types/recap";

interface StudioWorkspaceProps {
  plan: TierPlan;
  onChangePlan: (plan: TierPlan) => void;
  autoSampleSignal: number;
}

interface PendingTrimIssue {
  id: string;
  asset: MediaAsset;
  reason: string;
  canTrimToFree: boolean;
}

type ResultTab = "story" | "reel" | "telemetry";

export function StudioWorkspace({
  plan,
  onChangePlan,
  autoSampleSignal,
}: StudioWorkspaceProps) {
  const fileInputRef = useRef<HTMLInputElement>(null);
  const reelCanvasRef = useRef<HTMLCanvasElement>(null);

  const [isDragging, setIsDragging] = useState(false);
  const [messages, setMessages] = useState<ParsedMessage[]>([]);
  const [chatSummaries, setChatSummaries] = useState<ChatSourceSummary[]>([]);
  const [mediaAssets, setMediaAssets] = useState<MediaAsset[]>([]);
  const [trimIssues, setTrimIssues] = useState<PendingTrimIssue[]>([]);
  const [uploadErrors, setUploadErrors] = useState<string[]>([]);

  const [pastePlatform, setPastePlatform] = useState<ChatPlatform | "auto">("auto");
  const [pasteText, setPasteText] = useState("");
  const [userNote, setUserNote] = useState("");
  const [zipStatus, setZipStatus] = useState<string | null>(null);

  const [isDeveloping, setIsDeveloping] = useState(false);
  const [developingStep, setDevelopingStep] = useState("");
  const [analysis, setAnalysis] = useState<YearAnalysis | null>(null);
  const [activeTab, setActiveTab] = useState<ResultTab>("story");

  const [isRenderingReel, setIsRenderingReel] = useState(false);
  const [reelProgress, setReelProgress] = useState(0);
  const [reelStatus, setReelStatus] = useState("");
  const [renderedReel, setRenderedReel] = useState<RenderedReelResult | null>(null);
  const [posterUrl, setPosterUrl] = useState<string | null>(null);

  const limits = TIER_LIMITS[plan];

  const runAnalysis = useCallback(
    async (
      msgs: ParsedMessage[],
      assets: MediaAsset[],
      noteText: string
    ) => {
      if (msgs.length === 0 && assets.length === 0) {
        setUploadErrors(["Add at least one chat thread, note, photo, or short video first."]);
        return;
      }

      setIsDeveloping(true);
      setRenderedReel(null);
      setPosterUrl(null);
      setDevelopingStep("Parsing timestamps, speakers & emotional cadence…");

      await new Promise((r) => setTimeout(r, 420));
      setDevelopingStep("Sampling media palettes & scoring Scrapbook / Kinetic / Cinema blend…");

      const result = analyzeYearData({
        messages: msgs,
        media: assets,
        userNote: noteText,
        year: 2026,
      });

      await new Promise((r) => setTimeout(r, 480));
      setDevelopingStep("Sequencing adaptive chapters & cutting rhythm…");

      try {
        const res = await fetch("/api/analyze", {
          method: "POST",
          headers: { "Content-Type": "application/json" },
          body: JSON.stringify({
            year: result.year,
            dominantMood: result.dominantMood,
            overallBlend: result.overallBlend,
            peakMonth: result.stats.peakMonth,
            peakHourLabel: result.stats.peakHourLabel,
            totalMessages: result.stats.totalMessages,
            totalMedia: result.stats.totalMedia,
            topWords: result.stats.topWords.map((w) => w.word),
            userNote: noteText || undefined,
          }),
        });
        if (res.ok) {
          const json = (await res.json()) as { archetypeSummary?: string };
          if (json.archetypeSummary) {
            result.archetypeSummary = json.archetypeSummary;
            const epilogue = result.chapters[result.chapters.length - 1];
            if (epilogue) epilogue.narrative = json.archetypeSummary;
          }
        }
      } catch {
        // Keep deterministic summary on network hiccup
      }

      setAnalysis(result);
      setActiveTab("story");
      setIsDeveloping(false);
    },
    []
  );

  const handleLoadSample = useCallback(async () => {
    setUploadErrors([]);
    setTrimIssues([]);
    const pack = buildSample2026Pack();
    setMessages(pack.messages);
    setChatSummaries(pack.chatSummaries);
    setMediaAssets(pack.media);
    setUserNote(pack.note);
    await runAnalysis(pack.messages, pack.media, pack.note);
  }, [runAnalysis]);

  useEffect(() => {
    if (autoSampleSignal > 0) {
      handleLoadSample();
    }
  }, [autoSampleSignal, handleLoadSample]);

  const processFiles = async (fileList: FileList | File[]) => {
    const files = Array.from(fileList);
    const errors: string[] = [];
    let currentMediaCount = mediaAssets.length;

    for (const file of files) {
      const kind = classifyUploadFile(file);
      if (kind === "unsupported") {
        errors.push(`"${file.name}" is not a supported ZIP, chat, image, or video format.`);
        continue;
      }

      const sig = await verifyMagicBytes(file, kind);
      if (!sig.valid) {
        errors.push(`"${file.name}" rejected: ${sig.reason}`);
        continue;
      }

      if (kind === "zip") {
        const zipCheck = validateZipAgainstTier(file.size, plan);
        if (!zipCheck.allowed) {
          errors.push(`"${file.name}": ${zipCheck.reason}`);
          continue;
        }
        try {
          const remaining = Number.isFinite(limits.maxTotalItems)
            ? Math.max(0, limits.maxTotalItems - currentMediaCount)
            : 10_000;
          const unpacked = await extractZipArchive({
            file,
            plan,
            remainingMediaSlots: remaining,
            onProgress: (label) => setZipStatus(label),
          });
          setZipStatus(
            `Unpacked ${file.name}: ${unpacked.stats.chatFilesCount} chat file(s), ${unpacked.stats.mediaAcceptedCount} media item(s)`
          );
          if (unpacked.messages.length > 0) {
            setMessages((prev) => [...prev, ...unpacked.messages]);
            setChatSummaries((prev) => [...prev, ...unpacked.chatSummaries]);
          }
          if (unpacked.media.length > 0) {
            setMediaAssets((prev) => [...prev, ...unpacked.media]);
            currentMediaCount += unpacked.media.length;
          }
          if (unpacked.trimIssues.length > 0) {
            setTrimIssues((prev) => [...prev, ...unpacked.trimIssues]);
          }
          if (unpacked.warnings.length > 0) {
            errors.push(...unpacked.warnings);
          }
        } catch (err) {
          setZipStatus(null);
          errors.push(
            err instanceof Error
              ? `Could not extract "${file.name}": ${err.message}`
              : `Could not extract "${file.name}".`
          );
        }
        continue;
      }

      if (kind !== "text" && currentMediaCount >= limits.maxTotalItems) {
        errors.push(`Reached ${limits.label} limit of ${limits.maxTotalItems} media items.`);
        break;
      }

      if (kind === "text") {
        const raw = await file.text();
        const parsed = parseChatInput({
          rawContent: raw,
          sourceName: file.name,
        });
        if (parsed.messages.length === 0) {
          errors.push(`No readable messages found inside "${file.name}".`);
        } else {
          setMessages((prev) => [...prev, ...parsed.messages]);
          setChatSummaries((prev) => [...prev, parsed.summary]);
        }
        continue;
      }

      if (kind === "image") {
        const check = validateMediaAgainstTier(
          { kind: "image", sizeBytes: file.size },
          plan
        );
        if (!check.allowed) {
          errors.push(`"${file.name}": ${check.reason}`);
          continue;
        }
        const asset = await inspectImageFile(file);
        setMediaAssets((prev) => [...prev, asset]);
        currentMediaCount++;
        continue;
      }

      if (kind === "video") {
        const asset = await inspectVideoFile(file);
        const check = validateMediaAgainstTier(
          {
            kind: "video",
            sizeBytes: asset.sizeBytes,
            durationSec: asset.durationSec,
          },
          plan
        );
        if (!check.allowed) {
          setTrimIssues((prev) => [
            ...prev,
            {
              id: asset.id,
              asset,
              reason: check.reason || "Video exceeds tier limits.",
              canTrimToFree: Boolean(check.canTrimToFree),
            },
          ]);
        } else {
          setMediaAssets((prev) => [...prev, asset]);
          currentMediaCount++;
        }
      }
    }

    if (errors.length > 0) {
      setUploadErrors((prev) => [...prev, ...errors].slice(-6));
    }
  };

  const handleAddPastedMessages = () => {
    if (!pasteText.trim()) return;
    const parsed = parseChatInput({
      rawContent: pasteText,
      sourceName: "Pasted Conversation",
      platformHint: pastePlatform === "auto" ? undefined : pastePlatform,
    });
    if (parsed.messages.length > 0) {
      setMessages((prev) => [...prev, ...parsed.messages]);
      setChatSummaries((prev) => [...prev, parsed.summary]);
      setPasteText("");
      setUploadErrors([]);
    }
  };

  const handleAutoTrimVideo = (issueId: string) => {
    const found = trimIssues.find((t) => t.id === issueId);
    if (!found) return;
    const trimmedAsset: MediaAsset = {
      ...found.asset,
      trimStartSec: 0,
      trimEndSec: 120,
      durationSec: 120,
    };
    setMediaAssets((prev) => [...prev, trimmedAsset]);
    setTrimIssues((prev) => prev.filter((t) => t.id !== issueId));
  };

  const handleOverrideChapterMode = (chapterId: string, mode: AestheticMode) => {
    if (!analysis) return;
    const modeStyle: Record<
      AestheticMode,
      { bg: string; ink: string; accent: string; transition: "paper-fold" | "kinetic-whip" | "film-dissolve" }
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

    setAnalysis({
      ...analysis,
      chapters: analysis.chapters.map((ch) =>
        ch.id === chapterId
          ? {
              ...ch,
              dominantMode: mode,
              bgColor: modeStyle[mode].bg,
              inkColor: modeStyle[mode].ink,
              accentColor: modeStyle[mode].accent,
              transitionEffect: modeStyle[mode].transition,
            }
          : ch
      ),
    });
  };

  const handleRenderReel = async () => {
    if (!analysis) return;
    setIsRenderingReel(true);
    setReelProgress(4);
    setReelStatus("Initializing 9:16 timeline…");

    try {
      const result = await renderDownloadableReel({
        analysis,
        mediaAssets,
        plan,
        previewCanvas: reelCanvasRef.current,
        onProgress: (pct, label) => {
          setReelProgress(pct);
          setReelStatus(label);
        },
      });
      setRenderedReel(result);

      const png = await renderPosterPng(analysis, mediaAssets);
      if (png) setPosterUrl(png);
    } catch (err) {
      setReelStatus(
        err instanceof Error ? err.message : "Could not export reel in this browser."
      );
    } finally {
      setIsRenderingReel(false);
    }
  };

  return (
    <section
      id="studio"
      className="relative z-10 border-t border-white/10 bg-[#0B0B0D] pb-28 pt-20"
    >
      <div className="mx-auto max-w-7xl px-6">
        {/* Studio Header */}
        <div className="mb-10 flex flex-col justify-between gap-6 border-b border-white/10 pb-8 md:flex-row md:items-end">
          <div>
            <span className="font-mono-telemetry text-[11px] uppercase tracking-[0.22em] text-[#E8FF47]">
              Afterglow Interactive Studio
            </span>
            <h2 className="mt-2 font-serif-editorial text-4xl sm:text-5xl">
              Build your 2026 recap
            </h2>
          </div>

          <div className="flex flex-wrap items-center gap-3">
            {/* Tier Toggle */}
            <div className="inline-flex flex-wrap rounded-full border border-white/12 bg-[#14151A] p-1">
              {(["free", "pro", "admin"] as TierPlan[]).map((p) => (
                <button
                  key={p}
                  type="button"
                  onClick={() => onChangePlan(p)}
                  className={`rounded-full px-3.5 py-1.5 font-mono-telemetry text-[11px] uppercase transition ${
                    plan === p
                      ? "bg-[#E8FF47] font-bold text-[#0B0B0D]"
                      : "text-[#9B978E] hover:text-white"
                  }`}
                >
                  {p === "free"
                    ? "Free (100MB ZIP · 2m)"
                    : p === "pro"
                      ? "Pro (500MB ZIP · 10m)"
                      : "Admin (Unlimited)"}
                </button>
              ))}
            </div>

            <button
              type="button"
              onClick={handleLoadSample}
              className="inline-flex items-center gap-2 rounded-full border border-white/15 bg-white/[0.04] px-4 py-2 font-mono-telemetry text-xs text-[#F2EFE9] transition hover:border-[#E8FF47]/60 hover:text-[#E8FF47]"
            >
              <Sparkles className="h-3.5 w-3.5 text-[#E8FF47]" />
              Load 2026 Sample Pack
            </button>
          </div>
        </div>

        {/* Ingestion Grid */}
        <div className="grid gap-8 lg:grid-cols-12">
          {/* Left: Drop Zone + Uploaded Inventory */}
          <div className="space-y-6 lg:col-span-7">
            <div
              onDragOver={(e) => {
                e.preventDefault();
                setIsDragging(true);
              }}
              onDragLeave={() => setIsDragging(false)}
              onDrop={(e) => {
                e.preventDefault();
                setIsDragging(false);
                if (e.dataTransfer.files?.length) {
                  processFiles(e.dataTransfer.files);
                }
              }}
              onClick={() => fileInputRef.current?.click()}
              className={`group cursor-pointer rounded-3xl border border-dashed p-8 text-center transition-all ${
                isDragging
                  ? "border-[#E8FF47] bg-[#E8FF47]/[0.07]"
                  : "border-white/20 bg-[#121318] hover:border-white/40"
              }`}
            >
              <input
                ref={fileInputRef}
                type="file"
                multiple
                accept=".zip,.txt,.json,.csv,.md,image/*,video/mp4,video/webm,video/quicktime"
                className="hidden"
                onChange={(e) => {
                  if (e.target.files?.length) {
                    processFiles(e.target.files);
                    e.target.value = "";
                  }
                }}
              />
              <div className="mx-auto flex h-14 w-14 items-center justify-center rounded-2xl border border-white/15 bg-white/[0.04] text-[#E8FF47] transition-transform group-hover:-translate-y-1">
                <UploadCloud className="h-6 w-6" />
              </div>
              <h3 className="mt-4 font-display text-lg font-bold">
                Drop WhatsApp ZIPs, chats, photos, and videos here
              </h3>
              <p className="mx-auto mt-2 max-w-lg text-xs leading-relaxed text-[#9B978E]">
                Supports <span className="text-[#F2EFE9]">WhatsApp .zip / .txt</span>,{" "}
                <span className="text-[#F2EFE9]">Instagram / Facebook .json</span>,{" "}
                <span className="text-[#F2EFE9]">JPG/PNG/WebP</span>, and{" "}
                <span className="text-[#F2EFE9]">MP4/MOV/WebM</span> (
                <strong className="text-[#E8FF47]">
                  {Number.isFinite(limits.maxZipBytes)
                    ? `${Math.round(limits.maxZipBytes / (1024 * 1024))} MB ZIP · ${Math.round(
                        limits.maxVideoDurationSec / 60
                      )} min / ${Math.round(limits.maxVideoBytes / (1024 * 1024))} MB video`
                    : "Unlimited ZIP, size & video length"}
                </strong>{" "}
                on {limits.label}).
              </p>
            </div>

            {zipStatus && (
              <div className="flex items-center justify-between rounded-2xl border border-[#E8FF47]/25 bg-[#E8FF47]/[0.06] px-4 py-3 font-mono-telemetry text-xs text-[#E8FF47]">
                <span>{zipStatus}</span>
                <button
                  type="button"
                  onClick={() => setZipStatus(null)}
                  className="ml-3 text-white/60 hover:text-white"
                >
                  ×
                </button>
              </div>
            )}

            {/* Validation Errors */}
            {uploadErrors.length > 0 && (
              <div className="space-y-2 rounded-2xl border border-red-400/30 bg-red-500/10 p-4 text-xs text-red-200">
                {uploadErrors.map((err, i) => (
                  <div key={i} className="flex items-start gap-2">
                    <AlertTriangle className="mt-0.5 h-3.5 w-3.5 shrink-0 text-red-300" />
                    <span>{err}</span>
                  </div>
                ))}
              </div>
            )}

            {/* Video Free-Tier Duration / Size Action Cards */}
            {trimIssues.map((issue) => (
              <div
                key={issue.id}
                className="flex flex-col justify-between gap-4 rounded-2xl border border-[#D4A359]/40 bg-[#D4A359]/10 p-4 sm:flex-row sm:items-center"
              >
                <div className="text-xs">
                  <div className="font-semibold text-[#F2EFE9]">{issue.asset.name}</div>
                  <div className="mt-0.5 text-[#D4A359]">{issue.reason}</div>
                </div>
                <div className="flex flex-wrap gap-2">
                  {issue.canTrimToFree && (
                    <button
                      type="button"
                      onClick={() => handleAutoTrimVideo(issue.id)}
                      className="inline-flex items-center gap-1.5 rounded-full bg-[#E8FF47] px-3.5 py-1.5 font-mono-telemetry text-[11px] font-bold text-[#0B0B0D]"
                    >
                      <Scissors className="h-3.5 w-3.5" />
                      Auto-Trim to 2:00
                    </button>
                  )}
                  <button
                    type="button"
                    onClick={() => {
                      onChangePlan("pro");
                      setMediaAssets((prev) => [...prev, issue.asset]);
                      setTrimIssues((prev) => prev.filter((t) => t.id !== issue.id));
                    }}
                    className="rounded-full border border-white/25 px-3.5 py-1.5 font-mono-telemetry text-[11px] text-white hover:bg-white/10"
                  >
                    Switch to Season Pass
                  </button>
                </div>
              </div>
            ))}

            {/* Uploaded Inventory Chips */}
            {(chatSummaries.length > 0 || mediaAssets.length > 0) && (
              <div className="rounded-2xl border border-white/10 bg-[#121318] p-5">
                <div className="mb-4 flex items-center justify-between">
                  <span className="font-mono-telemetry text-xs uppercase tracking-wider text-[#9B978E]">
                    Loaded Archive ({messages.length.toLocaleString()} messages ·{" "}
                    {mediaAssets.length} media)
                  </span>
                  <button
                    type="button"
                    onClick={() => {
                      setMessages([]);
                      setChatSummaries([]);
                      setMediaAssets([]);
                      setTrimIssues([]);
                      setUploadErrors([]);
                      setZipStatus(null);
                      setAnalysis(null);
                      setRenderedReel(null);
                    }}
                    className="inline-flex items-center gap-1 text-xs text-[#9B978E] hover:text-red-300"
                  >
                    <Trash2 className="h-3.5 w-3.5" /> Clear
                  </button>
                </div>

                {/* Chat source pills */}
                {chatSummaries.length > 0 && (
                  <div className="mb-4 flex flex-wrap gap-2">
                    {chatSummaries.map((src) => (
                      <div
                        key={src.id}
                        className="inline-flex items-center gap-2 rounded-full border border-white/12 bg-white/[0.04] px-3 py-1.5 text-xs"
                      >
                        <FileText className="h-3.5 w-3.5 text-[#E8FF47]" />
                        <span className="font-medium">{src.name}</span>
                        <span className="font-mono-telemetry text-[10px] uppercase text-[#9B978E]">
                          {src.platform} · {src.messageCount} msgs
                        </span>
                      </div>
                    ))}
                  </div>
                )}

                {/* Media thumbnails */}
                {mediaAssets.length > 0 && (
                  <div className="grid grid-cols-3 gap-2.5 sm:grid-cols-5">
                    {mediaAssets.map((item) => (
                      <div
                        key={item.id}
                        className="group relative aspect-[4/5] overflow-hidden rounded-xl border border-white/10 bg-black"
                      >
                        {item.thumbnailUrl ? (
                          <img
                            src={item.thumbnailUrl}
                            alt={item.name}
                            className="h-full w-full object-cover"
                          />
                        ) : (
                          <div className="flex h-full items-center justify-center">
                            <Video className="h-5 w-5 text-[#9B978E]" />
                          </div>
                        )}
                        <div className="absolute inset-x-0 bottom-0 flex items-center justify-between bg-black/70 px-2 py-1 font-mono-telemetry text-[9px] text-white">
                          <span className="flex items-center gap-1">
                            {item.kind === "video" ? (
                              <Video className="h-2.5 w-2.5 text-[#E8FF47]" />
                            ) : (
                              <ImageIcon className="h-2.5 w-2.5 text-[#C86D4A]" />
                            )}
                            {item.durationSec
                              ? formatDuration(item.durationSec)
                              : formatBytes(item.sizeBytes)}
                          </span>
                          <button
                            type="button"
                            aria-label={`Remove ${item.name}`}
                            onClick={() =>
                              setMediaAssets((prev) => prev.filter((m) => m.id !== item.id))
                            }
                            className="text-white/60 hover:text-red-400"
                          >
                            ×
                          </button>
                        </div>
                      </div>
                    ))}
                  </div>
                )}
              </div>
            )}
          </div>

          {/* Right: Paste Messages + Reflection Prompt + Generate Trigger */}
          <div className="space-y-5 lg:col-span-5">
            <div className="rounded-3xl border border-white/10 bg-[#121318] p-6">
              <div className="mb-3 flex items-center justify-between">
                <span className="inline-flex items-center gap-2 font-mono-telemetry text-[11px] uppercase tracking-wider text-[#9B978E]">
                  <MessageSquarePlus className="h-3.5 w-3.5 text-[#C86D4A]" />
                  Paste Any Chat or Messages
                </span>
                <select
                  aria-label="Chat platform format"
                  value={pastePlatform}
                  onChange={(e) =>
                    setPastePlatform(e.target.value as ChatPlatform | "auto")
                  }
                  className="rounded-lg border border-white/12 bg-[#0B0B0D] px-2.5 py-1 font-mono-telemetry text-[11px] text-[#F2EFE9]"
                >
                  <option value="auto">Auto-Detect</option>
                  <option value="whatsapp">WhatsApp</option>
                  <option value="instagram">Instagram</option>
                  <option value="facebook">Facebook</option>
                  <option value="messages">Normal Text / SMS</option>
                </select>
              </div>

              <textarea
                rows={4}
                value={pasteText}
                onChange={(e) => setPasteText(e.target.value)}
                placeholder="Paste a WhatsApp export snippet, Instagram JSON, or everyday texts/notes..."
                className="w-full rounded-xl border border-white/10 bg-[#0B0B0D] p-3 text-xs leading-relaxed text-[#F2EFE9] placeholder:text-[#9B978E]/60 focus:border-[#E8FF47]/60 focus:outline-none"
              />

              <button
                type="button"
                onClick={handleAddPastedMessages}
                disabled={!pasteText.trim()}
                className="mt-3 w-full rounded-xl border border-white/15 bg-white/[0.04] py-2 font-mono-telemetry text-xs uppercase tracking-wider text-[#F2EFE9] transition hover:border-white/35 disabled:opacity-40"
              >
                + Parse &amp; Add Messages
              </button>
            </div>

            <div className="rounded-3xl border border-white/10 bg-[#121318] p-6">
              <label
                htmlFor="year-note"
                className="block font-mono-telemetry text-[11px] uppercase tracking-wider text-[#9B978E]"
              >
                Optional Director&apos;s Note
              </label>
              <input
                id="year-note"
                type="text"
                value={userNote}
                onChange={(e) => setUserNote(e.target.value)}
                placeholder="e.g. Left my comfort zone, moved cities, kept good people close"
                className="mt-2.5 w-full rounded-xl border border-white/10 bg-[#0B0B0D] px-3.5 py-2.5 text-xs text-[#F2EFE9] placeholder:text-[#9B978E]/60 focus:border-[#E8FF47]/60 focus:outline-none"
              />

              <button
                type="button"
                disabled={isDeveloping}
                onClick={() => runAnalysis(messages, mediaAssets, userNote)}
                className="mt-5 flex w-full items-center justify-center gap-2.5 rounded-full bg-[#E8FF47] px-6 py-4 text-sm font-bold text-[#0B0B0D] transition hover:brightness-95 disabled:opacity-60"
              >
                {isDeveloping ? (
                  <>
                    <Loader2 className="h-4 w-4 animate-spin" />
                    Developing Your Year…
                  </>
                ) : (
                  <>
                    <Layers className="h-4 w-4" />
                    Analyze &amp; Build Adaptive Recap
                  </>
                )}
              </button>
            </div>
          </div>
        </div>

        {/* DEVELOPING SEQUENCE */}
        <AnimatePresence>
          {isDeveloping && (
            <motion.div
              initial={{ opacity: 0, y: 12 }}
              animate={{ opacity: 1, y: 0 }}
              exit={{ opacity: 0 }}
              className="mt-10 rounded-3xl border border-[#E8FF47]/30 bg-[#14151B] p-8 text-center"
            >
              <Loader2 className="mx-auto h-7 w-7 animate-spin text-[#E8FF47]" />
              <p className="mt-3 font-serif-editorial text-2xl">{developingStep}</p>
            </motion.div>
          )}
        </AnimatePresence>

        {/* GENERATED OUTPUT STAGE */}
        {analysis && !isDeveloping && (
          <motion.div
            initial={{ opacity: 0, y: 20 }}
            animate={{ opacity: 1, y: 0 }}
            transition={{ duration: 0.55, ease: [0.16, 1, 0.3, 1] }}
            className="mt-14 space-y-8 border-t border-white/10 pt-12"
          >
            {/* Mood Blend Summary Banner */}
            <div className="flex flex-col justify-between gap-6 rounded-3xl border border-white/12 bg-[#131419] p-6 md:flex-row md:items-center">
              <div>
                <div className="flex items-center gap-2 font-mono-telemetry text-[11px] uppercase tracking-widest text-[#E8FF47]">
                  <CheckCircle2 className="h-3.5 w-3.5" />
                  Analysis Complete · {analysis.archetype}
                </div>
                <h3 className="mt-1 font-serif-editorial text-3xl sm:text-4xl">
                  {analysis.headline}
                </h3>
                <p className="mt-1 text-xs text-[#9B978E]">{analysis.archetypeSummary}</p>
              </div>

              {/* Blend Bar */}
              <div className="w-full max-w-xs space-y-2">
                <div className="flex justify-between font-mono-telemetry text-[10px] uppercase">
                  <span className="text-[#C86D4A]">
                    Scrapbook {analysis.overallBlend.scrapbook}%
                  </span>
                  <span className="text-[#E8FF47]">
                    Kinetic {analysis.overallBlend.kinetic}%
                  </span>
                  <span className="text-[#D4A359]">
                    Cinema {analysis.overallBlend.cinema}%
                  </span>
                </div>
                <div className="flex h-2.5 overflow-hidden rounded-full bg-white/10">
                  <div
                    style={{ width: `${analysis.overallBlend.scrapbook}%` }}
                    className="bg-[#C86D4A]"
                  />
                  <div
                    style={{ width: `${analysis.overallBlend.kinetic}%` }}
                    className="bg-[#E8FF47]"
                  />
                  <div
                    style={{ width: `${analysis.overallBlend.cinema}%` }}
                    className="bg-[#D4A359]"
                  />
                </div>
              </div>
            </div>

            {/* Result Tabs */}
            <div className="flex flex-wrap gap-2 border-b border-white/10 pb-4">
              <button
                type="button"
                onClick={() => setActiveTab("story")}
                className={`inline-flex items-center gap-2 rounded-full px-5 py-2.5 text-xs font-semibold transition ${
                  activeTab === "story"
                    ? "bg-[#F2EFE9] text-[#0B0B0D]"
                    : "border border-white/12 text-[#9B978E] hover:text-white"
                }`}
              >
                <Sparkles className="h-3.5 w-3.5" />
                Interactive Web Story
              </button>
              <button
                type="button"
                onClick={() => setActiveTab("reel")}
                className={`inline-flex items-center gap-2 rounded-full px-5 py-2.5 text-xs font-semibold transition ${
                  activeTab === "reel"
                    ? "bg-[#E8FF47] text-[#0B0B0D]"
                    : "border border-white/12 text-[#9B978E] hover:text-white"
                }`}
              >
                <Film className="h-3.5 w-3.5" />
                9:16 Video Reel &amp; Poster Export
              </button>
              <button
                type="button"
                onClick={() => setActiveTab("telemetry")}
                className={`inline-flex items-center gap-2 rounded-full px-5 py-2.5 text-xs font-semibold transition ${
                  activeTab === "telemetry"
                    ? "bg-[#F2EFE9] text-[#0B0B0D]"
                    : "border border-white/12 text-[#9B978E] hover:text-white"
                }`}
              >
                <BarChart3 className="h-3.5 w-3.5" />
                Year Telemetry
              </button>
            </div>

            {/* TAB 1: WEB STORY */}
            {activeTab === "story" && (
              <WebStoryPlayer
                analysis={analysis}
                mediaAssets={mediaAssets}
                onOverrideChapterMode={handleOverrideChapterMode}
                onJumpToExport={() => setActiveTab("reel")}
              />
            )}

            {/* TAB 2: VIDEO REEL EXPORTER */}
            {activeTab === "reel" && (
              <div className="grid items-start gap-8 lg:grid-cols-12">
                <div className="lg:col-span-5">
                  <div className="mx-auto max-w-[340px] overflow-hidden rounded-[2rem] border border-white/15 bg-black p-3 shadow-2xl">
                    {renderedReel ? (
                      <video
                        src={renderedReel.url}
                        controls
                        playsInline
                        className="aspect-[9/16] w-full rounded-2xl bg-black object-cover"
                      />
                    ) : (
                      <canvas
                        ref={reelCanvasRef}
                        width={limits.exportResolution.width}
                        height={limits.exportResolution.height}
                        className="aspect-[9/16] w-full rounded-2xl bg-[#0B0C10]"
                      />
                    )}
                  </div>
                </div>

                <div className="space-y-6 lg:col-span-7">
                  <div className="rounded-3xl border border-white/10 bg-[#131418] p-7">
                    <span className="font-mono-telemetry text-[11px] uppercase tracking-widest text-[#E8FF47]">
                      9:16 Cut &amp; Audio Engine · {limits.exportResolution.label}
                    </span>
                    <h3 className="mt-2 font-serif-editorial text-3xl">
                      Downloadable Edited Year Reel
                    </h3>
                    <p className="mt-2 text-sm leading-relaxed text-[#9B978E]">
                      Synthesizes your uploaded clips, Ken Burns photo pans, Scrapbook/Kinetic/Cinema
                      transitions, chat quotes, and a matching Web Audio score into a single
                      downloadable video file.
                    </p>

                    {isRenderingReel && (
                      <div className="mt-6 space-y-2">
                        <div className="flex justify-between font-mono-telemetry text-xs">
                          <span className="text-[#E8FF47]">{reelStatus}</span>
                          <span>{reelProgress}%</span>
                        </div>
                        <div className="h-2 overflow-hidden rounded-full bg-white/10">
                          <div
                            style={{ width: `${reelProgress}%` }}
                            className="h-full bg-[#E8FF47] transition-all duration-150"
                          />
                        </div>
                      </div>
                    )}

                    <div className="mt-6 flex flex-wrap gap-3">
                      <button
                        type="button"
                        disabled={isRenderingReel}
                        onClick={handleRenderReel}
                        className="inline-flex items-center gap-2.5 rounded-full bg-[#E8FF47] px-6 py-3.5 text-sm font-bold text-[#0B0B0D] transition hover:brightness-95 disabled:opacity-60"
                      >
                        {isRenderingReel ? (
                          <>
                            <Loader2 className="h-4 w-4 animate-spin" />
                            Cutting &amp; Mixing Reel…
                          </>
                        ) : (
                          <>
                            <Film className="h-4 w-4" />
                            {renderedReel ? "Re-Render Video Reel" : "Render 9:16 Video Reel"}
                          </>
                        )}
                      </button>

                      {renderedReel && (
                        <a
                          href={renderedReel.url}
                          download={`afterglow-${analysis.year}-reel.${renderedReel.extension}`}
                          className="inline-flex items-center gap-2 rounded-full bg-[#F2EFE9] px-6 py-3.5 text-sm font-bold text-[#0B0B0D] transition hover:bg-white"
                        >
                          <Download className="h-4 w-4" />
                          Download .{renderedReel.extension.toUpperCase()} Reel (
                          {formatBytes(renderedReel.blob.size)})
                        </a>
                      )}
                    </div>

                    {posterUrl && (
                      <div className="mt-8 flex flex-col items-start gap-5 border-t border-white/10 pt-6 sm:flex-row sm:items-center">
                        <img
                          src={posterUrl}
                          alt="2026 Archive Poster"
                          className="h-36 w-28 rounded-xl border border-white/15 object-cover"
                        />
                        <div>
                          <div className="font-display text-base font-bold">
                            Archive Receipt Poster (.PNG)
                          </div>
                          <p className="mt-1 text-xs text-[#9B978E]">
                            High-res 1080×1350 editorial summary card ready for Instagram, X, or
                            WhatsApp Status.
                          </p>
                          <a
                            href={posterUrl}
                            download={`afterglow-${analysis.year}-poster.png`}
                            className="mt-3 inline-flex items-center gap-2 rounded-full border border-white/20 px-4 py-2 font-mono-telemetry text-xs text-white hover:border-[#E8FF47] hover:text-[#E8FF47]"
                          >
                            <Download className="h-3.5 w-3.5" />
                            Download Poster PNG
                          </a>
                        </div>
                      </div>
                    )}
                  </div>
                </div>
              </div>
            )}

            {/* TAB 3: YEAR TELEMETRY */}
            {activeTab === "telemetry" && (
              <div className="grid gap-6 md:grid-cols-3">
                <div className="rounded-3xl border border-white/10 bg-[#131418] p-6">
                  <span className="font-mono-telemetry text-[11px] uppercase text-[#9B978E]">
                    Rhythm &amp; Velocity
                  </span>
                  <div className="mt-4 space-y-3 font-mono-telemetry text-xs">
                    <div className="flex justify-between border-b border-white/10 pb-2">
                      <span className="text-[#9B978E]">Peak Month</span>
                      <span className="text-[#E8FF47]">{analysis.stats.peakMonth}</span>
                    </div>
                    <div className="flex justify-between border-b border-white/10 pb-2">
                      <span className="text-[#9B978E]">Peak Hour</span>
                      <span>{analysis.stats.peakHourLabel}</span>
                    </div>
                    <div className="flex justify-between border-b border-white/10 pb-2">
                      <span className="text-[#9B978E]">Active Days</span>
                      <span>{analysis.stats.activeDays}</span>
                    </div>
                    <div className="flex justify-between">
                      <span className="text-[#9B978E]">Longest Streak</span>
                      <span>{analysis.stats.longestStreakDays} days</span>
                    </div>
                  </div>
                </div>

                <div className="rounded-3xl border border-white/10 bg-[#131418] p-6">
                  <span className="font-mono-telemetry text-[11px] uppercase text-[#9B978E]">
                    Top Voices &amp; Signals
                  </span>
                  <div className="mt-4 space-y-2.5 text-xs">
                    {analysis.stats.topSenders.map((s) => (
                      <div key={s.name} className="flex justify-between">
                        <span>{s.name}</span>
                        <span className="font-mono-telemetry text-[#9B978E]">
                          {s.count} msgs
                        </span>
                      </div>
                    ))}
                  </div>
                  {analysis.stats.topWords.length > 0 && (
                    <div className="mt-5 flex flex-wrap gap-1.5">
                      {analysis.stats.topWords.map((w) => (
                        <span
                          key={w.word}
                          className="rounded-full border border-white/12 px-2.5 py-1 font-mono-telemetry text-[10px] text-[#F2EFE9]"
                        >
                          {w.word} ({w.count})
                        </span>
                      ))}
                    </div>
                  )}
                </div>

                <div className="rounded-3xl border border-white/10 bg-[#131418] p-6">
                  <span className="font-mono-telemetry text-[11px] uppercase text-[#9B978E]">
                    Extracted Color Signature
                  </span>
                  <div className="mt-4 grid grid-cols-5 gap-2">
                    {analysis.palette.map((hex, i) => (
                      <div key={`${hex}-${i}`} className="space-y-1.5 text-center">
                        <div
                          className="h-16 rounded-xl border border-white/15"
                          style={{ backgroundColor: hex }}
                        />
                        <span className="block font-mono-telemetry text-[9px] text-[#9B978E]">
                          {hex}
                        </span>
                      </div>
                    ))}
                  </div>
                  {analysis.stats.topEmojis.length > 0 && (
                    <div className="mt-5 flex items-center gap-3 text-xl">
                      {analysis.stats.topEmojis.map((e) => (
                        <span key={e.emoji} title={`${e.count} uses`}>
                          {e.emoji}
                        </span>
                      ))}
                    </div>
                  )}
                </div>
              </div>
            )}
          </motion.div>
        )}
      </div>
    </section>
  );
}
