/*!
 * DesktopMemo Christmas & Snowfall Engine
 * Zero dependencies, zero emojis, adaptive light/dark 3-layer Canvas2D snowfall,
 * fairy-light garland, SVG Santa hats and respects prefers-reduced-motion.
 */
(() => {
  'use strict';

  const STORAGE_KEY = 'dm_xmas_2026';
  const SNOW_CANVAS_ID = 'dmSnowCanvas';
  const GARLAND_ID = 'dmXmasGarland';
  const CORNER_TREE_ID = 'dmXmasCornerTree';
  const FLOAT_BTN_ID = 'dmXmasFloatBtn';

  const SANTA_HAT_SVG =
    '<svg class="dm-santa-hat" width="22" height="18" viewBox="0 0 28 22" fill="none" aria-hidden="true">' +
    '<path d="M4 17C5.5 8 12 2.5 21 6.5C23.5 7.6 24.8 9.8 25.5 12" fill="#C94A38"/>' +
    '<path d="M4 17C8 10 14 5.5 21.2 8.2C18 4.4 11.4 3.4 6.5 9.2C5.1 11 4.4 13.8 4 17Z" fill="#DF6553" opacity="0.55"/>' +
    '<circle cx="25.2" cy="12.6" r="2.6" fill="#FAF8F4" stroke="rgba(28,27,24,0.12)" stroke-width="0.7"/>' +
    '<rect x="1.8" y="15.2" width="18.2" height="4.8" rx="2.4" fill="#FAF8F4" stroke="rgba(28,27,24,0.12)" stroke-width="0.7"/>' +
    '</svg>';

  const SNOWFLAKE_BTN_SVG =
    '<svg class="dm-ico" width="16" height="16" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.85" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true">' +
    '<path d="M12 2v20M2 12h20M4.93 4.93l14.14 14.14M19.07 4.93L4.93 19.07"/>' +
    '<path d="m12 5 2 2m-2-2-2 2m2 12 2-2m-2 2-2-2M5 12l2-2m-2 2 2 2m12-2-2-2m2 2-2 2"/>' +
    '</svg>';

  function buildGarlandMarkup() {
    const colors = [
      { cls: 'dm-xmas-bulb-a', fill: '#F2B84B' },
      { cls: 'dm-xmas-bulb-b', fill: '#C94A38' },
      { cls: 'dm-xmas-bulb-c', fill: '#3A8C63' },
      { cls: 'dm-xmas-bulb-d', fill: '#FFF0CE' },
    ];
    let swags = '';
    let bulbs = '';
    const seg = 120;
    let idx = 0;
    for (let x = 0; x < 1200; x += seg) {
      swags += `M${x} 1 Q${x + seg / 2} 11 ${x + seg} 1 `;
      const bx1 = x + 30;
      const bx2 = x + 60;
      const bx3 = x + 90;
      const b1 = colors[idx++ % colors.length];
      const b2 = colors[idx++ % colors.length];
      const b3 = colors[idx++ % colors.length];
      bulbs +=
        `<circle class="${b1.cls}" cx="${bx1}" cy="8" r="2.8" fill="${b1.fill}"/>` +
        `<circle class="${b2.cls}" cx="${bx2}" cy="10.5" r="3.1" fill="${b2.fill}"/>` +
        `<circle class="${b3.cls}" cx="${bx3}" cy="8" r="2.8" fill="${b3.fill}"/>` +
        `<rect x="${bx1 - 1.2}" y="4.2" width="2.4" height="2" rx="0.5" fill="#2E5442"/>` +
        `<rect x="${bx2 - 1.2}" y="6.6" width="2.4" height="2" rx="0.5" fill="#2E5442"/>` +
        `<rect x="${bx3 - 1.2}" y="4.2" width="2.4" height="2" rx="0.5" fill="#2E5442"/>`;
    }
    return (
      '<svg width="1200" height="22" viewBox="0 0 1200 22" preserveAspectRatio="xMidYMin slice" fill="none" aria-hidden="true">' +
      `<path d="${swags.trim()}" stroke="#2F6649" stroke-width="2" stroke-linecap="round" opacity="0.82"/>` +
      `<path d="${swags.trim()}" stroke="#4B8B68" stroke-width="0.9" stroke-dasharray="4 6" stroke-linecap="round" opacity="0.72"/>` +
      bulbs +
      '</svg>'
    );
  }

  function buildCornerTreeMarkup() {
    return (
      '<svg width="96" height="78" viewBox="0 0 96 78" fill="none" aria-hidden="true">' +
      '<path d="M6 78C14 68 30 66 48 70C66 74 82 67 94 78Z" fill="rgba(225,232,240,0.65)"/>' +
      '<rect x="44" y="61" width="8" height="12" rx="1.5" fill="#7D5A44"/>' +
      '<path d="M48 16L24 52H72L48 16Z" fill="#2D6A4F"/>' +
      '<path d="M48 28L20 63H76L48 28Z" fill="#275B44"/>' +
      '<path d="M48 10L32 36H64L48 10Z" fill="#377D5D"/>' +
      '<path d="M48 4.5l1.6 3.5 3.8.5-2.8 2.6.7 3.8L48 13l-3.3 1.9.7-3.8-2.8-2.6 3.8-.5L48 4.5z" fill="#F2B84B"/>' +
      '<circle cx="40" cy="34" r="2.2" fill="#C94A38"/>' +
      '<circle cx="56" cy="41" r="2.2" fill="#F2B84B"/>' +
      '<circle cx="36" cy="52" r="2.4" fill="#FFF0CE"/>' +
      '<circle cx="59" cy="55" r="2.3" fill="#C94A38"/>' +
      '<circle cx="48" cy="47" r="2" fill="#74B9FF"/>' +
      '</svg>'
    );
  }

  function isEnabled() {
    try {
      return localStorage.getItem(STORAGE_KEY) !== '0';
    } catch {
      return true;
    }
  }

  function isDarkScheme() {
    const dt = document.documentElement.getAttribute('data-theme');
    if (dt === 'dark') return true;
    if (dt === 'light') return false;
    try {
      return Boolean(window.matchMedia && window.matchMedia('(prefers-color-scheme: dark)').matches);
    } catch {
      return false;
    }
  }

  function isReducedMotion() {
    try {
      return Boolean(window.matchMedia && window.matchMedia('(prefers-reduced-motion: reduce)').matches);
    } catch {
      return false;
    }
  }

  /* 3-Layer Canvas2D Snowfall Engine */
  let canvas = null;
  let ctx = null;
  let flakes = [];
  let rafId = 0;
  let lastTs = 0;
  let width = 0;
  let height = 0;
  let windBias = 0;
  let pointerBound = false;

  function makeFlake(randomY) {
    const rPick = Math.random();
    const layer = rPick < 0.50 ? 0 : rPick < 0.85 ? 1 : 2;
    const radius = layer === 0 ? 1.0 + Math.random() * 1.1 : layer === 1 ? 2.0 + Math.random() * 1.5 : 4.2 + Math.random() * 2.4;
    const speedY = layer === 0 ? 16 + Math.random() * 14 : layer === 1 ? 28 + Math.random() * 18 : 34 + Math.random() * 18;
    return {
      x: Math.random() * (width || 1200),
      y: randomY ? Math.random() * (height || 800) : -radius - Math.random() * 24,
      r: radius,
      layer,
      speedY,
      driftX: (Math.random() - 0.5) * 14,
      swayAmp: 8 + Math.random() * (layer === 2 ? 18 : 10),
      swayFreq: 0.6 + Math.random() * 0.9,
      phase: Math.random() * Math.PI * 2,
      rot: Math.random() * Math.PI * 2,
      rotSpeed: (Math.random() - 0.5) * 0.85,
      alpha: layer === 0 ? 0.36 + Math.random() * 0.28 : layer === 1 ? 0.54 + Math.random() * 0.26 : 0.68 + Math.random() * 0.24,
    };
  }

  function resizeCanvas() {
    if (!canvas) return;
    const dpr = Math.min(window.devicePixelRatio || 1, 2);
    width = window.innerWidth;
    height = window.innerHeight;
    canvas.width = Math.max(1, Math.floor(width * dpr));
    canvas.height = Math.max(1, Math.floor(height * dpr));
    ctx.setTransform(dpr, 0, 0, dpr, 0, 0);

    const targetCount = width >= 768 ? 66 : 34;
    if (flakes.length === 0) {
      for (let i = 0; i < targetCount; i++) flakes.push(makeFlake(true));
    } else if (flakes.length > targetCount) {
      flakes.length = targetCount;
    } else {
      while (flakes.length < targetCount) flakes.push(makeFlake(true));
    }
  }

  function drawCrystal(c, r) {
    c.beginPath();
    for (let i = 0; i < 6; i++) {
      const a = (i * Math.PI) / 3;
      const cos = Math.cos(a);
      const sin = Math.sin(a);
      c.moveTo(0, 0);
      c.lineTo(cos * r, sin * r);
      const bx = cos * r * 0.58;
      const by = sin * r * 0.58;
      const branch = r * 0.32;
      c.moveTo(bx, by);
      c.lineTo(bx + Math.cos(a + 0.55) * branch, by + Math.sin(a + 0.55) * branch);
      c.moveTo(bx, by);
      c.lineTo(bx + Math.cos(a - 0.55) * branch, by + Math.sin(a - 0.55) * branch);
    }
    c.stroke();
  }

  function renderFrame(dt) {
    if (!ctx || !width || !height) return;
    ctx.clearRect(0, 0, width, height);
    const dark = isDarkScheme();
    const baseRgb = dark ? '255,255,255' : '126,158,194';

    for (let i = 0; i < flakes.length; i++) {
      const f = flakes[i];
      if (dt > 0) {
        f.phase += dt * f.swayFreq;
        f.y += f.speedY * dt;
        f.x += (f.driftX + Math.sin(f.phase) * f.swayAmp + windBias * (f.layer + 1)) * dt;
        f.rot += f.rotSpeed * dt;
        if (f.y > height + f.r + 10) {
          flakes[i] = makeFlake(false);
          continue;
        }
        if (f.x < -f.r - 16) f.x = width + f.r + 8;
        else if (f.x > width + f.r + 16) f.x = -f.r - 8;
      }

      if (f.layer === 2) {
        ctx.save();
        ctx.translate(f.x, f.y);
        ctx.rotate(f.rot);
        ctx.strokeStyle = `rgba(${baseRgb},${f.alpha.toFixed(2)})`;
        ctx.lineWidth = 1.05;
        ctx.lineCap = 'round';
        drawCrystal(ctx, f.r);
        ctx.restore();
      } else {
        ctx.beginPath();
        ctx.arc(f.x, f.y, f.r, 0, Math.PI * 2);
        ctx.fillStyle = `rgba(${baseRgb},${f.alpha.toFixed(2)})`;
        ctx.fill();
        if (!dark && f.layer === 1) {
          ctx.beginPath();
          ctx.arc(f.x, f.y, f.r * 0.48, 0, Math.PI * 2);
          ctx.fillStyle = `rgba(255,255,255,${Math.min(0.95, f.alpha + 0.15).toFixed(2)})`;
          ctx.fill();
        }
      }
    }
  }

  function tick(ts) {
    rafId = 0;
    if (!isEnabled() || document.hidden || isReducedMotion()) return;
    if (!lastTs) lastTs = ts;
    const dt = Math.min(0.05, Math.max(0, (ts - lastTs) / 1000));
    lastTs = ts;
    windBias *= Math.pow(0.25, dt);
    renderFrame(dt);
    rafId = window.requestAnimationFrame(tick);
  }

  function startSnow() {
    if (!document.body) return;
    if (!canvas) {
      canvas = document.getElementById(SNOW_CANVAS_ID);
      if (!canvas) {
        canvas = document.createElement('canvas');
        canvas.id = SNOW_CANVAS_ID;
        canvas.setAttribute('aria-hidden', 'true');
        document.body.appendChild(canvas);
      }
      ctx = canvas.getContext('2d');
      resizeCanvas();
    }
    lastTs = 0;
    if (isReducedMotion()) {
      renderFrame(0);
      return;
    }
    if (!rafId && !document.hidden) {
      rafId = window.requestAnimationFrame(tick);
    }
  }

  function stopSnow() {
    if (rafId) {
      window.cancelAnimationFrame(rafId);
      rafId = 0;
    }
    lastTs = 0;
    if (ctx && width && height) {
      ctx.clearRect(0, 0, width, height);
    }
  }

  function onPointerMove(ev) {
    if (!width) return;
    const nx = (ev.clientX / width) * 2 - 1;
    windBias = nx * 12;
  }

  function syncPointerListener(enabled) {
    const want =
      enabled &&
      !isReducedMotion() &&
      Boolean(window.matchMedia && window.matchMedia('(hover: hover)').matches);
    if (want && !pointerBound) {
      document.addEventListener('pointermove', onPointerMove, { passive: true });
      pointerBound = true;
    } else if (!want && pointerBound) {
      document.removeEventListener('pointermove', onPointerMove);
      pointerBound = false;
      windBias = 0;
    }
  }

  /* Decorative DOM Accents */
  function mountDecorations() {
    const isWorkspace = Boolean(document.getElementById('wsApp'));
    const headerHost = document.querySelector('.site-header') || document.querySelector('.ws-topbar');
    if (headerHost && !document.getElementById(GARLAND_ID)) {
      const garland = document.createElement('div');
      garland.id = GARLAND_ID;
      garland.className = 'dm-xmas-garland';
      garland.setAttribute('aria-hidden', 'true');
      garland.innerHTML = buildGarlandMarkup();
      headerHost.appendChild(garland);
    }

    document.querySelectorAll('.brand-link, .ws-sidebar-brand, .intro-brand').forEach((el) => {
      if (!el.querySelector('.dm-santa-hat')) {
        el.insertAdjacentHTML('beforeend', SANTA_HAT_SVG);
      }
    });

    if (!isWorkspace && document.body && !document.getElementById(CORNER_TREE_ID)) {
      const tree = document.createElement('div');
      tree.id = CORNER_TREE_ID;
      tree.className = 'dm-xmas-corner-tree';
      tree.setAttribute('aria-hidden', 'true');
      tree.innerHTML = buildCornerTreeMarkup();
      document.body.appendChild(tree);
    }
  }

  function unmountDecorations() {
    const g = document.getElementById(GARLAND_ID);
    if (g) g.remove();
    const t = document.getElementById(CORNER_TREE_ID);
    if (t) t.remove();
    document.querySelectorAll('.dm-santa-hat').forEach((h) => h.remove());
  }

  function ensureMarketingFloatBtn() {
    if (document.getElementById('wsApp') || !document.body) return;
    if (document.getElementById(FLOAT_BTN_ID)) return;
    const btn = document.createElement('button');
    btn.type = 'button';
    btn.id = FLOAT_BTN_ID;
    btn.className = 'dm-xmas-float-btn';
    btn.setAttribute('data-xmas-toggle', '');
    btn.setAttribute('aria-label', '切换圣诞装饰与飘雪特效');
    btn.setAttribute('title', '切换圣诞装饰与飘雪特效');
    btn.innerHTML = SNOWFLAKE_BTN_SVG;
    document.body.appendChild(btn);
  }

  function syncToggleControls(enabled) {
    document.querySelectorAll('[data-xmas-toggle]').forEach((el) => {
      if (el.type === 'checkbox') {
        el.checked = enabled;
      } else {
        el.setAttribute('aria-pressed', String(enabled));
        el.setAttribute('title', enabled ? '关闭圣诞与飘雪特效' : '开启圣诞与飘雪特效');
      }
    });
  }

  function applyState(enabled) {
    document.documentElement.classList.toggle('dm-xmas-on', enabled);
    ensureMarketingFloatBtn();
    syncToggleControls(enabled);
    if (enabled) {
      mountDecorations();
      startSnow();
    } else {
      stopSnow();
      unmountDecorations();
    }
    syncPointerListener(enabled);
  }

  function setEnabled(enabled, persist = true) {
    const next = Boolean(enabled);
    if (persist) {
      try {
        localStorage.setItem(STORAGE_KEY, next ? '1' : '0');
      } catch {}
    }
    applyState(next);
    return next;
  }

  function toggle() {
    return setEnabled(!isEnabled(), true);
  }

  let initialized = false;
  function initChristmas() {
    applyState(isEnabled());
    if (initialized) return;
    initialized = true;

    document.addEventListener('change', (ev) => {
      const el = ev.target && ev.target.closest ? ev.target.closest('[data-xmas-toggle]') : null;
      if (!el || el.type !== 'checkbox') return;
      setEnabled(Boolean(el.checked), true);
    });

    document.addEventListener('click', (ev) => {
      const el = ev.target && ev.target.closest ? ev.target.closest('[data-xmas-toggle]') : null;
      if (!el || el.type === 'checkbox') return;
      toggle();
    });

    window.addEventListener('resize', () => {
      if (!canvas) return;
      resizeCanvas();
      if (isEnabled() && isReducedMotion()) renderFrame(0);
    }, { passive: true });

    document.addEventListener('visibilitychange', () => {
      if (document.hidden) stopSnow();
      else if (isEnabled()) startSnow();
    });

    window.addEventListener('storage', (ev) => {
      if (ev.key === STORAGE_KEY) applyState(isEnabled());
    });
  }

  window.DesktopMemoChristmas = {
    isEnabled,
    setEnabled,
    toggle,
    init: initChristmas,
  };

  if (document.readyState === 'loading') {
    document.addEventListener('DOMContentLoaded', initChristmas);
  } else {
    initChristmas();
  }
})();
