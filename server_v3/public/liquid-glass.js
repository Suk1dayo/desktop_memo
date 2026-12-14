/*!
 * DesktopMemo Liquid Glass (Beta) — Optical SDF Refraction & Specular Light
 * Refraction displacement map math ported from bilalgursen/liquid-glass (MIT License)
 * https://github.com/bilalgursen/liquid-glass
 */
(() => {
  'use strict';

  const STORAGE_KEY = 'dm_liquid_glass_beta';
  const FILTER_SVG_ID = 'dmLiquidGlassFilters';
  const SPECULAR_SELECTOR =
    '.btn, .ws-panel, .ws-quad-col, .ws-task-card, .ws-note-card, .ws-stat-card, .ws-ai-fab, .dm-theme-orb, .card, .showcase-window, .mini-card';

  const smoothstep = (a, b, x) => {
    const t = Math.min(Math.max((x - a) / (b - a), 0), 1);
    return t * t * (3 - 2 * t);
  };

  function sdBox(px, py, bx, by) {
    const dx = Math.abs(px) - bx;
    const dy = Math.abs(py) - by;
    return Math.hypot(Math.max(dx, 0), Math.max(dy, 0)) + Math.min(Math.max(dx, dy), 0);
  }

  function buildRefractionMap(width, height, radius, strength) {
    try {
      const w = Math.max(8, Math.round(width));
      const h = Math.max(8, Math.round(height));
      const canvas = document.createElement('canvas');
      canvas.width = w;
      canvas.height = h;
      const ctx = canvas.getContext('2d');
      if (!ctx) return null;

      const hx = w / 2;
      const hy = h / 2;
      const r = Math.min(radius, hx, hy);
      const minHalf = Math.min(hx, hy);
      const offsets = new Float32Array(w * h * 2);
      let max = 0;

      for (let y = 0; y < h; y++) {
        for (let x = 0; x < w; x++) {
          const px = x + 0.5 - hx;
          const py = y + 0.5 - hy;
          const d = sdBox(px, py, hx - r, hy - r) - r;
          const ratio = Math.min(Math.max(1 - Math.abs(d) / minHalf, 0), 1);
          const len = Math.max(Math.hypot(px, py), 0.0001);
          const k = strength * Math.pow(Math.min(ratio, 1), 8) * smoothstep(1.5, -0.5, d);
          const ox = (-px / len) * k * w;
          const oy = (-py / len) * k * h;
          const idx = (y * w + x) * 2;
          offsets[idx] = ox;
          offsets[idx + 1] = oy;
          max = Math.max(max, Math.abs(ox), Math.abs(oy));
        }
      }

      const scale = Math.max(max * 2, 1);
      const image = ctx.createImageData(w, h);
      for (let i = 0; i < w * h; i++) {
        image.data[i * 4] = Math.round((offsets[i * 2] / scale + 0.5) * 255);
        image.data[i * 4 + 1] = Math.round((offsets[i * 2 + 1] / scale + 0.5) * 255);
        image.data[i * 4 + 2] = 128;
        image.data[i * 4 + 3] = 255;
      }
      ctx.putImageData(image, 0, 0);
      return { href: canvas.toDataURL(), scale };
    } catch {
      return null;
    }
  }

  let filtersInjected = false;
  let svgRefractSupported = false;

  function createDisplacementFilter(svgNs, id, map) {
    const filter = document.createElementNS(svgNs, 'filter');
    filter.setAttribute('id', id);
    filter.setAttribute('x', '0%');
    filter.setAttribute('y', '0%');
    filter.setAttribute('width', '100%');
    filter.setAttribute('height', '100%');
    filter.setAttribute('color-interpolation-filters', 'sRGB');

    const feImg = document.createElementNS(svgNs, 'feImage');
    feImg.setAttribute('href', map.href);
    feImg.setAttribute('x', '0');
    feImg.setAttribute('y', '0');
    feImg.setAttribute('width', '100%');
    feImg.setAttribute('height', '100%');
    feImg.setAttribute('preserveAspectRatio', 'none');
    feImg.setAttribute('result', 'dm-refract-map');

    const feDisp = document.createElementNS(svgNs, 'feDisplacementMap');
    feDisp.setAttribute('in', 'SourceGraphic');
    feDisp.setAttribute('in2', 'dm-refract-map');
    feDisp.setAttribute('scale', map.scale.toFixed(2));
    feDisp.setAttribute('xChannelSelector', 'R');
    feDisp.setAttribute('yChannelSelector', 'G');

    filter.appendChild(feImg);
    filter.appendChild(feDisp);
    return filter;
  }

  function ensureRefractionFilters() {
    if (filtersInjected || !document.body) return;
    filtersInjected = true;

    const canSvgBackdrop =
      Boolean(window.chrome) &&
      typeof CSS !== 'undefined' &&
      typeof CSS.supports === 'function' &&
      CSS.supports('backdrop-filter', 'url(#dm-lg-card-refract) blur(1px)');

    if (!canSvgBackdrop) return;

    const cardMap = buildRefractionMap(192, 192, 28, 0.075);
    const pillMap = buildRefractionMap(144, 64, 32, 0.13);
    if (!cardMap || !pillMap) return;

    const svgNs = 'http://www.w3.org/2000/svg';
    let svgEl = document.getElementById(FILTER_SVG_ID);
    if (!svgEl) {
      svgEl = document.createElementNS(svgNs, 'svg');
      svgEl.setAttribute('id', FILTER_SVG_ID);
      svgEl.setAttribute('width', '0');
      svgEl.setAttribute('height', '0');
      svgEl.setAttribute('aria-hidden', 'true');
      svgEl.style.position = 'absolute';
      svgEl.style.width = '0';
      svgEl.style.height = '0';
      svgEl.style.pointerEvents = 'none';
      const defs = document.createElementNS(svgNs, 'defs');
      defs.appendChild(createDisplacementFilter(svgNs, 'dm-lg-card-refract', cardMap));
      defs.appendChild(createDisplacementFilter(svgNs, 'dm-lg-pill-refract', pillMap));
      svgEl.appendChild(defs);
      document.body.appendChild(svgEl);
    }

    svgRefractSupported = true;
    document.documentElement.classList.add('dm-lg-svg-refract');
  }

  let pointerBound = false;
  let rafId = 0;
  let lastPointerEvent = null;
  let activeSpecularEl = null;

  function flushSpecularLight() {
    rafId = 0;
    const ev = lastPointerEvent;
    if (!ev || !isEnabled()) return;
    const target = ev.target && ev.target.closest ? ev.target.closest(SPECULAR_SELECTOR) : null;
    if (activeSpecularEl && activeSpecularEl !== target) {
      activeSpecularEl.style.removeProperty('--lg-mx');
      activeSpecularEl.style.removeProperty('--lg-my');
      activeSpecularEl = null;
    }
    if (!target) return;
    const rect = target.getBoundingClientRect();
    if (!rect.width || !rect.height) return;
    const mx = Math.max(0, Math.min(100, ((ev.clientX - rect.left) / rect.width) * 100));
    const my = Math.max(0, Math.min(100, ((ev.clientY - rect.top) / rect.height) * 100));
    target.style.setProperty('--lg-mx', mx.toFixed(1) + '%');
    target.style.setProperty('--lg-my', my.toFixed(1) + '%');
    activeSpecularEl = target;
  }

  function handlePointerMove(ev) {
    lastPointerEvent = ev;
    if (!rafId) {
      rafId = window.requestAnimationFrame(flushSpecularLight);
    }
  }

  function syncSpecularListener(enabled) {
    const canHover = Boolean(
      window.matchMedia &&
        window.matchMedia('(hover: hover)').matches &&
        !window.matchMedia('(prefers-reduced-motion: reduce)').matches
    );
    const shouldBind = Boolean(enabled && canHover);
    if (shouldBind && !pointerBound) {
      document.addEventListener('pointermove', handlePointerMove, { passive: true });
      pointerBound = true;
    } else if (!shouldBind && pointerBound) {
      document.removeEventListener('pointermove', handlePointerMove);
      pointerBound = false;
      if (rafId) {
        window.cancelAnimationFrame(rafId);
        rafId = 0;
      }
      if (activeSpecularEl) {
        activeSpecularEl.style.removeProperty('--lg-mx');
        activeSpecularEl.style.removeProperty('--lg-my');
        activeSpecularEl = null;
      }
      lastPointerEvent = null;
    }
  }

  function isEnabled() {
    try {
      return localStorage.getItem(STORAGE_KEY) === '1';
    } catch {
      return document.documentElement.dataset.surface === 'liquid-glass';
    }
  }

  function syncToggleControls(enabled) {
    document.querySelectorAll('[data-liquid-glass-toggle]').forEach((el) => {
      if (el.type === 'checkbox') {
        el.checked = enabled;
      } else {
        el.setAttribute('aria-pressed', String(enabled));
        el.classList.toggle('active', enabled);
      }
    });
  }

  function applySurface(enabled) {
    if (enabled) {
      document.documentElement.setAttribute('data-surface', 'liquid-glass');
      ensureRefractionFilters();
      if (svgRefractSupported) {
        document.documentElement.classList.add('dm-lg-svg-refract');
      }
    } else {
      document.documentElement.removeAttribute('data-surface');
      document.documentElement.classList.remove('dm-lg-svg-refract');
    }
    syncSpecularListener(enabled);
    syncToggleControls(enabled);
  }

  function setEnabled(enabled, persist = true) {
    const next = Boolean(enabled);
    if (persist) {
      try {
        if (next) localStorage.setItem(STORAGE_KEY, '1');
        else localStorage.removeItem(STORAGE_KEY);
      } catch {}
    }
    applySurface(next);
    return next;
  }

  function toggle() {
    return setEnabled(!isEnabled(), true);
  }

  let initialized = false;
  function initLiquidGlass() {
    const enabled = isEnabled();
    applySurface(enabled);
    if (initialized) return;
    initialized = true;

    document.addEventListener('change', (ev) => {
      const toggleEl = ev.target && ev.target.closest ? ev.target.closest('[data-liquid-glass-toggle]') : null;
      if (!toggleEl || toggleEl.type !== 'checkbox') return;
      setEnabled(Boolean(toggleEl.checked), true);
    });

    document.addEventListener('click', (ev) => {
      const toggleEl = ev.target && ev.target.closest ? ev.target.closest('[data-liquid-glass-toggle]') : null;
      if (!toggleEl || toggleEl.type === 'checkbox') return;
      toggle();
    });

    window.addEventListener('storage', (ev) => {
      if (ev.key === STORAGE_KEY) {
        applySurface(isEnabled());
      }
    });
  }

  window.DesktopMemoLiquidGlass = {
    isEnabled,
    setEnabled,
    toggle,
    init: initLiquidGlass,
  };

  if (document.readyState === 'loading') {
    document.addEventListener('DOMContentLoaded', initLiquidGlass);
  } else {
    initLiquidGlass();
  }
})();
