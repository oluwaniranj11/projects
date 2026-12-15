"use client";

import { useEffect, useState } from "react";
import { AnimatePresence, motion } from "framer-motion";
import {
  ChevronLeft,
  ChevronRight,
  Film,
  Pause,
  Play,
  SlidersHorizontal,
} from "lucide-react";
import type {
  AestheticMode,
  ChapterSlide,
  MediaAsset,
  YearAnalysis,
} from "@/types/recap";

interface WebStoryPlayerProps {
  analysis: YearAnalysis;
  mediaAssets: MediaAsset[];
  onOverrideChapterMode: (chapterId: string, mode: AestheticMode) => void;
  onJumpToExport: () => void;
}

export function WebStoryPlayer({
  analysis,
  mediaAssets,
  onOverrideChapterMode,
  onJumpToExport,
}: WebStoryPlayerProps) {
  const [currentIdx, setCurrentIdx] = useState(0);
  const [isPlaying, setIsPlaying] = useState(true);
  const [progress, setProgress] = useState(0);

  const chapters = analysis.chapters;
  const active: ChapterSlide | undefined = chapters[currentIdx];

  useEffect(() => {
    setCurrentIdx(0);
    setProgress(0);
  }, [analysis.id]);

  // Auto-advance timer
  useEffect(() => {
    if (!isPlaying || !active) return;

    const durationMs = active.durationSec * 1000;
    const tickMs = 50;
    const step = (tickMs / durationMs) * 100;

    const timer = setInterval(() => {
      setProgress((prev) => {
        if (prev + step >= 100) {
          setCurrentIdx((idx) => (idx + 1) % chapters.length);
          return 0;
        }
        return prev + step;
      });
    }, tickMs);

    return () => clearInterval(timer);
  }, [isPlaying, active, chapters.length]);

  // Keyboard navigation
  useEffect(() => {
    const onKey = (e: KeyboardEvent) => {
      if (e.target instanceof HTMLInputElement || e.target instanceof HTMLTextAreaElement) {
        return;
      }
      if (e.key === "ArrowRight") {
        setCurrentIdx((i) => (i + 1) % chapters.length);
        setProgress(0);
      } else if (e.key === "ArrowLeft") {
        setCurrentIdx((i) => (i - 1 + chapters.length) % chapters.length);
        setProgress(0);
      } else if (e.key === " ") {
        e.preventDefault();
        setIsPlaying((p) => !p);
      }
    };
    window.addEventListener("keydown", onKey);
    return () => window.removeEventListener("keydown", onKey);
  }, [chapters.length]);

  if (!active) return null;

  const activeMedia = active.mediaIds
    .map((id) => mediaAssets.find((m) => m.id === id))
    .filter((m): m is MediaAsset => Boolean(m));
  const primaryMedia = activeMedia[0];

  const goTo = (idx: number) => {
    setCurrentIdx(((idx % chapters.length) + chapters.length) % chapters.length);
    setProgress(0);
  };

  return (
    <div className="grid items-start gap-8 lg:grid-cols-12">
      {/* Left: 9:16 Interactive Story Stage */}
      <div className="lg:col-span-6">
        <div className="relative mx-auto w-full max-w-[390px]">
          <AnimatePresence mode="wait">
            <motion.div
              key={`${active.id}-${active.dominantMode}`}
              initial={{ opacity: 0, scale: 0.985, y: 10 }}
              animate={{ opacity: 1, scale: 1, y: 0 }}
              exit={{ opacity: 0, scale: 0.99, y: -8 }}
              transition={{ duration: 0.42, ease: [0.16, 1, 0.3, 1] }}
              style={{
                backgroundColor: active.bgColor,
                color: active.inkColor,
              }}
              className="relative aspect-[9/16] overflow-hidden rounded-[2rem] border border-white/15 p-5 shadow-2xl select-none"
            >
              {/* Story Progress Bars */}
              <div className="relative z-20 mb-4 grid grid-cols-6 gap-1.5">
                {chapters.map((ch, idx) => (
                  <button
                    key={ch.id}
                    type="button"
                    aria-label={`Jump to chapter ${idx + 1}`}
                    onClick={() => goTo(idx)}
                    className="h-1 overflow-hidden rounded-full bg-current/20"
                  >
                    <div
                      className="h-full transition-[width] duration-75"
                      style={{
                        backgroundColor: active.accentColor,
                        width:
                          idx < currentIdx
                            ? "100%"
                            : idx === currentIdx
                              ? `${progress}%`
                              : "0%",
                      }}
                    />
                  </button>
                ))}
              </div>

              {/* Top Controls Bar */}
              <div className="relative z-20 mb-4 flex items-center justify-between font-mono-telemetry text-[10px] uppercase tracking-wider">
                <span
                  className="rounded-full px-2.5 py-1 font-semibold"
                  style={{
                    backgroundColor: `${active.accentColor}22`,
                    color: active.accentColor,
                  }}
                >
                  {active.dominantMode} · {active.blendWeights[active.dominantMode]}%
                </span>

                <div className="flex items-center gap-2">
                  <button
                    type="button"
                    aria-label={isPlaying ? "Pause story" : "Play story"}
                    onClick={() => setIsPlaying((p) => !p)}
                    className="rounded-full border border-current/20 p-1.5 backdrop-blur-sm transition hover:border-current/50"
                  >
                    {isPlaying ? (
                      <Pause className="h-3.5 w-3.5" />
                    ) : (
                      <Play className="h-3.5 w-3.5" />
                    )}
                  </button>
                </div>
              </div>

              {/* Tap Zones for Previous / Next */}
              <button
                type="button"
                aria-label="Previous slide"
                onClick={() => goTo(currentIdx - 1)}
                className="absolute inset-y-16 left-0 z-10 w-1/4 cursor-w-resize"
              />
              <button
                type="button"
                aria-label="Next slide"
                onClick={() => goTo(currentIdx + 1)}
                className="absolute inset-y-16 right-0 z-10 w-1/4 cursor-e-resize"
              />

              {/* Visual Media Window — Adapts to Scrapbook / Kinetic / Cinema */}
              <div className="relative mb-5">
                {active.dominantMode === "scrapbook" && (
                  <div className="relative mx-auto w-[92%] -rotate-1 bg-white p-2.5 pb-6 shadow-xl">
                    <div className="mx-auto -mt-4 mb-2 h-3.5 w-16 bg-[#DAC6A5]/85" />
                    <div className="relative aspect-[4/4.2] overflow-hidden bg-[#EAE1D3]">
                      {primaryMedia ? (
                        primaryMedia.kind === "video" ? (
                          <video
                            src={primaryMedia.url}
                            autoPlay
                            muted
                            loop
                            playsInline
                            className="h-full w-full object-cover"
                          />
                        ) : (
                          <motion.img
                            src={primaryMedia.url}
                            alt={primaryMedia.name}
                            initial={{ scale: 1.08 }}
                            animate={{ scale: 1 }}
                            transition={{ duration: 4, ease: "easeOut" }}
                            className="h-full w-full object-cover"
                          />
                        )
                      ) : (
                        <div
                          className="h-full w-full"
                          style={{
                            background: `linear-gradient(135deg, ${active.accentColor}, #EADBC8)`,
                          }}
                        />
                      )}
                    </div>
                    <p className="mt-2 font-serif-editorial text-xs italic text-[#4A4138]">
                      {active.eyebrow}
                    </p>
                  </div>
                )}

                {active.dominantMode === "kinetic" && (
                  <div className="relative overflow-hidden rounded-2xl border border-white/15 bg-[#191B22]">
                    <div className="flex items-center justify-between px-3 py-2 font-mono-telemetry text-[10px] text-[#E8FF47]">
                      <span>{active.eyebrow}</span>
                      <span>CH.0{active.index + 1}</span>
                    </div>
                    <div className="relative aspect-[4/3.8] overflow-hidden">
                      {primaryMedia ? (
                        primaryMedia.kind === "video" ? (
                          <video
                            src={primaryMedia.url}
                            autoPlay
                            muted
                            loop
                            playsInline
                            className="h-full w-full object-cover"
                          />
                        ) : (
                          <motion.img
                            src={primaryMedia.url}
                            alt={primaryMedia.name}
                            initial={{ scale: 1 }}
                            animate={{ scale: 1.09 }}
                            transition={{ duration: 4, ease: "easeInOut" }}
                            className="h-full w-full object-cover"
                          />
                        )
                      ) : (
                        <div
                          className="h-full w-full"
                          style={{
                            background: `radial-gradient(circle at top right, ${active.accentColor}, #14151A)`,
                          }}
                        />
                      )}
                    </div>
                    <motion.div
                      initial={{ scaleX: 0 }}
                      animate={{ scaleX: 1 }}
                      transition={{ duration: 0.65, ease: [0.16, 1, 0.3, 1] }}
                      style={{ backgroundColor: active.accentColor }}
                      className="h-1.5 origin-left"
                    />
                  </div>
                )}

                {active.dominantMode === "cinema" && (
                  <div className="relative bg-black py-3">
                    <div className="mb-1.5 flex justify-between px-2 font-mono-telemetry text-[9px] tracking-widest text-[#D4A359]/80">
                      <span>24FPS // {active.eyebrow}</span>
                      <span>0{active.index + 1} / 06</span>
                    </div>
                    <div className="relative aspect-[16/11] overflow-hidden border-y border-[#D4A359]/40">
                      {primaryMedia ? (
                        primaryMedia.kind === "video" ? (
                          <video
                            src={primaryMedia.url}
                            autoPlay
                            muted
                            loop
                            playsInline
                            className="h-full w-full object-cover"
                          />
                        ) : (
                          <motion.img
                            src={primaryMedia.url}
                            alt={primaryMedia.name}
                            initial={{ scale: 1.02 }}
                            animate={{ scale: 1.1 }}
                            transition={{ duration: 5, ease: "linear" }}
                            className="h-full w-full object-cover"
                          />
                        )
                      ) : (
                        <div className="h-full w-full bg-gradient-to-b from-[#1F2736] to-[#08090C]" />
                      )}
                      <div className="pointer-events-none absolute inset-0 bg-gradient-to-t from-black/70 via-transparent to-black/35" />
                    </div>
                  </div>
                )}
              </div>

              {/* Typography & Chat Quote */}
              <div className="relative z-20 space-y-2.5">
                <h3
                  className={`text-2xl leading-[1.08] ${
                    active.dominantMode === "kinetic"
                      ? "font-display font-extrabold uppercase tracking-tight"
                      : "font-serif-editorial"
                  }`}
                >
                  {active.title}
                </h3>

                {active.quote ? (
                  <div className="rounded-xl border border-current/15 bg-current/[0.04] p-3">
                    <p className="text-xs leading-relaxed opacity-90">
                      &ldquo;{active.quote.text}&rdquo;
                    </p>
                    <p
                      className="mt-1.5 font-mono-telemetry text-[10px] uppercase"
                      style={{ color: active.accentColor }}
                    >
                      — {active.quote.author} · {active.quote.platform} ·{" "}
                      {active.quote.dateLabel}
                    </p>
                  </div>
                ) : (
                  <p className="text-xs leading-relaxed opacity-80">{active.narrative}</p>
                )}
              </div>

              {/* Bottom Stat Strip */}
              {active.statValue && (
                <div className="absolute inset-x-5 bottom-4 flex items-center justify-between border-t border-current/15 pt-2.5 font-mono-telemetry text-[10px]">
                  <span className="opacity-60">{active.statLabel}</span>
                  <span style={{ color: active.accentColor }} className="font-semibold">
                    {active.statValue}
                  </span>
                </div>
              )}
            </motion.div>
          </AnimatePresence>

          {/* Under-player Prev/Next Controls */}
          <div className="mt-4 flex items-center justify-between">
            <button
              type="button"
              onClick={() => goTo(currentIdx - 1)}
              className="inline-flex items-center gap-1.5 rounded-full border border-white/15 px-4 py-2 text-xs text-[#F2EFE9] transition hover:border-white/35"
            >
              <ChevronLeft className="h-4 w-4" />
              Prev
            </button>
            <span className="font-mono-telemetry text-xs text-[#9B978E]">
              Chapter {currentIdx + 1} of {chapters.length}
            </span>
            <button
              type="button"
              onClick={() => goTo(currentIdx + 1)}
              className="inline-flex items-center gap-1.5 rounded-full border border-white/15 px-4 py-2 text-xs text-[#F2EFE9] transition hover:border-white/35"
            >
              Next
              <ChevronRight className="h-4 w-4" />
            </button>
          </div>
        </div>
      </div>

      {/* Right: Chapter Director & Aesthetic Override Controls */}
      <div className="space-y-6 lg:col-span-6">
        <div className="rounded-3xl border border-white/10 bg-[#131418] p-6">
          <div className="flex items-center justify-between">
            <div>
              <span className="font-mono-telemetry text-[11px] uppercase tracking-widest text-[#9B978E]">
                Story Director · Chapter {currentIdx + 1}
              </span>
              <h3 className="mt-1 font-serif-editorial text-3xl">{active.title}</h3>
            </div>
            <SlidersHorizontal className="h-5 w-5 text-[#9B978E]" />
          </div>

          <p className="mt-3 text-sm leading-relaxed text-[#9B978E]">{active.narrative}</p>

          {/* Override this chapter's aesthetic mode */}
          <div className="mt-6">
            <span className="font-mono-telemetry text-[11px] uppercase tracking-wider text-[#9B978E]">
              Chapter Lens (AI Auto-Detected:{" "}
              <strong className="text-white">{active.dominantMode}</strong>)
            </span>
            <div className="mt-2.5 grid grid-cols-3 gap-2">
              {(["scrapbook", "kinetic", "cinema"] as AestheticMode[]).map((mode) => (
                <button
                  key={mode}
                  type="button"
                  onClick={() => onOverrideChapterMode(active.id, mode)}
                  className={`rounded-xl border px-3 py-2.5 font-mono-telemetry text-xs uppercase transition ${
                    active.dominantMode === mode
                      ? "border-[#E8FF47] bg-[#E8FF47]/15 text-[#E8FF47]"
                      : "border-white/10 bg-white/[0.02] text-[#9B978E] hover:border-white/25 hover:text-white"
                  }`}
                >
                  {mode}
                </button>
              ))}
            </div>
          </div>

          {/* Chapter Navigator List */}
          <div className="mt-6 space-y-2">
            <span className="font-mono-telemetry text-[11px] uppercase tracking-wider text-[#9B978E]">
              All Chapters
            </span>
            <div className="grid gap-2">
              {chapters.map((ch, idx) => (
                <button
                  key={ch.id}
                  type="button"
                  onClick={() => goTo(idx)}
                  className={`flex items-center justify-between rounded-xl border px-4 py-2.5 text-left transition ${
                    idx === currentIdx
                      ? "border-white/30 bg-white/[0.07]"
                      : "border-white/8 bg-transparent hover:border-white/20"
                  }`}
                >
                  <div>
                    <div className="font-mono-telemetry text-[10px] text-[#9B978E]">
                      {ch.eyebrow}
                    </div>
                    <div className="text-sm font-medium text-[#F2EFE9]">{ch.title}</div>
                  </div>
                  <span
                    className="rounded-full px-2.5 py-0.5 font-mono-telemetry text-[10px] uppercase"
                    style={{
                      backgroundColor: `${ch.accentColor}20`,
                      color: ch.accentColor,
                    }}
                  >
                    {ch.dominantMode}
                  </span>
                </button>
              ))}
            </div>
          </div>

          <button
            type="button"
            onClick={onJumpToExport}
            className="mt-6 flex w-full items-center justify-center gap-2.5 rounded-full bg-[#E8FF47] px-6 py-3.5 text-sm font-bold text-[#0B0B0D] transition hover:brightness-95"
          >
            <Film className="h-4 w-4" />
            Render &amp; Download 9:16 Video Reel
          </button>
        </div>
      </div>
    </div>
  );
}
