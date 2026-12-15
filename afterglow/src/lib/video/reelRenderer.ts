import type {
  AestheticMode,
  ChapterSlide,
  MediaAsset,
  TierPlan,
  YearAnalysis,
} from "@/types/recap";
import { TIER_LIMITS } from "@/types/recap";

export interface RenderedReelResult {
  blob: Blob;
  url: string;
  mimeType: string;
  extension: "mp4" | "webm";
  durationSec: number;
  width: number;
  height: number;
}

function easeOutExpo(t: number): number {
  return t >= 1 ? 1 : 1 - Math.pow(2, -10 * t);
}

function easeInOutCubic(t: number): number {
  return t < 0.5 ? 4 * t * t * t : 1 - Math.pow(-2 * t + 2, 3) / 2;
}

function wrapTextLines(
  ctx: CanvasRenderingContext2D,
  text: string,
  maxWidth: number,
  maxLines = 4
): string[] {
  const words = text.split(/\s+/);
  const lines: string[] = [];
  let current = "";

  for (const w of words) {
    const test = current ? `${current} ${w}` : w;
    if (ctx.measureText(test).width > maxWidth && current) {
      lines.push(current);
      current = w;
      if (lines.length >= maxLines) break;
    } else {
      current = test;
    }
  }
  if (current && lines.length < maxLines) {
    lines.push(current);
  }
  return lines;
}

function drawCoverMedia(
  ctx: CanvasRenderingContext2D,
  source: HTMLImageElement | HTMLVideoElement,
  dx: number,
  dy: number,
  dw: number,
  dh: number,
  zoom = 1,
  panX = 0
) {
  const sw =
    source instanceof HTMLVideoElement ? source.videoWidth || 720 : source.naturalWidth || 720;
  const sh =
    source instanceof HTMLVideoElement ? source.videoHeight || 960 : source.naturalHeight || 960;
  if (!sw || !sh) return;

  const targetRatio = dw / dh;
  const srcRatio = sw / sh;

  let sx = 0;
  let sy = 0;
  let sWidth = sw;
  let sHeight = sh;

  if (srcRatio > targetRatio) {
    sWidth = sh * targetRatio;
    sx = (sw - sWidth) / 2;
  } else {
    sHeight = sw / targetRatio;
    sy = (sh - sHeight) / 2;
  }

  ctx.save();
  ctx.beginPath();
  ctx.rect(dx, dy, dw, dh);
  ctx.clip();

  const zw = dw * zoom;
  const zh = dh * zoom;
  const ox = dx - (zw - dw) / 2 + panX * 18;
  const oy = dy - (zh - dh) / 2;

  ctx.drawImage(source, sx, sy, sWidth, sHeight, ox, oy, zw, zh);
  ctx.restore();
}

function drawFilmGrain(
  ctx: CanvasRenderingContext2D,
  width: number,
  height: number,
  alpha: number,
  seed: number
) {
  ctx.save();
  ctx.fillStyle = `rgba(255,255,255,${alpha})`;
  for (let i = 0; i < 110; i++) {
    const x = ((seed * 9301 + i * 49297) % 233280) / 233280;
    const y = ((seed * 4231 + i * 19753) % 233280) / 233280;
    ctx.fillRect(x * width, y * height, 2, 2);
  }
  ctx.restore();
}

async function loadMediaElements(
  assets: MediaAsset[]
): Promise<Map<string, HTMLImageElement | HTMLVideoElement>> {
  const map = new Map<string, HTMLImageElement | HTMLVideoElement>();

  await Promise.all(
    assets.map(
      (asset) =>
        new Promise<void>((resolve) => {
          if (asset.kind === "image") {
            const img = new Image();
            img.crossOrigin = "anonymous";
            img.onload = () => {
              map.set(asset.id, img);
              resolve();
            };
            img.onerror = () => resolve();
            img.src = asset.url;
          } else {
            const vid = document.createElement("video");
            vid.crossOrigin = "anonymous";
            vid.muted = true;
            vid.playsInline = true;
            vid.loop = true;
            vid.onloadeddata = () => {
              map.set(asset.id, vid);
              resolve();
            };
            vid.onerror = () => resolve();
            setTimeout(() => resolve(), 3500);
            vid.src = asset.url;
          }
        })
    )
  );

  return map;
}

