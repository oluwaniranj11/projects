"use client";

import { useEffect, useRef, useState } from "react";
import gsap from "gsap";
import { ScrollTrigger } from "gsap/ScrollTrigger";
import { motion, AnimatePresence } from "framer-motion";
import {
  ArrowDownRight,
  Film,
  Lock,
  MessageSquareText,
  Sparkles,
  Upload,
  Video,
  Zap,
} from "lucide-react";
import type { AestheticMode, TierPlan } from "@/types/recap";

gsap.registerPlugin(ScrollTrigger);

interface EditorialHomepageProps {
  onEnterStudio: (loadSample?: boolean) => void;
  selectedPlan: TierPlan;
  onSelectPlan: (plan: TierPlan) => void;
}

const LENS_DATA: Record<
  AestheticMode,
  {
    code: string;
    label: string;
    tone: string;
    headline: string;
    quote: string;
    source: string;
    statLabel: string;
    statValue: string;
    bg: string;
    ink: string;
    accent: string;
    cardStyle: string;
  }
> = {
  scrapbook: {
    code: "01",
    label: "Scrapbook",
    tone: "Nostalgic · Tactile · Warm",
    headline: "Morning Coffee & Lisbon Sunsets",
    quote:
      "Remember that handwritten list we made on the train? Already crossed off two.",
    source: "WHATSAPP · FEB 18",
    statLabel: "WARMTH INDEX",
    statValue: "68% NOSTALGIC",
    bg: "#F4EFE6",
    ink: "#1E1B18",
    accent: "#C86D4A",
    cardStyle: "rotate-[-1.5deg] border border-[#1E1B18]/15 shadow-2xl",
  },
  kinetic: {
    code: "02",
    label: "Bold Kinetic",
    tone: "Electric · High-Velocity · Sharp",
    headline: "August Hit Full Velocity",
    quote: "Flights booked!! Three cities, two launches, zero wasted weekends.",
    source: "INSTAGRAM DM · AUG 21",
    statLabel: "PEAK STREAK",
    statValue: "14 DAYS NONSTOP",
    bg: "#121318",
    ink: "#F7F6F2",
    accent: "#E8FF47",
    cardStyle: "border border-[#E8FF47]/40 shadow-[0_24px_80px_rgba(232,255,71,0.12)]",
  },
  cinema: {
    code: "03",
    label: "Cinema",
    tone: "Reflective · Filmic · Unhurried",
    headline: "Everything Shifted After Midnight",
    quote: "Late-night walk home. Quiet streets, heavy rain, clearest mind all year.",
    source: "NOTES · SEP 17",
    statLabel: "24FPS // TIME",
    statValue: "11:48 PM PEAK",
    bg: "#090A0D",
    ink: "#EAE6DF",
    accent: "#D4A359",
    cardStyle: "border border-[#D4A359]/30 shadow-[0_24px_80px_rgba(0,0,0,0.75)]",
  },
};

