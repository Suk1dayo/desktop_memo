(function () {
  'use strict';

  const SOUND_KEY = 'dm_parcel_sound';
  const COURIERS = [
    '菜鸟驿站', '丰巢', '兔喜生活', '兔喜', '妈妈驿站', '京东派',
    '顺丰速运', '顺丰', '京东快递', '京东', '中通', '圆通',
    '韵达', '申通', '极兔', '邮政', 'EMS', '德邦',
  ];

  let bridge = null;
  let initialized = false;
  let slashParity = 0;

  let soundEnabled = true;
  try {
    soundEnabled = localStorage.getItem(SOUND_KEY) !== '0';
  } catch {}

  let parcelImageDataUrl = '';
  let parcelImageMime = 'image/jpeg';
  let aiCandidates = [];
  let autoFilled = { code: false, courier: false, station: false };

  let fxCanvas = null;
  let fxCtx = null;
  let grains = [];
  let puffs = [];
  let activeSlash = null;
  let slashFade = null;
  let fxRaf = 0;
  let fxLast = 0;
  let vw = 0;
  let vh = 0;
  let audioCtx = null;

  function $(id) {
    return document.getElementById(id);
  }

  function reduceMotion() {
    return Boolean(window.matchMedia && window.matchMedia('(prefers-reduced-motion: reduce)').matches);
  }

  /* ---------- Synthesized Soft Razor Whisper ---------- */
  function getAudioCtx() {
    if (!soundEnabled) return null;
    const Ctx = window.AudioContext || window.webkitAudioContext;
    if (!Ctx) return null;
    if (!audioCtx) audioCtx = new Ctx();
    if (audioCtx.state === 'suspended') audioCtx.resume().catch(() => {});
    return audioCtx;
  }

  function playSlashSound() {
    const ctx = getAudioCtx();
    if (!ctx) return;
    try {
      const now = ctx.currentTime;
      const len = Math.floor(ctx.sampleRate * 0.24);
      const buf = ctx.createBuffer(1, len, ctx.sampleRate);
      const data = buf.getChannelData(0);
      let last = 0;
      for (let i = 0; i < len; i++) {
        const w = Math.random() * 2 - 1;
        last = 0.55 * last + 0.45 * w;
        const env = i < len * 0.25 ? i / (len * 0.25) : Math.pow(1 - (i - len * 0.25) / (len * 0.75), 1.4);
        data[i] = last * env;
      }
      const src = ctx.createBufferSource();
      src.buffer = buf;

      const bp = ctx.createBiquadFilter();
      bp.type = 'bandpass';
      bp.frequency.setValueAtTime(3400, now);
      bp.frequency.exponentialRampToValueAtTime(900, now + 0.22);
      bp.Q.value = 1.6;

      const g = ctx.createGain();
      g.gain.setValueAtTime(0.001, now);
      g.gain.linearRampToValueAtTime(0.085, now + 0.02);
      g.gain.exponentialRampToValueAtTime(0.001, now + 0.24);

      src.connect(bp);
      bp.connect(g);
      g.connect(ctx.destination);
      src.start(now);
    } catch {}
  }

  function syncSoundIcons() {
    const btn = $('wsParcelSoundBtn');
    const onIco = $('wsParcelSoundOn');
    const offIco = $('wsParcelSoundOff');
    if (btn) btn.setAttribute('aria-pressed', String(soundEnabled));
    if (onIco) onIco.classList.toggle('hidden', !soundEnabled);
    if (offIco) offIco.classList.toggle('hidden', soundEnabled);
  }

  /* ---------- Exact Half-Plane Polygon Clipping (Sutherland-Hodgman) ---------- */
  function clipRectByLine(w, h, px, py, nx, ny) {
    const pts = [
      { x: 0, y: 0 },
      { x: w, y: 0 },
      { x: w, y: h },
      { x: 0, y: h },
    ];
    const out = [];
    for (let i = 0; i < pts.length; i++) {
      const a = pts[i];
      const b = pts[(i + 1) % pts.length];
      const da = (a.x - px) * nx + (a.y - py) * ny;
      const db = (b.x - px) * nx + (b.y - py) * ny;
      if (da >= 0) out.push(a);
      if ((da >= 0 && db < 0) || (da < 0 && db >= 0)) {
        const denom = da - db;
        if (Math.abs(denom) > 1e-6) {
          const t = da / denom;
          out.push({ x: a.x + (b.x - a.x) * t, y: a.y + (b.y - a.y) * t });
        }
      }
    }
    return out;
  }

  function polygonCss(pts) {
    return 'polygon(' + pts.map((p) => `${p.x.toFixed(1)}px ${p.y.toFixed(1)}px`).join(', ') + ')';
  }

  function extendLineThroughRect(w, h, x1, y1, x2, y2) {
    let dx = x2 - x1;
    let dy = y2 - y1;
    let len = Math.hypot(dx, dy);
    if (len < 1e-3) {
      dx = 1;
      dy = 0;
      len = 1;
    }
    const ux = dx / len;
    const uy = dy / len;
    const mx = (x1 + x2) * 0.5;
    const my = (y1 + y2) * 0.5;
    const span = Math.hypot(w, h) * 0.65;
    return {
      mx,
      my,
      ux,
      uy,
      nx: -uy,
      ny: ux,
      startX: mx - ux * span,
      startY: my - uy * span,
      endX: mx + ux * span,
      endY: my + uy * span,
    };
  }

  /* ---------- Canvas2D Fine Mist & Hairline Glint Engine ---------- */
  function resizeFx() {
    if (!fxCanvas || !fxCtx) return;
    const dpr = Math.min(window.devicePixelRatio || 1, 2);
    vw = window.innerWidth;
    vh = window.innerHeight;
    fxCanvas.width = Math.max(1, Math.floor(vw * dpr));
    fxCanvas.height = Math.max(1, Math.floor(vh * dpr));
    fxCtx.setTransform(dpr, 0, 0, dpr, 0, 0);
  }

  function getMistPalette() {
    const st = getComputedStyle(document.documentElement);
    return {
      mistRgb: st.getPropertyValue('--parcel-mist-rgb').trim() || '214, 202, 184',
      mistCoreRgb: st.getPropertyValue('--parcel-mist-core-rgb').trim() || '255, 253, 248',
      kraft: st.getPropertyValue('--parcel-grain-kraft').trim() || 'rgba(186,146,102,0.85)',
      paper: st.getPropertyValue('--parcel-grain-paper').trim() || 'rgba(255,252,246,0.92)',
      ink: st.getPropertyValue('--parcel-grain-ink').trim() || 'rgba(66,56,46,0.55)',
      slashCore: st.getPropertyValue('--parcel-slash-core').trim() || 'rgba(255,255,255,0.96)',
      slashEdge: st.getPropertyValue('--parcel-slash-edge').trim() || 'rgba(145,162,182,0.65)',
    };
  }

  function ensureFxLoop() {
    if (!fxCanvas || !fxCtx) return;
    if (!fxRaf) {
      fxLast = 0;
      fxRaf = window.requestAnimationFrame(stepFx);
    }
  }

  function spawnTraceDust(x, y, ux, uy) {
    if (reduceMotion() || grains.length > 420) return;
    const pal = getMistPalette();
    for (let i = 0; i < 3; i++) {
      const side = Math.random() < 0.5 ? -1 : 1;
      const nx = -uy * side;
      const ny = ux * side;
      grains.push({
        x: x + (Math.random() - 0.5) * 4,
        y: y + (Math.random() - 0.5) * 4,
        vx: nx * (18 + Math.random() * 44) - ux * (8 + Math.random() * 18),
        vy: ny * (18 + Math.random() * 44) - uy * (8 + Math.random() * 18) - 18,
        r: 0.7 + Math.random() * 1.15,
        life: 0,
        ttl: 0.42 + Math.random() * 0.34,
        drag: 0.94,
        lift: 26 + Math.random() * 20,
        swayAmp: 10 + Math.random() * 14,
        swayFreq: 2.2 + Math.random() * 2.0,
        phase: Math.random() * Math.PI * 2,
        color: i === 0 ? pal.slashCore : pal.paper,
      });
    }
    ensureFxLoop();
  }

  function spawnMistDissolve(rect, line, options = {}) {
    if (reduceMotion()) return;
    const pal = getMistPalette();
    const cx = rect.left + line.mx;
    const cy = rect.top + line.my;
    const compact = Boolean(options.compact);

    /* Layer A: soft billowing vapor puffs */
    const puffCount = compact ? 24 : 38;
    for (let p = 0; p < puffCount; p++) {
      const along = (Math.random() - 0.5) * Math.max(rect.width, rect.height) * 0.96;
      const side = Math.random() < 0.5 ? -1 : 1;
      const across = Math.random() * 0.65 * Math.min(rect.width, rect.height) * 0.5 * side;
      let px = cx + line.ux * along + line.nx * across;
      let py = cy + line.uy * along + line.ny * across;
      px = Math.max(rect.left + 8, Math.min(rect.right - 8, px));
      py = Math.max(rect.top + 8, Math.min(rect.bottom - 8, py));
      const isCore = p < (compact ? 10 : 16);
      puffs.push({
        x: px,
        y: py,
        vx: line.nx * side * (16 + Math.random() * 42) + (Math.random() - 0.5) * 24,
        vy: line.ny * side * (16 + Math.random() * 34) - (18 + Math.random() * 34),
        r0: compact ? 12 + Math.random() * 14 : 16 + Math.random() * 18,
        r1: compact ? 32 + Math.random() * 26 : 42 + Math.random() * 34,
        life: Math.random() * 0.08,
        ttl: compact ? 0.66 + Math.random() * 0.44 : 0.78 + Math.random() * 0.56,
        drag: 0.96,
        alpha: isCore ? 0.11 + Math.random() * 0.07 : 0.06 + Math.random() * 0.05,
        rgb: isCore ? pal.mistCoreRgb : pal.mistRgb,
      });
    }

    /* Layer B: ultra-fine silky mist grains (0.6-2.1px) */
    const grainCount = compact ? 170 : 280;
    const seamCount = compact ? 52 : 84;
    for (let i = 0; i < grainCount; i++) {
      const onSeam = i < seamCount;
      let x;
      let y;
      let distFromSeam;
      if (onSeam) {
        const sAlong = (Math.random() - 0.5) * Math.max(rect.width, rect.height) * 1.02;
        const jitter = (Math.random() - 0.5) * 14;
        x = Math.max(rect.left, Math.min(rect.right, cx + line.ux * sAlong + line.nx * jitter));
        y = Math.max(rect.top, Math.min(rect.bottom, cy + line.uy * sAlong + line.ny * jitter));
        distFromSeam = jitter;
      } else {
        x = rect.left + Math.random() * rect.width;
        y = rect.top + Math.random() * rect.height;
        distFromSeam = (x - cx) * line.nx + (y - cy) * line.ny;
      }

      const sideSign = distFromSeam >= 0 ? 1 : -1;
      const speed = onSeam ? 38 + Math.random() * 88 : 16 + Math.random() * 52;
      const pick = Math.random();
      const color = pick < 0.62 ? pal.paper : pick < 0.88 ? pal.kraft : pal.ink;

      grains.push({
        x,
        y,
        vx: line.nx * sideSign * speed + (Math.random() - 0.5) * 32,
        vy: line.ny * sideSign * speed - (16 + Math.random() * 38) + (Math.random() - 0.5) * 20,
        r: onSeam ? 0.6 + Math.random() * 1.2 : 0.7 + Math.random() * 1.4,
        life: onSeam ? 0 : Math.random() * 0.14,
        ttl: 0.85 + Math.random() * 0.62,
        drag: 0.962,
        lift: 18 + Math.random() * 26,
        swayAmp: 12 + Math.random() * 18,
        swayFreq: 1.4 + Math.random() * 1.8,
        phase: Math.random() * Math.PI * 2,
        color,
      });
    }

    ensureFxLoop();
  }

  function drawSlashLine(x1, y1, x2, y2, alpha, tipRatio) {
    if (!fxCtx) return;
    const pal = getMistPalette();
    fxCtx.save();
    fxCtx.globalAlpha = Math.max(0, Math.min(1, alpha));
    fxCtx.lineCap = 'round';

    fxCtx.strokeStyle = pal.slashEdge;
    fxCtx.lineWidth = 3.2;
    fxCtx.beginPath();
    fxCtx.moveTo(x1, y1);
    fxCtx.lineTo(x2, y2);
    fxCtx.stroke();

    fxCtx.strokeStyle = pal.slashCore;
    fxCtx.lineWidth = 1.25;
    fxCtx.beginPath();
    fxCtx.moveTo(x1, y1);
    fxCtx.lineTo(x2, y2);
    fxCtx.stroke();

    if (tipRatio > 0) {
      const ang = Math.atan2(y2 - y1, x2 - x1);
      fxCtx.translate(x2, y2);
      fxCtx.rotate(ang);
      const grad = fxCtx.createRadialGradient(0, 0, 0, 0, 0, 9 * tipRatio);
      grad.addColorStop(0, 'rgba(255,255,255,0.95)');
      grad.addColorStop(0.45, 'rgba(210,224,238,0.42)');
      grad.addColorStop(1, 'rgba(255,255,255,0)');
      fxCtx.fillStyle = grad;
      fxCtx.beginPath();
      fxCtx.ellipse(0, 0, 10 * tipRatio, 2.2 * tipRatio, 0, 0, Math.PI * 2);
      fxCtx.fill();
    }
    fxCtx.restore();
  }

  function stepFx(ts) {
    fxRaf = 0;
    if (!fxCtx) return;
    if (!fxLast) fxLast = ts;
    const dt = Math.min(0.05, Math.max(0.001, (ts - fxLast) / 1000));
    fxLast = ts;

    fxCtx.clearRect(0, 0, vw, vh);

    const alivePuffs = [];
    for (let i = 0; i < puffs.length; i++) {
      const pf = puffs[i];
      pf.life += dt;
      if (pf.life >= pf.ttl) continue;
      const t = pf.life / pf.ttl;
      const d = Math.pow(pf.drag, dt * 60);
      pf.vx *= d;
      pf.vy *= d;
      pf.x += pf.vx * dt;
      pf.y += pf.vy * dt;
      const radius = pf.r0 + (pf.r1 - pf.r0) * Math.pow(t, 0.7);
      const env = t < 0.22 ? t / 0.22 : Math.pow(1 - (t - 0.22) / 0.78, 1.35);
      const a = pf.alpha * Math.max(0, env);
      const grad = fxCtx.createRadialGradient(pf.x, pf.y, 0, pf.x, pf.y, radius);
      grad.addColorStop(0, `rgba(${pf.rgb},${a.toFixed(4)})`);
      grad.addColorStop(0.55, `rgba(${pf.rgb},${(a * 0.45).toFixed(4)})`);
      grad.addColorStop(1, `rgba(${pf.rgb},0)`);
      fxCtx.fillStyle = grad;
      fxCtx.beginPath();
      fxCtx.arc(pf.x, pf.y, radius, 0, Math.PI * 2);
      fxCtx.fill();
      alivePuffs.push(pf);
    }
    puffs = alivePuffs;

    const aliveGrains = [];
    for (let j = 0; j < grains.length; j++) {
      const g = grains[j];
      g.life += dt;
      if (g.life >= g.ttl) continue;
      const gt = g.life / g.ttl;
      const gd = Math.pow(g.drag, dt * 60);
      g.phase += dt * g.swayFreq;
      g.vx *= gd;
      g.vy = g.vy * gd - g.lift * dt * 0.4;
      g.x += (g.vx + Math.sin(g.phase) * g.swayAmp) * dt;
      g.y += g.vy * dt;
      const ga = gt < 0.14 ? gt / 0.14 : Math.pow(1 - (gt - 0.14) / 0.86, 1.5);
      fxCtx.save();
      fxCtx.globalAlpha = Math.max(0, Math.min(1, ga));
      fxCtx.fillStyle = g.color;
      fxCtx.beginPath();
      fxCtx.arc(g.x, g.y, g.r, 0, Math.PI * 2);
      fxCtx.fill();
      fxCtx.restore();
      aliveGrains.push(g);
    }
    grains = aliveGrains;

    if (activeSlash) {
      drawSlashLine(activeSlash.x1, activeSlash.y1, activeSlash.x2, activeSlash.y2, 0.92, 1);
    }

    if (slashFade) {
      slashFade.life += dt;
      if (slashFade.life < slashFade.ttl) {
        const st = slashFade.life / slashFade.ttl;
        drawSlashLine(
          slashFade.x1,
          slashFade.y1,
          slashFade.x2,
          slashFade.y2,
          1 - Math.pow(st, 1.6),
          Math.max(0, 1 - st * 1.4)
        );
      } else {
        slashFade = null;
      }
    }

    if (puffs.length > 0 || grains.length > 0 || activeSlash || slashFade) {
      fxRaf = window.requestAnimationFrame(stepFx);
    }
  }

  function animateRange(duration, onStep) {
    return new Promise((resolve) => {
      const start = performance.now();
      function frame(now) {
        const t = Math.min(1, (now - start) / duration);
        onStep(t);
        if (t < 1) window.requestAnimationFrame(frame);
        else resolve();
      }
      window.requestAnimationFrame(frame);
    });
  }

  function buildBarcodeSvg(seedStr) {
    let bars = '';
    let x = 0;
    let hash = 0;
    for (let i = 0; i < seedStr.length; i++) {
      hash = ((hash << 5) - hash + seedStr.charCodeAt(i)) | 0;
    }
    let n = 0;
    while (x < 52 && n < 24) {
      hash = (hash * 1664525 + 1013904223) | 0;
      const bw = Math.abs(hash) % 3 === 0 ? 2.2 : 1.1;
      if (x + bw <= 54) {
        bars += `<rect x="${x.toFixed(1)}" y="0" width="${bw.toFixed(1)}" height="30" fill="currentColor"/>`;
      }
      x += bw + (Math.abs(hash >> 3) % 2 === 0 ? 1.5 : 2.3);
      n++;
    }
    return `<svg class="ws-parcel-barcode" width="54" height="30" viewBox="0 0 54 30" aria-hidden="true">${bars}</svg>`;
  }

  function getParcelsArray() {
    const st = bridge ? bridge.getState() : null;
    if (!st || !st.data) return [];
    if (!Array.isArray(st.data.Parcels)) st.data.Parcels = [];
    return st.data.Parcels;
  }

  function sortDescByIso(items, field) {
    return items.slice().sort((a, b) => {
      const ta = Date.parse(String(a[field] || a.CreatedAtIso || '').replace(' ', 'T')) || 0;
      const tb = Date.parse(String(b[field] || b.CreatedAtIso || '').replace(' ', 'T')) || 0;
      return tb - ta;
    });
  }

  /* ---------- Shared Razor-Glint + Polygon Split + Mist Dissolve Engine ---------- */
  async function runSlashDissolve(slot, card, localSlash, options = {}) {
    if (!slot || !card || card.dataset.completing === '1') return false;
    card.dataset.completing = '1';
    card.classList.add('is-splitting');
    activeSlash = null;

    if (options.sound !== false) playSlashSound();

    const compact = Boolean(options.compact);
    const rect = card.getBoundingClientRect();
    const w = rect.width;
    const h = rect.height;

    if (reduceMotion() || w < 10 || h < 10) {
      card.style.transition = 'opacity 140ms ease';
      card.style.opacity = '0';
      await new Promise((r) => setTimeout(r, 150));
    } else {
      let x1;
      let y1;
      let x2;
      let y2;
      let sweepNeeded;
      if (localSlash) {
        x1 = localSlash.x1;
        y1 = localSlash.y1;
        x2 = localSlash.x2;
        y2 = localSlash.y2;
        sweepNeeded = false;
      } else {
        const sign = slashParity++ % 2 === 0 ? -1 : 1;
        const angleDeg = sign * (compact ? 9 + Math.random() * 5 : 13 + Math.random() * 6);
        const rad = (angleDeg * Math.PI) / 180;
        const ux = Math.cos(rad);
        const uy = Math.sin(rad);
        const halfSpan = Math.hypot(w, h) * 0.56;
        x1 = w * 0.5 - ux * halfSpan;
        y1 = h * 0.5 - uy * halfSpan;
        x2 = w * 0.5 + ux * halfSpan;
        y2 = h * 0.5 + uy * halfSpan;
        sweepNeeded = true;
      }

      const line = extendLineThroughRect(w, h, x1, y1, x2, y2);

      if (sweepNeeded) {
        const sx1 = rect.left + x1;
        const sy1 = rect.top + y1;
        const sx2 = rect.left + x2;
        const sy2 = rect.top + y2;
        await animateRange(compact ? 170 : 200, (t) => {
          const e = 1 - Math.pow(1 - t, 2.4);
          const curX = sx1 + (sx2 - sx1) * e;
          const curY = sy1 + (sy2 - sy1) * e;
          activeSlash = { x1: sx1, y1: sy1, x2: curX, y2: curY };
          if (Math.random() < 0.85) spawnTraceDust(curX, curY, line.ux, line.uy);
          ensureFxLoop();
        });
        activeSlash = null;
      }

      slashFade = {
        x1: rect.left + line.startX,
        y1: rect.top + line.startY,
        x2: rect.left + line.endX,
        y2: rect.top + line.endY,
        life: 0,
        ttl: compact ? 0.24 : 0.28,
      };
      ensureFxLoop();

      let polyA = clipRectByLine(w, h, line.mx, line.my, line.nx, line.ny);
      let polyB = clipRectByLine(w, h, line.mx, line.my, -line.nx, -line.ny);
      if (polyA.length < 3 || polyB.length < 3) {
        polyA = clipRectByLine(w, h, w * 0.5, h * 0.5, 0, -1);
        polyB = clipRectByLine(w, h, w * 0.5, h * 0.5, 0, 1);
        line.nx = 0;
        line.ny = -1;
      }

      const splitLayer = document.createElement('div');
      splitLayer.className = 'ws-parcel-split-layer';
      splitLayer.setAttribute('aria-hidden', 'true');

      const baseClass = options.cardClass || 'ws-parcel-card';
      const halfA = card.cloneNode(true);
      halfA.className = `${baseClass} ws-parcel-split-half`;
      halfA.style.clipPath = polygonCss(polyA);

      const halfB = card.cloneNode(true);
      halfB.className = `${baseClass} ws-parcel-split-half`;
      halfB.style.clipPath = polygonCss(polyB);

      splitLayer.appendChild(halfA);
      splitLayer.appendChild(halfB);
      slot.appendChild(splitLayer);
      card.classList.add('is-hidden-for-split');

      const sep = compact ? 11 : 15;
      const shiftX = line.nx * sep;
      const shiftY = line.ny * sep;
      const slideX = line.ux * (compact ? 4 : 5);
      const slideY = line.uy * (compact ? 4 : 5);
      const splitDur = compact ? 390 : 480;

      const animA = halfA.animate(
        [
          { transform: 'translate(0px, 0px) rotate(0deg)', opacity: 1, filter: 'blur(0px)' },
          {
            transform: `translate(${(shiftX + slideX).toFixed(1)}px,${(shiftY + slideY).toFixed(1)}px) rotate(1.4deg)`,
            opacity: 0.92,
            filter: 'blur(0.4px)',
            offset: 0.42,
          },
          {
            transform: `translate(${(shiftX * 1.9 + slideX * 2).toFixed(1)}px,${(shiftY * 1.9 - (compact ? 7 : 10)).toFixed(1)}px) rotate(2.5deg) scale(0.985)`,
            opacity: 0,
            filter: 'blur(5px)',
          },
        ],
        { duration: splitDur, easing: 'cubic-bezier(0.22, 1, 0.36, 1)', fill: 'forwards' }
      );
      const animB = halfB.animate(
        [
          { transform: 'translate(0px, 0px) rotate(0deg)', opacity: 1, filter: 'blur(0px)' },
          {
            transform: `translate(${(-shiftX - slideX).toFixed(1)}px,${(-shiftY - slideY).toFixed(1)}px) rotate(-1.4deg)`,
            opacity: 0.92,
            filter: 'blur(0.4px)',
            offset: 0.42,
          },
          {
            transform: `translate(${(-shiftX * 1.9 - slideX * 2).toFixed(1)}px,${(-shiftY * 1.9 - (compact ? 3 : 4)).toFixed(1)}px) rotate(-2.5deg) scale(0.985)`,
            opacity: 0,
            filter: 'blur(5px)',
          },
        ],
        { duration: splitDur, easing: 'cubic-bezier(0.22, 1, 0.36, 1)', fill: 'forwards' }
      );

      await new Promise((r) => setTimeout(r, compact ? 75 : 95));
      spawnMistDissolve(rect, line, { compact });
      await Promise.allSettled([animA.finished, animB.finished]);
      splitLayer.remove();
    }

    const slotH = slot.getBoundingClientRect().height;
    slot.style.overflow = 'hidden';
    if (typeof slot.animate === 'function' && !reduceMotion()) {
      const collapse = slot.animate(
        [{ height: `${slotH}px`, opacity: 1 }, { height: '0px', opacity: 0 }],
        { duration: compact ? 190 : 220, easing: 'cubic-bezier(0.22, 1, 0.36, 1)', fill: 'forwards' }
      );
      await collapse.finished.catch(() => {});
    }
    return true;
  }

  /* ---------- Any-Angle Touch Slash Gesture (Strictly Non-Mouse) ---------- */
  function attachTouchSlash(slot, card, onCommit) {
    if (!slot || !card || typeof onCommit !== 'function') return;
    let pointerId = null;
    let startX = 0;
    let startY = 0;
    let lastX = 0;
    let lastY = 0;
    let lastTime = 0;
    let locked = false;

    card.addEventListener('pointerdown', (ev) => {
      if (card.dataset.completing === '1') return;
      if (ev.pointerType === 'mouse') return;
      if (ev.target && ev.target.closest('button, a, input, select, textarea')) return;
      pointerId = ev.pointerId;
      startX = lastX = ev.clientX;
      startY = lastY = ev.clientY;
      lastTime = performance.now();
      locked = false;
    });

    card.addEventListener('pointermove', (ev) => {
      if (pointerId !== ev.pointerId || card.dataset.completing === '1') return;
      const dx = ev.clientX - startX;
      const dy = ev.clientY - startY;
      const dist = Math.hypot(dx, dy);

      if (!locked) {
        if (dist < 14) return;
        if (Math.abs(dy) > Math.abs(dx) * 2.2) {
          pointerId = null;
          return;
        }
        locked = true;
        try {
          card.setPointerCapture(ev.pointerId);
        } catch {}
      }

      const segDx = ev.clientX - lastX;
      const segDy = ev.clientY - lastY;
      const segLen = Math.hypot(segDx, segDy);
      activeSlash = { x1: startX, y1: startY, x2: ev.clientX, y2: ev.clientY };
      if (segLen > 3) {
        spawnTraceDust(ev.clientX, ev.clientY, segDx / segLen, segDy / segLen);
      }
      ensureFxLoop();
      lastX = ev.clientX;
      lastY = ev.clientY;
      lastTime = performance.now();
    });

    function finishSlash(ev) {
      if (pointerId !== ev.pointerId) return;
      const wasLocked = locked;
      const endX = ev.clientX;
      const endY = ev.clientY;
      const dist = Math.hypot(endX - startX, endY - startY);
      const dt = Math.max(1, performance.now() - lastTime);
      const vel = Math.hypot(endX - lastX, endY - lastY) / dt;
      pointerId = null;
      locked = false;
      if (!wasLocked) return;

      const rect = card.getBoundingClientRect();
      const threshold = Math.max(58, rect.width * 0.22);
      if (dist >= threshold || (dist >= 48 && vel > 0.45)) {
        onCommit({
          x1: startX - rect.left,
          y1: startY - rect.top,
          x2: endX - rect.left,
          y2: endY - rect.top,
        });
      } else {
        activeSlash = null;
      }
    }

    card.addEventListener('pointerup', finishSlash);
    card.addEventListener('pointercancel', (ev) => {
      if (pointerId !== ev.pointerId) return;
      pointerId = null;
      locked = false;
      activeSlash = null;
    });
  }

  async function completeParcel(parcel, slot, card, localSlash) {
    if (!bridge || card.dataset.completing === '1') return;
    const ok = await runSlashDissolve(slot, card, localSlash, { cardClass: 'ws-parcel-card' });
    if (!ok) return;

    const st = bridge.getState();
    if (!st.data) return;
    const snapshotData = JSON.parse(JSON.stringify(st.data));
    const snapshotDeleted = bridge.cloneTombstones(st.deletedIds);
    const list = getParcelsArray();
    const hit = list.find((p) => p.Id === parcel.Id);
    if (hit) {
      const ts = bridge.nowIsoLocal();
      hit.Completed = true;
      hit.CompletedAtIso = ts;
      hit.UpdatedAtIso = ts;
      bridge.pushUndo(`已取走「${hit.Code}」`, snapshotData, snapshotDeleted, {
        touched: [{ kind: 'Parcels', ids: [hit.Id] }],
      });
      await bridge.pushMergeToCloud(`已取走 ${hit.Code}`);
    } else {
      render();
    }
  }

  function attachAnyAngleSlash(parcel, slot, card) {
    attachTouchSlash(slot, card, (localSlash) => completeParcel(parcel, slot, card, localSlash));
  }

  /* ---------- Render Shelf & History ---------- */
  function render() {
    const grid = $('wsParcelGrid');
    const empty = $('wsParcelEmpty');
    const countEl = $('wsParcelPendingCount');
    const histWrap = $('wsParcelHistoryWrap');
    const histTitle = $('wsParcelHistoryTitle');
    const histList = $('wsParcelHistoryList');
    if (!grid || !countEl) return;

    const all = getParcelsArray();
    const active = sortDescByIso(all.filter((p) => p && !p.Completed && p.Code), 'CreatedAtIso');
    const done = sortDescByIso(all.filter((p) => p && p.Completed && p.Code), 'CompletedAtIso');

    countEl.textContent = `${active.length} 件待取`;
    grid.textContent = '';

    if (empty) empty.classList.toggle('hidden', active.length > 0);

    active.forEach((parcel) => {
      const slot = document.createElement('li');
      slot.className = 'ws-parcel-slot';

      const card = document.createElement('div');
      card.className = 'ws-parcel-card';

      const top = document.createElement('div');
      top.className = 'ws-parcel-slip-top';

      const header = document.createElement('div');
      header.className = 'ws-parcel-slip-head';

      const stationWrap = document.createElement('div');
      stationWrap.className = 'ws-parcel-station-wrap';
      const stationEl = document.createElement('h3');
      stationEl.className = 'ws-parcel-station';
      stationEl.textContent = parcel.Station || '待确认驿站';
      stationWrap.appendChild(stationEl);
      if (parcel.Courier) {
        const courierEl = document.createElement('p');
        courierEl.className = 'ws-parcel-courier';
        courierEl.textContent = parcel.Courier;
        stationWrap.appendChild(courierEl);
      }

      const doneBtn = document.createElement('button');
      doneBtn.type = 'button';
      doneBtn.className = 'ws-parcel-done-btn';
      doneBtn.setAttribute('aria-label', `标记取件码 ${parcel.Code} 已取`);
      doneBtn.innerHTML =
        '<svg width="14" height="14" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2.4" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true">' +
        '<path d="M20 6 9 17l-5-5"/></svg><span>已取</span>';
      doneBtn.addEventListener('click', () => completeParcel(parcel, slot, card, null));

      header.appendChild(stationWrap);
      header.appendChild(doneBtn);

      const codeRow = document.createElement('div');
      codeRow.className = 'ws-parcel-code-row';

      const codeBtn = document.createElement('button');
      codeBtn.type = 'button';
      codeBtn.className = 'ws-parcel-code-btn';
      codeBtn.setAttribute('aria-label', `复制取件码 ${parcel.Code}`);
      const codeVal = document.createElement('span');
      codeVal.className = 'ws-parcel-code-val';
      codeVal.textContent = parcel.Code;
      const copyHint = document.createElement('span');
      copyHint.className = 'ws-parcel-copy-hint';
      copyHint.textContent = '点击复制';
      codeBtn.appendChild(codeVal);
      codeBtn.appendChild(copyHint);

      codeBtn.addEventListener('click', () => {
        const txt = String(parcel.Code || '');
        const markCopied = () => {
          codeBtn.classList.add('is-copied');
          copyHint.textContent = '已复制';
          bridge?.showToast(`已复制取件码 ${txt}`, 'ok');
          setTimeout(() => {
            codeBtn.classList.remove('is-copied');
            copyHint.textContent = '点击复制';
          }, 1300);
        };
        if (navigator.clipboard && navigator.clipboard.writeText) {
          navigator.clipboard.writeText(txt).then(markCopied).catch(() => {
            bridge?.showToast(`取件码：${txt}`, '');
          });
        } else {
          bridge?.showToast(`取件码：${txt}`, '');
        }
      });

      codeRow.appendChild(codeBtn);
      codeRow.insertAdjacentHTML('beforeend', buildBarcodeSvg(`${parcel.Code}${parcel.Station || ''}`));

      top.appendChild(header);
      top.appendChild(codeRow);

      const divider = document.createElement('div');
      divider.className = 'ws-parcel-divider';
      divider.setAttribute('aria-hidden', 'true');

      const bottom = document.createElement('div');
      bottom.className = 'ws-parcel-slip-bottom';
      const noteEl = document.createElement('span');
      noteEl.className = 'ws-parcel-note';
      noteEl.textContent = parcel.Note || '轻拿轻放';
      const tagEl = document.createElement('span');
      tagEl.className = 'ws-parcel-tag';
      tagEl.textContent = '待取件';
      bottom.appendChild(noteEl);
      bottom.appendChild(tagEl);

      card.appendChild(top);
      card.appendChild(divider);
      card.appendChild(bottom);
      slot.appendChild(card);
      grid.appendChild(slot);

      attachAnyAngleSlash(parcel, slot, card);
    });

    if (histWrap && histList && histTitle) {
      histList.textContent = '';
      histWrap.classList.toggle('hidden', done.length === 0);
      histTitle.textContent = `已取记录 (${done.length})`;
      done.forEach((item) => {
        const li = document.createElement('li');
        li.className = 'ws-parcel-history-item';
        const info = document.createElement('div');
        info.className = 'ws-parcel-history-info';
        const codeEl = document.createElement('span');
        codeEl.className = 'ws-parcel-history-code';
        codeEl.textContent = item.Code;
        const metaEl = document.createElement('span');
        metaEl.className = 'ws-parcel-history-meta';
        metaEl.textContent = [item.Station, item.Courier, item.CompletedAtIso].filter(Boolean).join(' · ');
        info.appendChild(codeEl);
        info.appendChild(metaEl);

        const restoreBtn = document.createElement('button');
        restoreBtn.type = 'button';
        restoreBtn.className = 'btn btn-ghost btn-xs';
        restoreBtn.textContent = '放回';
        restoreBtn.addEventListener('click', async () => {
          item.Completed = false;
          item.CompletedAtIso = '';
          item.UpdatedAtIso = bridge.nowIsoLocal();
          await bridge.pushMergeToCloud(`已放回取件码 ${item.Code}`);
        });

        li.appendChild(info);
        li.appendChild(restoreBtn);
        histList.appendChild(li);
      });
    }
  }

  /* ---------- Smart Chinese Courier SMS Parser (0ms local) ---------- */
  function parseCourierSms(text) {
    const raw = String(text || '').trim();
    if (!raw) return null;
    const result = { code: '', courier: '', station: '' };

    const bracketMatch = raw.match(/[【\[]([^】\]]{2,16})[】\]]/);
    if (bracketMatch) result.courier = bracketMatch[1].trim();
    if (!result.courier) {
      for (let i = 0; i < COURIERS.length; i++) {
        if (raw.indexOf(COURIERS[i]) !== -1) {
          result.courier = COURIERS[i];
          break;
        }
      }
    }

    const codePatterns = [
      /(?:取件码|提货码|取货码|领取码|取件编号|包裹码|密码)[为是：:\s]*([A-Za-z0-9]+(?:-[A-Za-z0-9]+){0,3})/,
      /(?:凭|请凭|使用|输入)[^\dA-Za-z]{0,4}([A-Za-z0-9]+-[A-Za-z0-9]+(?:-[A-Za-z0-9]+)?|\d{4,8})/,
      /\b(\d{1,3}-\d{1,3}-\d{2,5})\b/,
      /\b([A-Za-z]-\d{1,3}-\d{2,4})\b/,
      /\b(\d{6})\b/,
    ];
    for (let j = 0; j < codePatterns.length; j++) {
      const cm = raw.match(codePatterns[j]);
      if (cm && cm[1]) {
        result.code = cm[1].toUpperCase();
        break;
      }
    }

    const stationPatterns = [
      /(?:已到达|已到|已存入|已放至|请到|请前往|存放于|暂存至|送至|到)([^，。,\.\n；;！!]{2,26}?)(?=[，。,\.\n；;！!]|凭|取件|取.{0,4}包裹|请|领取|$)/,
      /([^\s，。,\.\[\]【】]{2,20}(?:驿站|丰巢柜|快递柜|快递点|服务站|超市|代收点|代收处|柜\s*\d*\s*号?[机口]?))/,
    ];
    for (let k = 0; k < stationPatterns.length; k++) {
      const sm = raw.match(stationPatterns[k]);
      if (sm && sm[1]) {
        result.station = sm[1].replace(/^[到前往至去]+/, '').trim();
        break;
      }
    }

    if (!result.station && result.courier) result.station = result.courier;
    return result.code || result.station || result.courier ? result : null;
  }

  /* ---------- Parcel Dialog (SMS + Screenshot + Cloud AI) ---------- */
  function clearParcelImage() {
    parcelImageDataUrl = '';
    parcelImageMime = 'image/jpeg';
    const preview = $('parcelImgPreview');
    const wrap = $('parcelImgPreviewWrap');
    const clearBtn = $('parcelClearImgBtn');
    const meta = $('parcelImgMeta');
    if (preview) preview.removeAttribute('src');
    if (wrap) wrap.classList.add('hidden');
    if (clearBtn) clearBtn.classList.add('hidden');
    if (meta) meta.textContent = '';
  }

  async function loadParcelImageFile(file) {
    if (!file || !bridge) return;
    try {
      const dataUrl = await bridge.compressImageToDataUrl(file);
      parcelImageDataUrl = dataUrl;
      parcelImageMime = 'image/jpeg';
      if ($('parcelImgPreview')) $('parcelImgPreview').src = dataUrl;
      if ($('parcelImgPreviewWrap')) $('parcelImgPreviewWrap').classList.remove('hidden');
      if ($('parcelClearImgBtn')) $('parcelClearImgBtn').classList.remove('hidden');
      if ($('parcelImgMeta')) $('parcelImgMeta').textContent = file.name || '已粘贴截图';
    } catch (e) {
      bridge.showToast(e.message || '图片读取失败', 'err');
    }
  }

  function makeParcelObject({ code, station, courier, note }) {
    const ts = bridge.nowIsoLocal();
    return {
      Id: bridge.uuid(),
      Code: String(code || '').trim().slice(0, 40),
      Station: String(station || '').trim().slice(0, 80) || '待确认驿站',
      Courier: String(courier || '').trim().slice(0, 30) || '快递',
      Note: String(note || '').trim().slice(0, 80),
      Completed: false,
      CompletedAtIso: '',
      CreatedAtIso: ts,
      UpdatedAtIso: ts,
    };
  }

  function renderAiCandidates() {
    const listWrap = $('parcelAiCandidates');
    const importAllBtn = $('parcelAiImportAllBtn');
    if (!listWrap) return;
    listWrap.textContent = '';
    const count = aiCandidates.length;
    listWrap.classList.toggle('hidden', count === 0);
    if (importAllBtn) {
      importAllBtn.classList.toggle('hidden', count < 2);
      importAllBtn.textContent = `全部加入取件盒 (${count})`;
    }

    aiCandidates.forEach((item, idx) => {
      const row = document.createElement('div');
      row.className = 'ws-parcel-ai-item';
      const info = document.createElement('div');
      info.className = 'ws-parcel-ai-info';
      const c = document.createElement('span');
      c.className = 'ws-parcel-ai-code';
      c.textContent = item.code;
      const m = document.createElement('span');
      m.className = 'ws-parcel-ai-meta';
      m.textContent = [item.station, item.courier, item.note].filter(Boolean).join(' · ');
      info.appendChild(c);
      info.appendChild(m);

      const addBtn = document.createElement('button');
      addBtn.type = 'button';
      addBtn.className = 'btn btn-secondary btn-xs';
      addBtn.textContent = count === 1 ? '直接加入' : '加入';
      addBtn.addEventListener('click', async () => {
        const list = getParcelsArray();
        const created = makeParcelObject(item);
        list.unshift(created);
        aiCandidates.splice(idx, 1);
        renderAiCandidates();
        if (count === 1) {
          await bridge.closeTopLayer($('parcelDialog'));
        }
        await bridge.pushMergeToCloud(`已添加取件码 ${created.Code}`);
      });

      row.appendChild(info);
      row.appendChild(addBtn);
      listWrap.appendChild(row);
    });
  }

  function openCreateDialog() {
    const dlg = $('parcelDialog');
    const form = $('parcelForm');
    if (!dlg || !form) return;
    form.reset();
    autoFilled = { code: false, courier: false, station: false };
    aiCandidates = [];
    clearParcelImage();
    if ($('parcelParseMsg')) $('parcelParseMsg').textContent = '';
    if ($('parcelAiReply')) {
      $('parcelAiReply').textContent = '';
      $('parcelAiReply').classList.add('hidden');
    }
    renderAiCandidates();
    if (!dlg.open) dlg.showModal();
  }

  function bindDialogAndControls() {
    if ($('wsParcelSoundBtn')) {
      $('wsParcelSoundBtn').addEventListener('click', () => {
        soundEnabled = !soundEnabled;
        try {
          localStorage.setItem(SOUND_KEY, soundEnabled ? '1' : '0');
        } catch {}
        syncSoundIcons();
        if (soundEnabled) playSlashSound();
      });
    }

    if ($('wsNewParcelBtn')) {
      $('wsNewParcelBtn').addEventListener('click', openCreateDialog);
    }
    if ($('wsParcelEmptyAddBtn')) {
      $('wsParcelEmptyAddBtn').addEventListener('click', openCreateDialog);
    }

    if ($('wsParcelClearHistoryBtn')) {
      $('wsParcelClearHistoryBtn').addEventListener('click', async () => {
        const st = bridge.getState();
        if (!st.data) return;
        const list = getParcelsArray();
        const completed = list.filter((p) => p && p.Completed);
        if (completed.length === 0) return;
        const snapshotData = JSON.parse(JSON.stringify(st.data));
        const snapshotDeleted = bridge.cloneTombstones(st.deletedIds);
        completed.forEach((p) => bridge.markDeleted('Parcels', p.Id));
        st.data.Parcels = list.filter((p) => !p || !p.Completed);
        bridge.pushUndo(`已清空 ${completed.length} 条已取记录`, snapshotData, snapshotDeleted, {
          revived: { Parcels: completed.map((p) => p.Id) },
        });
        await bridge.pushMergeToCloud('已清空已取记录');
      });
    }

    ['parcelCodeInput', 'parcelCourierInput', 'parcelStationInput'].forEach((id) => {
      const el = $(id);
      if (!el) return;
      el.addEventListener('input', () => {
        if (id === 'parcelCodeInput') autoFilled.code = false;
        if (id === 'parcelCourierInput') autoFilled.courier = false;
        if (id === 'parcelStationInput') autoFilled.station = false;
      });
    });

    if ($('parcelSmsInput')) {
      $('parcelSmsInput').addEventListener('input', () => {
        const parsed = parseCourierSms($('parcelSmsInput').value);
        const msgEl = $('parcelParseMsg');
        if (!parsed) {
          if (msgEl) msgEl.textContent = '';
          return;
        }
        const codeEl = $('parcelCodeInput');
        const courierEl = $('parcelCourierInput');
        const stationEl = $('parcelStationInput');
        if (parsed.code && codeEl && (!codeEl.value.trim() || autoFilled.code)) {
          codeEl.value = parsed.code;
          autoFilled.code = true;
        }
        if (parsed.courier && courierEl && (!courierEl.value.trim() || autoFilled.courier)) {
          courierEl.value = parsed.courier;
          autoFilled.courier = true;
        }
        if (parsed.station && stationEl && (!stationEl.value.trim() || autoFilled.station)) {
          stationEl.value = parsed.station;
          autoFilled.station = true;
        }
        const bits = [];
        if (parsed.code) bits.push(`取件码 ${parsed.code}`);
        if (parsed.station) bits.push(parsed.station);
        if (msgEl) msgEl.textContent = bits.length ? `已自动识别：${bits.join(' · ')}` : '';
      });
    }

    if ($('parcelImgInput')) {
      $('parcelImgInput').addEventListener('change', async (ev) => {
        const file = ev.target.files?.[0];
        ev.target.value = '';
        if (file) await loadParcelImageFile(file);
      });
    }

    if ($('parcelClearImgBtn')) {
      $('parcelClearImgBtn').addEventListener('click', clearParcelImage);
    }

    document.addEventListener('paste', async (ev) => {
      const dlg = $('parcelDialog');
      if (!dlg || !dlg.open) return;
      const items = ev.clipboardData?.items;
      if (!items) return;
      for (let i = 0; i < items.length; i++) {
        if (items[i].type && items[i].type.startsWith('image/')) {
          const file = items[i].getAsFile();
          if (file) {
            ev.preventDefault();
            await loadParcelImageFile(file);
            break;
          }
        }
      }
    });

    if ($('parcelAiExtractBtn')) {
      $('parcelAiExtractBtn').addEventListener('click', async () => {
        const st = bridge.getState();
        if (!st.hasApiKey) {
          bridge.showToast('请先配置云端 AI API Key', 'err');
          await bridge.closeTopLayer($('parcelDialog'));
          bridge.openAiConfigDialog();
          return;
        }
        const text = $('parcelSmsInput')?.value.trim() || '';
        if (!text && !parcelImageDataUrl) {
          bridge.showToast('请先粘贴取件短信或附加截图', 'err');
          return;
        }
        const btn = $('parcelAiExtractBtn');
        const lbl = btn.querySelector('.ws-btn-lbl');
        btn.disabled = true;
        if (lbl) lbl.textContent = '识别中…';
        try {
          const resp = await bridge.apiJson('/api/ai/extract-parcels', {
            method: 'POST',
            body: JSON.stringify({
              text,
              imageBase64: parcelImageDataUrl || '',
              mimeType: parcelImageMime,
            }),
          });
          const parcels = Array.isArray(resp.parcels) ? resp.parcels : [];
          const replyEl = $('parcelAiReply');
          if (replyEl) {
            replyEl.textContent = resp.reply || `已识别 ${parcels.length} 个包裹`;
            replyEl.classList.remove('hidden');
          }
          aiCandidates = parcels;
          if (parcels.length === 1) {
            const single = parcels[0];
            if ($('parcelCodeInput')) $('parcelCodeInput').value = single.code || '';
            if ($('parcelCourierInput')) $('parcelCourierInput').value = single.courier || '';
            if ($('parcelStationInput')) $('parcelStationInput').value = single.station || '';
            if ($('parcelNoteInput')) $('parcelNoteInput').value = single.note || '';
            autoFilled = { code: false, courier: false, station: false };
          }
          renderAiCandidates();
        } catch (e) {
          bridge.showToast(e.message || 'AI 识别失败', 'err');
        } finally {
          btn.disabled = false;
          if (lbl) lbl.textContent = 'AI 智能识别';
        }
      });
    }

    if ($('parcelAiImportAllBtn')) {
      $('parcelAiImportAllBtn').addEventListener('click', async () => {
        if (aiCandidates.length === 0) return;
        const list = getParcelsArray();
        const added = aiCandidates.map((item) => makeParcelObject(item));
        for (let i = added.length - 1; i >= 0; i--) {
          list.unshift(added[i]);
        }
        aiCandidates = [];
        renderAiCandidates();
        await bridge.closeTopLayer($('parcelDialog'));
        await bridge.pushMergeToCloud(`已批量加入 ${added.length} 个待取包裹`);
      });
    }

    if ($('parcelForm')) {
      $('parcelForm').addEventListener('submit', async (ev) => {
        ev.preventDefault();
        const code = $('parcelCodeInput')?.value.trim() || '';
        if (!code) {
          bridge.showToast('请输入取件码', 'err');
          $('parcelCodeInput')?.focus();
          return;
        }
        const created = makeParcelObject({
          code,
          courier: $('parcelCourierInput')?.value.trim() || '',
          station: $('parcelStationInput')?.value.trim() || '',
          note: $('parcelNoteInput')?.value.trim() || '',
        });
        getParcelsArray().unshift(created);
        await bridge.closeTopLayer($('parcelDialog'));
        await bridge.pushMergeToCloud(`已添加取件码 ${created.Code}`);
      });
    }
  }

  function init(nextBridge) {
    bridge = nextBridge;
    if (initialized) {
      render();
      return;
    }
    initialized = true;
    fxCanvas = $('wsParcelFxCanvas');
    if (fxCanvas) {
      fxCtx = fxCanvas.getContext('2d');
      resizeFx();
      window.addEventListener('resize', resizeFx, { passive: true });
    }
    syncSoundIcons();
    bindDialogAndControls();
    render();
  }

  window.DesktopMemoSlashFx = {
    runSlashDissolve,
    attachTouchSlash,
    playSlashSound,
  };

  window.DesktopMemoParcels = {
    init,
    render,
    openCreateDialog,
  };
})();