function createProceduralSoundtrack(
  mood: AestheticMode,
  durationSec: number
): {
  stream: MediaStream;
  stop: () => void;
} | null {
  try {
    const AudioCtx =
      window.AudioContext ||
      (window as unknown as { webkitAudioContext?: typeof AudioContext }).webkitAudioContext;
    if (!AudioCtx) return null;

    const ctx = new AudioCtx();
    const dest = ctx.createMediaStreamDestination();
    const master = ctx.createGain();
    master.gain.setValueAtTime(0.001, ctx.currentTime);
    master.gain.exponentialRampToValueAtTime(0.18, ctx.currentTime + 1.2);
    master.gain.setValueAtTime(0.18, Math.max(ctx.currentTime + 1.3, ctx.currentTime + durationSec - 1.4));
    master.gain.exponentialRampToValueAtTime(0.001, ctx.currentTime + durationSec);

    const filter = ctx.createBiquadFilter();
    filter.type = "lowpass";
    filter.frequency.value = mood === "kinetic" ? 1900 : mood === "scrapbook" ? 1200 : 880;
    filter.connect(master);
    master.connect(dest);

    const chords =
      mood === "kinetic"
        ? [
            [220, 277.18, 329.63, 415.3],
            [246.94, 293.66, 369.99, 440],
            [196, 246.94, 293.66, 369.99],
            [220, 261.63, 329.63, 392],
          ]
        : mood === "cinema"
          ? [
              [146.83, 220, 261.63, 329.63],
              [130.81, 196, 246.94, 293.66],
              [116.54, 174.61, 220, 261.63],
              [130.81, 196, 246.94, 329.63],
            ]
          : [
              [261.63, 329.63, 392, 493.88],
              [220, 261.63, 329.63, 392],
              [174.61, 220, 261.63, 329.63],
              [196, 246.94, 293.66, 392],
            ];

    const oscs: OscillatorNode[] = [];
    const stepDur = Math.max(2.5, durationSec / chords.length);

    chords.forEach((chord, idx) => {
      const start = ctx.currentTime + idx * stepDur;
      const end = Math.min(ctx.currentTime + durationSec, start + stepDur + 0.35);

      chord.forEach((freq) => {
        const osc = ctx.createOscillator();
        const noteGain = ctx.createGain();
        osc.type = mood === "kinetic" ? "triangle" : "sine";
        osc.frequency.setValueAtTime(freq, start);

        noteGain.gain.setValueAtTime(0.0001, start);
        noteGain.gain.linearRampToValueAtTime(0.11, start + 0.45);
        noteGain.gain.exponentialRampToValueAtTime(0.0001, end);

        osc.connect(noteGain);
        noteGain.connect(filter);
        osc.start(start);
        osc.stop(end + 0.05);
        oscs.push(osc);
      });
    });

    return {
      stream: dest.stream,
      stop: () => {
        oscs.forEach((o) => {
          try {
            o.stop();
          } catch {
            // ignore
          }
        });
        ctx.close().catch(() => {});
      },
    };
  } catch {
    return null;
  }
}