export function EditorialHomepage({
  onEnterStudio,
  selectedPlan,
  onSelectPlan,
}: EditorialHomepageProps) {
  const rootRef = useRef<HTMLDivElement>(null);
  const scrollyRef = useRef<HTMLDivElement>(null);

  const [activeLens, setActiveLens] = useState<AestheticMode>("cinema");
  const [scrollStage, setScrollStage] = useState<number>(0);
  const [blendRatio, setBlendRatio] = useState<number>(50); // interactive slider 0..100

  useEffect(() => {
    const ctx = gsap.context(() => {
      const prefersReduced = window.matchMedia("(prefers-reduced-motion: reduce)").matches;
      if (prefersReduced) return;

      // Masked headline line reveal on initial load
      gsap.fromTo(
        ".hero-reveal-line",
        { yPercent: 110, opacity: 0 },
        {
          yPercent: 0,
          opacity: 1,
          duration: 1.05,
          stagger: 0.1,
          ease: "power4.out",
          clearProps: "transform",
        }
      );

      gsap.fromTo(
        ".hero-fade-in",
        { y: 20, opacity: 0 },
        {
          y: 0,
          opacity: 1,
          duration: 0.9,
          stagger: 0.08,
          delay: 0.25,
          ease: "power3.out",
        }
      );

      // Clip-path architectural reveal on cards
      gsap.utils.toArray<HTMLElement>(".editorial-clip-reveal").forEach((el) => {
        gsap.fromTo(
          el,
          { clipPath: "polygon(0% 100%, 100% 100%, 100% 100%, 0% 100%)", opacity: 0.3 },
          {
            clipPath: "polygon(0% 0%, 100% 0%, 100% 100%, 0% 100%)",
            opacity: 1,
            duration: 1.1,
            ease: "power4.out",
            scrollTrigger: {
              trigger: el,
              start: "top 84%",
              once: true,
            },
          }
        );
      });

      // Scrollytelling lens progression
      if (scrollyRef.current) {
        const blocks = gsap.utils.toArray<HTMLElement>(".scrolly-step");
        blocks.forEach((step, idx) => {
          ScrollTrigger.create({
            trigger: step,
            start: "top 55%",
            end: "bottom 45%",
            onEnter: () => setScrollStage(idx),
            onEnterBack: () => setScrollStage(idx),
          });
        });
      }
    }, rootRef);

    return () => ctx.revert();
  }, []);

  const currentStageMode: AestheticMode =
    scrollStage === 0 ? "scrapbook" : scrollStage === 1 ? "kinetic" : "cinema";
  const stageLens = LENS_DATA[currentStageMode];
  const heroLens = LENS_DATA[activeLens];

  // Dynamic blend breakdown driven by the interactive slider
  const scrapbookPct = Math.max(10, Math.round(62 - blendRatio * 0.45));
  const kineticPct = Math.max(12, Math.round(14 + Math.sin((blendRatio / 100) * Math.PI) * 52));
  const cinemaPct = Math.max(10, 100 - scrapbookPct - kineticPct);

  return (
    <div ref={rootRef} className="relative bg-[#0B0B0D] text-[#F2EFE9]">
      {/* Subtle architectural grain */}
      <div className="grain-overlay fixed inset-0 z-0 opacity-40" />

      {/* Top Navigation */}
      <header className="sticky top-0 z-40 border-b border-white/10 bg-[#0B0B0D]/80 backdrop-blur-xl">
        <div className="mx-auto flex max-w-7xl items-center justify-between px-6 py-4">
          <div className="flex items-center gap-3">
            <span className="inline-block h-2.5 w-2.5 rounded-full bg-[#E8FF47]" />
            <span className="font-display text-sm font-bold tracking-[0.22em] uppercase">
              Afterglow
            </span>
            <span className="hidden font-mono-telemetry text-[11px] text-[#9B978E] sm:inline">
              / YEAR ARCHIVE STUDIO &apos;26
            </span>
          </div>

          <nav className="hidden items-center gap-8 text-xs tracking-wider uppercase text-[#9B978E] md:flex">
            <a href="#lenses" className="transition-colors hover:text-[#F2EFE9]">
              Three Lenses
            </a>
            <a href="#inputs" className="transition-colors hover:text-[#F2EFE9]">
              Inputs &amp; Security
            </a>
            <a href="#studio" className="transition-colors hover:text-[#F2EFE9]">
              Studio
            </a>
          </nav>

          <div className="flex items-center gap-3">
            <button
              type="button"
              onClick={() => onEnterStudio(true)}
              className="hidden rounded-full border border-white/15 px-4 py-2 font-mono-telemetry text-xs text-[#F2EFE9] transition hover:border-[#E8FF47]/60 hover:text-[#E8FF47] sm:inline-flex"
            >
              Try 2026 Sample
            </button>
            <button
              type="button"
              onClick={() => onEnterStudio(false)}
              className="inline-flex items-center gap-2 rounded-full bg-[#F2EFE9] px-5 py-2 text-xs font-semibold tracking-wide text-[#0B0B0D] transition hover:bg-[#E8FF47]"
            >
              Create Recap
              <ArrowDownRight className="h-3.5 w-3.5" />
            </button>
          </div>
        </div>
      </header>

      {/* HERO SECTION */}
      <section className="relative z-10 mx-auto max-w-7xl px-6 pb-24 pt-14 md:pt-20">
        <div className="grid items-center gap-12 lg:grid-cols-12">
          {/* Left Editorial Column */}
          <div className="lg:col-span-7">
            <div className="hero-fade-in mb-6 inline-flex items-center gap-2.5 rounded-full border border-white/12 bg-white/[0.03] px-3.5 py-1.5 font-mono-telemetry text-[11px] uppercase tracking-widest text-[#D4A359]">
              <Sparkles className="h-3.5 w-3.5" />
              Adaptive Story &amp; 9:16 Video Reel Engine
            </div>

            <h1 className="font-serif-editorial text-5xl leading-[0.98] tracking-tight sm:text-6xl lg:text-[5.15rem]">
              <span className="block overflow-hidden pb-1">
                <span className="hero-reveal-line block">Your year wasn&apos;t</span>
              </span>
              <span className="block overflow-hidden pb-1">
                <span className="hero-reveal-line block italic text-[#E8FF47]">
                  one single mood.
                </span>
              </span>
              <span className="block overflow-hidden pb-2">
                <span className="hero-reveal-line block">Your recap shouldn&apos;t be either.</span>
              </span>
            </h1>

            <p className="hero-fade-in mt-6 max-w-xl text-base leading-relaxed text-[#9B978E] sm:text-lg">
              Drop WhatsApp, Instagram, Facebook, or normal message threads alongside your
              photos and short clips. Afterglow reads the emotional arc of your year—blending{" "}
              <span className="text-[#F4EFE6]">Scrapbook warmth</span>,{" "}
              <span className="text-[#E8FF47]">Bold Kinetic velocity</span>, and{" "}
              <span className="text-[#D4A359]">Cinema stillness</span> into an interactive web
              story and a downloadable, beat-cut 9:16 reel.
            </p>

            {/* Interactive Mood-Blend Tuner right in the hero */}
            <div className="hero-fade-in mt-8 rounded-2xl border border-white/10 bg-[#131418]/90 p-5">
              <div className="mb-3 flex flex-wrap items-center justify-between gap-2">
                <span className="font-mono-telemetry text-[11px] uppercase tracking-wider text-[#9B978E]">
                  Interactive Aesthetic Synthesizer
                </span>
                <span className="font-mono-telemetry text-xs text-[#E8FF47]">
                  {scrapbookPct}% Scrapbook · {kineticPct}% Kinetic · {cinemaPct}% Cinema
                </span>
              </div>

              <input
                aria-label="Mood blend preview slider"
                type="range"
                min={0}
                max={100}
                value={blendRatio}
                onChange={(e) => {
                  const val = Number(e.target.value);
                  setBlendRatio(val);
                  if (val < 34) setActiveLens("scrapbook");
                  else if (val < 68) setActiveLens("kinetic");
                  else setActiveLens("cinema");
                }}
                className="h-1.5 w-full cursor-pointer appearance-none rounded-full bg-white/15 accent-[#E8FF47]"
              />

              <div className="mt-3 flex justify-between font-mono-telemetry text-[10px] uppercase tracking-widest text-[#9B978E]">
                <button
                  type="button"
                  onClick={() => {
                    setBlendRatio(15);
                    setActiveLens("scrapbook");
                  }}
                  className={`transition ${activeLens === "scrapbook" ? "text-[#C86D4A]" : "hover:text-white"}`}
                >
                  Warm Scrapbook
                </button>
                <button
                  type="button"
                  onClick={() => {
                    setBlendRatio(50);
                    setActiveLens("kinetic");
                  }}
                  className={`transition ${activeLens === "kinetic" ? "text-[#E8FF47]" : "hover:text-white"}`}
                >
                  Bold Kinetic
                </button>
                <button
                  type="button"
                  onClick={() => {
                    setBlendRatio(88);
                    setActiveLens("cinema");
                  }}
                  className={`transition ${activeLens === "cinema" ? "text-[#D4A359]" : "hover:text-white"}`}
                >
                  Midnight Cinema
                </button>
              </div>
            </div>

            <div className="hero-fade-in mt-8 flex flex-wrap items-center gap-4">
              <button
                type="button"
                onClick={() => onEnterStudio(false)}
                className="group inline-flex items-center gap-3 rounded-full bg-[#E8FF47] px-7 py-3.5 text-sm font-bold text-[#0B0B0D] transition hover:scale-[1.02]"
              >
                <Upload className="h-4 w-4 transition-transform group-hover:-translate-y-0.5" />
                Upload Your 2026 Files
              </button>
              <button
                type="button"
                onClick={() => onEnterStudio(true)}
                className="inline-flex items-center gap-2.5 rounded-full border border-white/15 bg-white/[0.03] px-6 py-3.5 text-sm font-medium text-[#F2EFE9] transition hover:border-white/35 hover:bg-white/[0.06]"
              >
                <Film className="h-4 w-4 text-[#D4A359]" />
                Generate Sample Recap
              </button>
            </div>
          </div>

          {/* Right Live Morphing Story Card */}
          <div className="hero-fade-in lg:col-span-5">
            <div className="relative mx-auto max-w-[360px]">
              {/* Lens Selector Pills */}
              <div className="mb-4 flex items-center justify-center gap-1.5 rounded-full border border-white/10 bg-[#141418] p-1">
                {(["scrapbook", "kinetic", "cinema"] as AestheticMode[]).map((mode) => (
                  <button
                    key={mode}
                    type="button"
                    onClick={() => {
                      setActiveLens(mode);
                      setBlendRatio(mode === "scrapbook" ? 15 : mode === "kinetic" ? 50 : 88);
                    }}
                    className="relative flex-1 rounded-full px-3 py-1.5 font-mono-telemetry text-[11px] uppercase tracking-wider transition"
                  >
                    {activeLens === mode && (
                      <motion.span
                        layoutId="heroLensPill"
                        transition={{ type: "spring", stiffness: 360, damping: 32 }}
                        className="absolute inset-0 rounded-full bg-white/12"
                      />
                    )}
                    <span
                      className={`relative z-10 ${
                        activeLens === mode ? "text-white" : "text-[#9B978E]"
                      }`}
                    >
                      {LENS_DATA[mode].label}
                    </span>
                  </button>
                ))}
              </div>

              {/* 9:16 Live Adaptive Preview Card */}
              <AnimatePresence mode="wait">
                <motion.div
                  key={activeLens}
                  initial={{ opacity: 0, y: 16, scale: 0.98 }}
                  animate={{ opacity: 1, y: 0, scale: 1 }}
                  exit={{ opacity: 0, y: -12, scale: 0.98 }}
                  transition={{ duration: 0.42, ease: [0.16, 1, 0.3, 1] }}
                  style={{ backgroundColor: heroLens.bg, color: heroLens.ink }}
                  className={`relative aspect-[9/15] overflow-hidden rounded-3xl p-6 transition-colors duration-500 ${heroLens.cardStyle}`}
                >
                  {/* Top progress ticks */}
                  <div className="mb-5 grid grid-cols-6 gap-1.5">
                    {[0, 1, 2, 3, 4, 5].map((i) => (
                      <div
                        key={i}
                        className="h-0.5 rounded-full"
                        style={{
                          backgroundColor:
                            i <= 2 ? heroLens.accent : "rgba(155,151,142,0.3)",
                        }}
                      />
                    ))}
                  </div>

                  {/* Mode-specific visual frame */}
                  <div className="relative mb-5 overflow-hidden rounded-2xl">
                    {activeLens === "scrapbook" && (
                      <div className="relative bg-white p-3 pb-7 shadow-md">
                        <div className="mx-auto -mt-5 mb-2 h-4 w-20 bg-[#DAC6A5]/80" />
                        <div className="h-44 w-full rounded-sm bg-gradient-to-br from-[#F4B860] via-[#D95D39] to-[#4A312C]" />
                        <span className="mt-2 block font-serif-editorial text-sm italic text-[#4A4138]">
                          Miradouro, June 12 — golden hour
                        </span>
                      </div>
                    )}

                    {activeLens === "kinetic" && (
                      <div className="relative border border-white/15 bg-[#1B1D24] p-4">
                        <div className="mb-3 flex items-center justify-between font-mono-telemetry text-[10px] text-[#E8FF47]">
                          <span>MOMENTUM // Q3</span>
                          <span>+184% ACTIVITY</span>
                        </div>
                        <div className="h-36 w-full rounded-lg bg-gradient-to-tr from-[#13151A] via-[#3A86FF]/60 to-[#E8FF47]/80" />
                        <div className="mt-3 h-1.5 w-full bg-white/10">
                          <motion.div
                            initial={{ width: "0%" }}
                            animate={{ width: "86%" }}
                            transition={{ duration: 0.85, ease: [0.16, 1, 0.3, 1] }}
                            className="h-full bg-[#E8FF47]"
                          />
                        </div>
                      </div>
                    )}

                    {activeLens === "cinema" && (
                      <div className="relative bg-black py-5">
                        <div className="mb-2 flex justify-between px-2 font-mono-telemetry text-[9px] tracking-widest text-[#D4A359]/80">
                          <span>24FPS // REC</span>
                          <span>00:14:22:08</span>
                        </div>
                        <div className="h-40 w-full border-y border-[#D4A359]/35 bg-gradient-to-b from-[#1A2639] via-[#0B0E14] to-[#050507]" />
                      </div>
                    )}
                  </div>

                  {/* Narrative Content */}
                  <div className="space-y-2.5">
                    <div
                      className="font-mono-telemetry text-[10px] uppercase tracking-[0.2em]"
                      style={{ color: heroLens.accent }}
                    >
                      {heroLens.code} · {heroLens.tone}
                    </div>
                    <h2
                      className={`text-2xl leading-tight ${
                        activeLens === "kinetic"
                          ? "font-display font-extrabold uppercase tracking-tight"
                          : "font-serif-editorial"
                      }`}
                    >
                      {heroLens.headline}
                    </h2>
                    <p className="text-xs leading-relaxed opacity-80">
                      &ldquo;{heroLens.quote}&rdquo;
                    </p>
                  </div>

                  <div className="absolute inset-x-6 bottom-5 flex items-center justify-between border-t border-current/15 pt-3 font-mono-telemetry text-[10px] opacity-75">
                    <span>{heroLens.source}</span>
                    <span>{heroLens.statValue}</span>
                  </div>
                </motion.div>
              </AnimatePresence>
            </div>
          </div>
        </div>
      </section>

      {/* PINNED SCROLLYTELLING SECTION */}
      <section
        id="lenses"
        ref={scrollyRef}
        className="relative z-10 border-y border-white/10 bg-[#0E0F12]"
      >
        <div className="mx-auto max-w-7xl px-6 py-24">
          <div className="grid gap-12 lg:grid-cols-12">
            {/* Left Pinned Visual Stage */}
            <div className="lg:col-span-5">
              <div className="lg:sticky lg:top-28">
                <span className="font-mono-telemetry text-[11px] uppercase tracking-[0.2em] text-[#9B978E]">
                  Adaptive Narrative Architecture
                </span>
                <h2 className="mt-3 font-serif-editorial text-4xl leading-tight sm:text-5xl">
                  The AI reads the room before it cuts the reel.
                </h2>
                <p className="mt-4 text-sm leading-relaxed text-[#9B978E]">
                  Instead of forcing your entire year into one template, Afterglow scores each
                  chapter across warmth, velocity, and depth—shifting visual grammar automatically.
                </p>

                {/* Live Stage Card that morphs as you scroll */}
                <motion.div
                  animate={{
                    backgroundColor: stageLens.bg,
                    color: stageLens.ink,
                  }}
                  transition={{ duration: 0.45 }}
                  className="mt-8 rounded-2xl border border-white/15 p-6 shadow-2xl"
                >
                  <div className="flex items-center justify-between font-mono-telemetry text-[11px] uppercase tracking-widest">
                    <span style={{ color: stageLens.accent }}>
                      LENS {stageLens.code} // {stageLens.label}
                    </span>
                    <span className="opacity-65">{stageLens.statValue}</span>
                  </div>
                  <h3 className="mt-4 font-serif-editorial text-3xl leading-snug">
                    {stageLens.headline}
                  </h3>
                  <p className="mt-3 text-sm opacity-80">&ldquo;{stageLens.quote}&rdquo;</p>
                  <div className="mt-5 flex gap-2">
                    {[0, 1, 2].map((i) => (
                      <span
                        key={i}
                        className="h-1 flex-1 rounded-full transition-all"
                        style={{
                          backgroundColor:
                            i === scrollStage ? stageLens.accent : "rgba(155,151,142,0.25)",
                        }}
                      />
                    ))}
                  </div>
                </motion.div>
              </div>
            </div>

            {/* Right Scrollytelling Steps */}
            <div className="space-y-12 lg:col-span-7">
              <div className="scrolly-step editorial-clip-reveal rounded-3xl border border-white/10 bg-[#14151A] p-8 md:p-10">
                <span className="font-mono-telemetry text-xs text-[#C86D4A]">
                  01 / SCRAPBOOK LAYER
                </span>
                <h3 className="mt-3 font-serif-editorial text-3xl">
                  When chats turn warm, nostalgic, or unhurried
                </h3>
                <p className="mt-3 text-sm leading-relaxed text-[#9B978E]">
                  Triggered by affectionate messages, morning rituals, family snapshots, and
                  golden-hour palettes. Renders with warm archival paper grain, tactile polaroid
                  frames, handwritten ink timestamps, and gentle paper-fold dissolves.
                </p>
              </div>

              <div className="scrolly-step editorial-clip-reveal rounded-3xl border border-white/10 bg-[#14151A] p-8 md:p-10">
                <span className="font-mono-telemetry text-xs text-[#E8FF47]">
                  02 / BOLD KINETIC LAYER
                </span>
                <h3 className="mt-3 font-display text-2xl font-bold uppercase tracking-tight">
                  When momentum spikes and milestones land
                </h3>
                <p className="mt-3 text-sm leading-relaxed text-[#9B978E]">
                  Triggered by travel surges, exclamation-heavy wins, high-saturation clips, and
                  peak-month streaks. Cuts cleanly on beat with split-line kinetic typography,
                  animated telemetry bars, and high-contrast accent wipes.
                </p>
              </div>

              <div className="scrolly-step editorial-clip-reveal rounded-3xl border border-white/10 bg-[#14151A] p-8 md:p-10">
                <span className="font-mono-telemetry text-xs text-[#D4A359]">
                  03 / CINEMA LAYER
                </span>
                <h3 className="mt-3 font-serif-editorial text-3xl italic">
                  When the year slows down after midnight
                </h3>
                <p className="mt-3 text-sm leading-relaxed text-[#9B978E]">
                  Triggered by late-night conversations, reflective journal entries, and moody
                  low-light video frames. Frames content inside subtle 2.39:1 letterbox cues with
                  35mm film grain, Ken Burns push-ins, and ambient score swells.
                </p>
              </div>
            </div>
          </div>
        </div>
      </section>

      {/* INPUTS, SECURITY & TIER LIMITS */}
      <section id="inputs" className="relative z-10 mx-auto max-w-7xl px-6 py-24">
        <div className="mb-12 flex flex-col justify-between gap-6 md:flex-row md:items-end">
          <div>
            <span className="font-mono-telemetry text-[11px] uppercase tracking-[0.2em] text-[#9B978E]">
              Universal Ingestion · Zero-Leak Architecture
            </span>
            <h2 className="mt-2 font-serif-editorial text-4xl sm:text-5xl">
              Bring the messy archive. Leave with a finished cut.
            </h2>
          </div>

          <div className="inline-flex flex-wrap rounded-full border border-white/12 bg-[#14151A] p-1">
            {(["free", "pro", "admin"] as TierPlan[]).map((plan) => (
              <button
                key={plan}
                type="button"
                onClick={() => onSelectPlan(plan)}
                className={`rounded-full px-4 py-1.5 font-mono-telemetry text-xs uppercase transition ${
                  selectedPlan === plan
                    ? "bg-[#E8FF47] font-semibold text-[#0B0B0D]"
                    : "text-[#9B978E] hover:text-white"
                }`}
              >
                {plan === "free"
                  ? "Free Studio"
                  : plan === "pro"
                    ? "Season Pass (Pro)"
                    : "Admin (Unlimited)"}
              </button>
            ))}
          </div>
        </div>

        <div className="grid gap-6 md:grid-cols-3">
          <div className="editorial-clip-reveal rounded-3xl border border-white/10 bg-[#131418] p-7">
            <MessageSquareText className="h-6 w-6 text-[#E8FF47]" />
            <h3 className="mt-4 font-display text-lg font-bold">
              Full Social Chats &amp; ZIP Exports
            </h3>
            <p className="mt-2 text-sm leading-relaxed text-[#9B978E]">
              Drop <code className="text-[#F2EFE9]">WhatsApp .zip</code> /{" "}
              <code className="text-[#F2EFE9]">.txt</code>,{" "}
              <code className="text-[#F2EFE9]">Instagram / Facebook .json</code> (auto-decodes Meta
              UTF-8 emojis), or paste everyday messages directly.
            </p>
          </div>

          <div className="editorial-clip-reveal rounded-3xl border border-white/10 bg-[#131418] p-7">
            <Video className="h-6 w-6 text-[#C86D4A]" />
            <h3 className="mt-4 font-display text-lg font-bold">
              ZIP Archives, Photos &amp; Short Videos
            </h3>
            <p className="mt-2 text-sm leading-relaxed text-[#9B978E]">
              {selectedPlan === "free" ? (
                <>
                  <strong className="text-[#F2EFE9]">Free tier:</strong>{" "}
                  <strong className="text-[#E8FF47]">100 MB max ZIP</strong> + videos up to{" "}
                  <strong className="text-[#E8FF47]">2:00 / 50 MB</strong> per clip.
                </>
              ) : selectedPlan === "pro" ? (
                <>
                  <strong className="text-[#F2EFE9]">Season Pass:</strong>{" "}
                  <strong className="text-[#E8FF47]">500 MB max ZIP</strong> + videos up to{" "}
                  <strong className="text-[#E8FF47]">10:00 / 500 MB</strong> &amp; 1080p clean
                  reels.
                </>
              ) : (
                <>
                  <strong className="text-[#F2EFE9]">Admin Tester Mode:</strong>{" "}
                  <strong className="text-[#E8FF47]">Unlimited ZIP size</strong>,{" "}
                  <strong className="text-[#E8FF47]">unlimited video length &amp; size</strong>,
                  and 1080p master reel output.
                </>
              )}
            </p>
          </div>

          <div className="editorial-clip-reveal rounded-3xl border border-white/10 bg-[#131418] p-7">
            <Lock className="h-6 w-6 text-[#D4A359]" />
            <h3 className="mt-4 font-display text-lg font-bold">
              TypeScript + Local-First Security
            </h3>
            <p className="mt-2 text-sm leading-relaxed text-[#9B978E]">
              Magic-byte file signature checks, strict XSS sanitization, Zod payload validation,
              and browser-native video rendering so raw chats &amp; clips stay in your session.
            </p>
          </div>
        </div>

        <div className="mt-10 flex flex-wrap items-center justify-between gap-4 rounded-2xl border border-[#E8FF47]/20 bg-[#E8FF47]/[0.05] px-6 py-5">
          <div className="flex items-center gap-3">
            <Zap className="h-5 w-5 text-[#E8FF47]" />
            <span className="text-sm text-[#F2EFE9]">
              Ready to test it live? Drop your own files below or run the{" "}
              <strong>2026 Sample Archive</strong> in one click.
            </span>
          </div>
          <button
            type="button"
            onClick={() => onEnterStudio(true)}
            className="rounded-full bg-[#E8FF47] px-5 py-2 text-xs font-bold uppercase tracking-wider text-[#0B0B0D] transition hover:brightness-95"
          >
            Launch Sample Studio
          </button>
        </div>
      </section>
    </div>
  );
}