function drawChapterFrame(params: {
  ctx: CanvasRenderingContext2D;
  width: number;
  height: number;
  chapter: ChapterSlide;
  localProgress: number; // 0..1 within chapter
  frameSeed: number;
  mediaMap: Map<string, HTMLImageElement | HTMLVideoElement>;
  watermark: boolean;
  year: number;
}) {
  const { ctx, width, height, chapter, localProgress, frameSeed, mediaMap, watermark, year } =
    params;

  const enter = easeOutExpo(Math.min(1, localProgress / 0.24));
  const exit = localProgress > 0.86 ? (localProgress - 0.86) / 0.14 : 0;
  const mediaEl = chapter.mediaIds.map((id) => mediaMap.get(id)).find(Boolean);

  // Background base
  ctx.fillStyle = chapter.bgColor;
  ctx.fillRect(0, 0, width, height);

  if (chapter.dominantMode === "scrapbook") {
    // Warm paper wash + subtle radial glow
    const grad = ctx.createRadialGradient(
      width * 0.5,
      height * 0.35,
      20,
      width * 0.5,
      height * 0.45,
      width * 0.9
    );
    grad.addColorStop(0, "#FBF7F0");
    grad.addColorStop(1, "#EAE1D3");
    ctx.fillStyle = grad;
    ctx.fillRect(0, 0, width, height);

    drawFilmGrain(ctx, width, height, 0.035, frameSeed);

    // Polaroid card center
    const cardW = width * 0.78;
    const cardH = height * 0.44;
    const cardX = (width - cardW) / 2;
    const cardY = height * 0.17 + (1 - enter) * 44;
    const tilt = ((chapter.index % 2 === 0 ? -1 : 1) * 1.8 * Math.PI) / 180;

    ctx.save();
    ctx.translate(width / 2, cardY + cardH / 2);
    ctx.rotate(tilt);
    ctx.translate(-width / 2, -(cardY + cardH / 2));

    ctx.shadowColor = "rgba(30,27,24,0.16)";
    ctx.shadowBlur = 32;
    ctx.shadowOffsetY = 14;
    ctx.fillStyle = "#FFFFFF";
    ctx.fillRect(cardX, cardY, cardW, cardH);
    ctx.shadowColor = "transparent";

    const innerPad = width * 0.035;
    const mediaH = cardH * 0.82;
    if (mediaEl) {
      drawCoverMedia(
        ctx,
        mediaEl,
        cardX + innerPad,
        cardY + innerPad,
        cardW - innerPad * 2,
        mediaH,
        1 + localProgress * 0.06
      );
    } else {
      ctx.fillStyle = chapter.accentColor;
      ctx.fillRect(cardX + innerPad, cardY + innerPad, cardW - innerPad * 2, mediaH);
    }

    // Masking tape strips
    ctx.fillStyle = "rgba(218, 198, 165, 0.72)";
    ctx.fillRect(cardX + cardW * 0.38, cardY - 14, cardW * 0.24, 28);

    // Handwritten note strip on polaroid bottom
    ctx.fillStyle = "#4A4138";
    ctx.font = `italic ${Math.round(width * 0.032)}px Georgia, serif`;
    ctx.fillText(chapter.eyebrow, cardX + innerPad, cardY + cardH - 22);
    ctx.restore();
  } else if (chapter.dominantMode === "kinetic") {
    // High-contrast kinetic backdrop
    ctx.fillStyle = "#0F1014";
    ctx.fillRect(0, 0, width, height);

    // Full-bleed angled or punchy media window
    const boxW = width * 0.88;
    const boxH = height * 0.46;
    const boxX = (width - boxW) / 2;
    const boxY = height * 0.14;
    const zoom = 1.0 + easeInOutCubic(localProgress) * 0.1;

    if (mediaEl) {
      drawCoverMedia(ctx, mediaEl, boxX, boxY, boxW, boxH, zoom, localProgress - 0.5);
    } else {
      const kGrad = ctx.createLinearGradient(boxX, boxY, boxX + boxW, boxY + boxH);
      kGrad.addColorStop(0, "#1E222B");
      kGrad.addColorStop(1, chapter.accentColor);
      ctx.fillStyle = kGrad;
      ctx.fillRect(boxX, boxY, boxW, boxH);
    }

    // Kinetic accent bar sweep
    const barW = boxW * enter;
    ctx.fillStyle = chapter.accentColor;
    ctx.fillRect(boxX, boxY + boxH - 8, barW, 8);

    // Corner telemetry badge
    ctx.fillStyle = chapter.accentColor;
    ctx.fillRect(boxX, boxY - 38, Math.min(280, barW), 26);
    ctx.fillStyle = "#0F1014";
    ctx.font = `700 ${Math.round(width * 0.025)}px monospace`;
    ctx.fillText(chapter.eyebrow, boxX + 12, boxY - 19);
  } else {
    // Cinema mode: full-bleed atmospheric frame with 2.39:1 letterbox cues + grain
    ctx.fillStyle = "#090A0D";
    ctx.fillRect(0, 0, width, height);

    const frameH = height * 0.46;
    const frameY = height * 0.16;
    if (mediaEl) {
      drawCoverMedia(
        ctx,
        mediaEl,
        0,
        frameY,
        width,
        frameH,
        1.02 + localProgress * 0.07
      );
    }

    // Cinema vignette & dark gradient fade
    const vig = ctx.createLinearGradient(0, frameY, 0, frameY + frameH);
    vig.addColorStop(0, "rgba(9,10,13,0.75)");
    vig.addColorStop(0.25, "rgba(9,10,13,0.08)");
    vig.addColorStop(0.75, "rgba(9,10,13,0.12)");
    vig.addColorStop(1, "rgba(9,10,13,0.92)");
    ctx.fillStyle = vig;
    ctx.fillRect(0, frameY, width, frameH);

    // Letterbox border lines
    ctx.fillStyle = "rgba(201,154,91,0.55)";
    ctx.fillRect(width * 0.07, frameY, width * 0.86, 1.5);
    ctx.fillRect(width * 0.07, frameY + frameH, width * 0.86, 1.5);

    drawFilmGrain(ctx, width, height, 0.045, frameSeed);

    // Subtle film HUD
    ctx.fillStyle = "rgba(234,230,223,0.65)";
    ctx.font = `500 ${Math.round(width * 0.024)}px monospace`;
    ctx.fillText(
      `24FPS // ${chapter.eyebrow}`,
      width * 0.07,
      frameY - 18
    );
  }

  // Typography & Narrative Overlay (Lower Third)
  const textX = width * 0.08;
  const maxTextW = width * 0.84;
  let cursorY = height * 0.68 + (1 - enter) * 24;

  ctx.save();
  ctx.globalAlpha = Math.max(0, Math.min(1, enter * (1 - exit * 0.85)));

  // Mode tag pill
  ctx.fillStyle = chapter.accentColor;
  ctx.font = `600 ${Math.round(width * 0.024)}px monospace`;
  ctx.fillText(
    `${chapter.dominantMode.toUpperCase()} BLEND · ${chapter.blendWeights.scrapbook}/${chapter.blendWeights.kinetic}/${chapter.blendWeights.cinema}`,
    textX,
    cursorY
  );
  cursorY += height * 0.045;

  // Headline
  ctx.fillStyle = chapter.inkColor;
  ctx.font =
    chapter.dominantMode === "kinetic"
      ? `800 ${Math.round(width * 0.068)}px system-ui, sans-serif`
      : `600 ${Math.round(width * 0.066)}px Georgia, serif`;
  const titleLines = wrapTextLines(ctx, chapter.title, maxTextW, 2);
  for (const line of titleLines) {
    ctx.fillText(line, textX, cursorY);
    cursorY += height * 0.056;
  }

  cursorY += height * 0.012;

  // Narrative or Quote
  const bodyCopy = chapter.quote ? `"${chapter.quote.text}"` : chapter.narrative;
  ctx.fillStyle =
    chapter.dominantMode === "scrapbook"
      ? "rgba(30,27,24,0.8)"
      : "rgba(244,241,234,0.82)";
  ctx.font = `400 ${Math.round(width * 0.032)}px system-ui, sans-serif`;
  const bodyLines = wrapTextLines(ctx, bodyCopy, maxTextW, 3);
  for (const line of bodyLines) {
    ctx.fillText(line, textX, cursorY);
    cursorY += height * 0.033;
  }

  if (chapter.quote) {
    cursorY += 6;
    ctx.fillStyle = chapter.accentColor;
    ctx.font = `500 ${Math.round(width * 0.025)}px monospace`;
    ctx.fillText(
      `— ${chapter.quote.author} · ${chapter.quote.platform.toUpperCase()} (${chapter.quote.dateLabel})`,
      textX,
      cursorY
    );
  }

  // Bottom stat / watermark footer
  if (chapter.statValue) {
    ctx.fillStyle =
      chapter.dominantMode === "scrapbook"
        ? "rgba(30,27,24,0.55)"
        : "rgba(255,255,255,0.5)";
    ctx.font = `600 ${Math.round(width * 0.024)}px monospace`;
    ctx.fillText(
      `${chapter.statLabel?.toUpperCase()}: ${chapter.statValue}`,
      textX,
      height * 0.93
    );
  }

  if (watermark) {
    ctx.fillStyle =
      chapter.dominantMode === "scrapbook"
        ? "rgba(30,27,24,0.42)"
        : "rgba(255,255,255,0.38)";
    ctx.font = `500 ${Math.round(width * 0.022)}px monospace`;
    ctx.fillText(`AFTERGLOW '${String(year).slice(-2)}`, width - 210, height * 0.96);
  }

  ctx.restore();

  // Exit transition fade/wipe
  if (exit > 0) {
    ctx.save();
    if (chapter.transitionEffect === "kinetic-whip") {
      ctx.fillStyle = chapter.accentColor;
      ctx.fillRect(0, 0, width * easeOutExpo(exit), height);
    } else {
      ctx.fillStyle =
        chapter.dominantMode === "scrapbook"
          ? `rgba(244,239,230,${exit})`
          : `rgba(9,10,13,${exit})`;
      ctx.fillRect(0, 0, width, height);
    }
    ctx.restore();
  }
}

export async function renderDownloadableReel(params: {
  analysis: YearAnalysis;
  mediaAssets: MediaAsset[];
  plan: TierPlan;
  previewCanvas?: HTMLCanvasElement | null;
  onProgress?: (progressPct: number, label: string) => void;
}): Promise<RenderedReelResult> {
  const { analysis, mediaAssets, plan, previewCanvas, onProgress } = params;
  const limits = TIER_LIMITS[plan];
  const width = limits.exportResolution.width;
  const height = limits.exportResolution.height;

  onProgress?.(5, "Preloading clips, photos & color grades…");
  const mediaMap = await loadMediaElements(mediaAssets);

  // Start playing any video elements silently so drawImage pulls live frames
  mediaMap.forEach((el) => {
    if (el instanceof HTMLVideoElement) {
      el.currentTime = 0;
      el.play().catch(() => {});
    }
  });

  const canvas = previewCanvas || document.createElement("canvas");
  canvas.width = width;
  canvas.height = height;
  const ctx = canvas.getContext("2d");
  if (!ctx) {
    throw new Error("Could not initialize 2D canvas context for reel export.");
  }

  // Keep total export crisp (~18–24 seconds) for smooth browser capture
  const chapters = analysis.chapters.map((ch) => ({
    ...ch,
    durationSec: Math.min(3.5, ch.durationSec),
  }));
  const totalDurationSec = chapters.reduce((acc, c) => acc + c.durationSec, 0);

  const audioTrack = createProceduralSoundtrack(analysis.dominantMood, totalDurationSec);
  const canvasStream = canvas.captureStream(30);
  const combinedTracks = [...canvasStream.getVideoTracks()];
  if (audioTrack) {
    combinedTracks.push(...audioTrack.stream.getAudioTracks());
  }
  const combinedStream = new MediaStream(combinedTracks);

  const mimeCandidates = [
    { mime: "video/mp4;codecs=avc1.42E01E,mp4a.40.2", ext: "mp4" as const },
    { mime: "video/mp4", ext: "mp4" as const },
    { mime: "video/webm;codecs=vp9,opus", ext: "webm" as const },
    { mime: "video/webm;codecs=vp8,opus", ext: "webm" as const },
    { mime: "video/webm", ext: "webm" as const },
  ];

  const chosen =
    mimeCandidates.find((c) => MediaRecorder.isTypeSupported(c.mime)) || {
      mime: "video/webm",
      ext: "webm" as const,
    };

  const recorder = new MediaRecorder(combinedStream, {
    mimeType: chosen.mime,
    videoBitsPerSecond: plan === "pro" ? 6_000_000 : 3_200_000,
  });

  const chunks: BlobPart[] = [];
  recorder.ondataavailable = (ev) => {
    if (ev.data && ev.data.size > 0) {
      chunks.push(ev.data);
    }
  };

  const stopPromise = new Promise<Blob>((resolve) => {
    recorder.onstop = () => {
      resolve(new Blob(chunks, { type: chosen.mime }));
    };
  });

  recorder.start(250);
  const startTime = performance.now();

  await new Promise<void>((resolve) => {
    let frameCount = 0;

    const tick = () => {
      const elapsedSec = (performance.now() - startTime) / 1000;
      if (elapsedSec >= totalDurationSec) {
        onProgress?.(98, "Finalizing reel encoding…");
        resolve();
        return;
      }

      // Locate active chapter
      let acc = 0;
      let activeChapter = chapters[chapters.length - 1];
      let localProgress = 1;

      for (const ch of chapters) {
        if (elapsedSec < acc + ch.durationSec) {
          activeChapter = ch;
          localProgress = (elapsedSec - acc) / ch.durationSec;
          break;
        }
        acc += ch.durationSec;
      }

      drawChapterFrame({
        ctx,
        width,
        height,
        chapter: activeChapter,
        localProgress,
        frameSeed: frameCount++,
        mediaMap,
        watermark: limits.watermark,
        year: analysis.year,
      });

      const pct = Math.min(96, Math.round(10 + (elapsedSec / totalDurationSec) * 86));
      onProgress?.(
        pct,
        `Cutting ${activeChapter.eyebrow} (${activeChapter.dominantMode})…`
      );

      requestAnimationFrame(tick);
    };

    requestAnimationFrame(tick);
  });

  recorder.stop();
  const blob = await stopPromise;

  audioTrack?.stop();
  mediaMap.forEach((el) => {
    if (el instanceof HTMLVideoElement) {
      el.pause();
    }
  });

  onProgress?.(100, "Reel ready to download.");
  return {
    blob,
    url: URL.createObjectURL(blob),
    mimeType: chosen.mime,
    extension: chosen.ext,
    durationSec: totalDurationSec,
    width,
    height,
  };
}

export async function renderPosterPng(
  analysis: YearAnalysis,
  mediaAssets: MediaAsset[]
): Promise<string> {
  const width = 1080;
  const height = 1350;
  const canvas = document.createElement("canvas");
  canvas.width = width;
  canvas.height = height;
  const ctx = canvas.getContext("2d");
  if (!ctx) return "";

  ctx.fillStyle = "#121316";
  ctx.fillRect(0, 0, width, height);

  ctx.fillStyle = "#EAE6DF";
  ctx.font = "600 28px monospace";
  ctx.fillText(`AFTERGLOW · ${analysis.year} ARCHIVE RECEIPT`, 72, 92);

  ctx.fillStyle = analysis.chapters[0]?.accentColor || "#E8FF47";
  ctx.font = "600 72px Georgia, serif";
  const lines = wrapTextLines(ctx, analysis.archetype, width - 144, 2);
  let y = 186;
  for (const line of lines) {
    ctx.fillText(line, 72, y);
    y += 78;
  }

  ctx.fillStyle = "rgba(234,230,223,0.72)";
  ctx.font = "400 30px system-ui, sans-serif";
  const summaryLines = wrapTextLines(ctx, analysis.archetypeSummary, width - 144, 3);
  y += 16;
  for (const l of summaryLines) {
    ctx.fillText(l, 72, y);
    y += 40;
  }

  // Color palette bar
  const swatchW = (width - 144) / Math.max(1, analysis.palette.length);
  analysis.palette.forEach((hex, idx) => {
    ctx.fillStyle = hex;
    ctx.fillRect(72 + idx * swatchW, 470, swatchW - 8, 56);
  });

  // Media preview mosaic
  const mediaMap = await loadMediaElements(mediaAssets.slice(0, 3));
  const thumbs = mediaAssets.slice(0, 3);
  thumbs.forEach((asset, idx) => {
    const el = mediaMap.get(asset.id);
    const x = 72 + idx * 320;
    const ty = 568;
    if (el) {
      drawCoverMedia(ctx, el, x, ty, 296, 380, 1.03);
    } else {
      ctx.fillStyle = asset.dominantColor;
      ctx.fillRect(x, ty, 296, 380);
    }
  });

  // Telemetry grid at bottom
  const rows = [
    ["MOOD BLEND", analysis.subheadline],
    ["MESSAGES ANALYZED", analysis.stats.totalMessages.toLocaleString()],
    ["PEAK MONTH & HOUR", `${analysis.stats.peakMonth} · ${analysis.stats.peakHourLabel}`],
    ["LONGEST STREAK", `${analysis.stats.longestStreakDays} days`],
  ];
  let ry = 1040;
  rows.forEach(([label, val]) => {
    ctx.strokeStyle = "rgba(255,255,255,0.14)";
    ctx.beginPath();
    ctx.moveTo(72, ry - 32);
    ctx.lineTo(width - 72, ry - 32);
    ctx.stroke();

    ctx.fillStyle = "rgba(234,230,223,0.55)";
    ctx.font = "500 22px monospace";
    ctx.fillText(label, 72, ry);

    ctx.fillStyle = "#FFFFFF";
    ctx.font = "600 26px monospace";
    ctx.fillText(val, 430, ry);
    ry += 68;
  });

  return canvas.toDataURL("image/png");
}
