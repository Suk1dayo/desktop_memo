/*!
 * DesktopMemo Liquid Glass (Beta) Adapter
 * Directly runs the verbatim bilalgursen/liquid-glass WebGL2 engine & DOM snapshot renderer
 * (MIT License — https://github.com/bilalgursen/liquid-glass)
 * Strictly preserves all original button sizes, paddings, heights and layout.
 */

const STORAGE_KEY = 'dm_liquid_glass_beta';
const VENDOR_VER = '3.12.4';

const PRESS_SCALE = 1.08;
const HOVER_SCALE = 1.04;
const HOVER_GROW = 0.08;
const MAX_GROW_PX = 6;
const PULSE = 0.16;
const SETTLE = { after: 120, apart: 50 };
const GROW = 24;
const GROW_WIDE = 128;

// Exact GlassCard optics from bilalgursen/liquid-glass/src/components/liquid-glass/glass-card.tsx
const CARD_OPTICS = {
  bendMode: 'radial',
  borderColor: '#000000',
  borderAlpha: 0,
  borderWidth: 0.95,
  outlineColor: '#000000',
  outlineAlpha: 0,
  outlineWidth: 0.1,
  frostMix: 1,
  frostEdge: 1,
  saturation: 1.5,
  refraction: 1,
  bendDepth: 0.7,
  bendCurve: 12,
  dispersion: 0,
  magnify: 0,
  light: 0,
  cursorLight: false,
  shadow: 0,
  dark: {
    tintColor: '#282828',
    tint: 0.62,
    borderColor: '#ffffff',
    borderAlpha: 0.45,
    outlineColor: '#000000',
    outlineAlpha: 0.17,
  },
};
const CARD_SHADOW = '0 16.5px 36px rgba(0, 0, 0, 0.08), 0 26.4px 55.9px rgba(0, 0, 0, 0.08)';

// Clear GlassButton optics tuned for legibility on both light and dark pages
const CLEAR_BTN_OPTICS = {
  tintColor: '#ffffff',
  borderColor: '#000000',
  borderAlpha: 0.08,
  borderWidth: 1,
  saturation: 1.35,
  dark: {
    tintColor: '#262522',
    tint: 0.56,
    borderColor: '#ffffff',
    borderAlpha: 0.24,
  },
};

let vendorPromise = null;
async function loadVendor() {
  if (!vendorPromise) {
    vendorPromise = Promise.all([
      import(`/vendor/liquid-glass/engine.js?v=${VENDOR_VER}`),
      import(`/vendor/liquid-glass/dom-snapshot.js?v=${VENDOR_VER}`),
    ]).then(([engineMod, snapMod]) => ({
      ...engineMod,
      ...snapMod,
    }));
  }
  return vendorPromise;
}

let settleFrom = 0;
let movedAt = 0;
function whenSettled(hold, take) {
  const settle = () => {
    const wait = Math.max(settleFrom, movedAt + SETTLE.after) - performance.now();
    if (wait > 0) return hold(window.setTimeout(settle, wait));
    settleFrom = performance.now() + SETTLE.apart;
    hold(0);
    take();
  };
  hold(window.setTimeout(settle, SETTLE.after));
}

function mountGlassHost(host, opts, vendor) {
  const engine = vendor.getGlassEngine();
  if (!engine || !host || !host.isConnected) return null;

  const {
    PULL,
    SPRINGS,
    clamp,
    cohesionSoftness,
    lerp,
    mixRgb,
    rgbCss,
    smooth,
    stepSpring,
    surfaceColorOf,
    drawAround,
    drawDom,
  } = vendor;

  const material = opts.material || 'clear';
  const clear = material === 'clear';
  const swell = opts.swell !== false;
  const pullEnabled = opts.pull !== false && swell;
  const tintVal = typeof opts.tint === 'number' ? opts.tint : 0.6;
  const blurVal = typeof opts.blur === 'number' ? opts.blur : 0;
  const backdropSel = opts.backdrop || undefined;
  const optics = opts.optics;
  const roomX = 0;
  const roomY = 0;
  const fixedWidth = false;

  const canvas = document.createElement('canvas');
  canvas.setAttribute('aria-hidden', 'true');
  canvas.dataset.lgCanvas = '1';
  canvas.style.cssText = 'position:absolute;z-index:-1;max-width:none;pointer-events:none;width:0;height:0;';
  host.prepend(canvas);

  let shadowSpan = null;
  if (opts.cardShadow) {
    shadowSpan = document.createElement('span');
    shadowSpan.setAttribute('aria-hidden', 'true');
    shadowSpan.dataset.lgCardShadow = '1';
    shadowSpan.style.cssText =
      'pointer-events:none;position:absolute;inset:0;border-radius:inherit;z-index:-2;box-shadow:' +
      CARD_SHADOW +
      ';';
    host.appendChild(shadowSpan);
  }

  host.dataset.glassHost = '';

  const ctx = canvas.getContext('2d');
  if (!ctx) {
    canvas.remove();
    if (shadowSpan) shadowSpan.remove();
    delete host.dataset.glassHost;
    return null;
  }

  let w = 0;
  let h = 0;
  let corner = null;
  let corners = null;
  let surface = [1, 1, 1];
  let color = [
    [1, 1, 1],
    [1, 1, 1],
  ];
  let border = null;
  let borderAlpha = 1;
  let outline = null;
  let darkGlass = false;
  let colorT = 1;
  let unpaintable = false;
  let sampled = false;
  let pressed = false;
  let hovered = false;
  let ready = false;

  const page = {
    canvas: document.createElement('canvas'),
    ctx: null,
    key: '',
    at: 0,
    stale: true,
    fill: '',
    size: '',
    lx: 0,
    ly: 0,
    sx: 0,
    sy: 0,
    pinned: [],
    painted: [],
    pins: [],
    rigid: false,
    ex: 0,
    ey: 0,
    a: 1,
    d: 1,
    e: 0,
    f: 0,
    box: { left: 0, top: 0, right: 0, bottom: 0 },
    read: '',
    scrolled: false,
    timer: 0,
    near: undefined,
  };

  const press = { x: 0, v: 0 };
  const growX = { x: 0, v: 0 };
  const growY = { x: 0, v: 0 };
  const scale = { x: 1, v: 0 };
  let settle = 0;
  let unstretched = '';
  let unstretchedAt = '';

  const maxScale = () => 1 + (2 * MAX_GROW_PX) / Math.max(w, 1);

  const view = {
    canvas,
    ctx,
    dirty: true,
    visible: true,
    button: swell,
    pull: pullEnabled,
    grow: 1,
    step: (dt, still) => {
      if (still) {
        press.x = growX.x = growY.x = press.v = growX.v = growY.v = 0;
        settle = 0;
        scale.x = 1;
        view.grow = 1;
        if (colorT !== 1) view.dirty = true;
        colorT = 1;
        return false;
      }
      const greeting = settle > 0;
      settle = Math.max(0, settle - dt);
      const hov = hovered || greeting ? 1 : 0;
      const down = pressed || (swell && view.held === true) || greeting;
      const target = down ? Math.min(PRESS_SCALE, maxScale()) : hov ? Math.min(HOVER_SCALE, maxScale()) : 1;
      const a = stepSpring(press, down ? 1 : 0, SPRINGS.press, dt);
      const b = stepSpring(growX, hov, SPRINGS.hoverX, dt);
      const c = stepSpring(growY, hov, SPRINGS.hoverY, dt);
      const d = stepSpring(scale, target, SPRINGS.press, dt);
      view.grow = scale.x;
      const fading = 1 - colorT > 0.004;
      colorT = fading ? colorT + (1 - colorT) * Math.min(1, dt * 14) : 1;
      return a || b || c || d || greeting || fading;
    },
    lens: (refresh) => {
      if (refresh) {
        w = host.offsetWidth;
        h = host.offsetHeight;
        const style = getComputedStyle(host);
        const pxOf = (rounding) =>
          rounding.endsWith('%') ? (Math.min(w, h) * parseFloat(rounding)) / 100 : parseFloat(rounding) || 0;
        const px = pxOf(style.borderTopLeftRadius);
        corner = px >= Math.min(w, h) / 2 - 0.5 ? null : px;
        const four = [
          px,
          pxOf(style.borderTopRightRadius),
          pxOf(style.borderBottomRightRadius),
          pxOf(style.borderBottomLeftRadius),
        ];
        corners = corner !== null && four.some((r) => Math.abs(r - px) > 0.01) ? four : null;

        const s = engine.resolveColor(surfaceColorOf(host.parentElement));
        surface = [s[0], s[1], s[2]];

        if (clear) {
          const luminance = 0.2126 * surface[0] + 0.7152 * surface[1] + 0.0722 * surface[2];
          const custom =
            (luminance > 0.5 ? optics?.tintColor : optics?.dark?.tintColor || optics?.tintColor) || '';
          const t = custom ? engine.resolveColor(custom) : null;
          const tc = t ? [t[0], t[1], t[2]] : luminance > 0.5 ? [1, 1, 1] : [0, 0, 0];
          const tone = 0.2126 * tc[0] + 0.7152 * tc[1] + 0.0722 * tc[2] > 0.5 ? 'light' : 'dark';
          if (host.dataset.glassTone !== tone) host.dataset.glassTone = tone;
          darkGlass = tone === 'dark';
          color = [tc, tc];

          const line = darkGlass ? { ...optics, ...optics?.dark } : optics;
          const bc =
            line?.borderColor && (line.borderAlpha ?? 0) > 0 ? engine.resolveColor(line.borderColor) : null;
          border = bc ? [[bc[0], bc[1], bc[2]], [bc[0], bc[1], bc[2]]] : null;
          borderAlpha = bc ? clamp((line?.borderAlpha ?? 0) * bc[3]) : 1;
          const oc = (line?.outlineAlpha ?? 0) > 0 ? engine.resolveColor(line?.outlineColor || '#000000') : null;
          outline = oc ? { color: [oc[0], oc[1], oc[2]], alpha: clamp((line?.outlineAlpha ?? 0) * oc[3]) } : null;
          colorT = 1;
          sampled = true;
        } else {
          const had = 'glassReady' in host.dataset;
          const transition = host.style.transition;
          host.style.transition = 'none';
          if (had) delete host.dataset.glassReady;
          const st = getComputedStyle(host);
          const fill = engine.resolveColor(st.backgroundColor);
          const bw = st.borderTopStyle === 'solid' ? parseFloat(st.borderTopWidth) || 0 : 0;
          const bc = engine.resolveColor(st.borderTopColor);
          const cannot = st.backgroundImage !== 'none' || (st.borderTopStyle !== 'solid' && st.borderTopStyle !== 'none');
          if (had) {
            host.dataset.glassReady = '';
            void getComputedStyle(host).backgroundColor;
          }
          host.style.transition = transition;
          const next = mixRgb(surface, [fill[0], fill[1], fill[2]], fill[3]);
          const nextBorder = bw > 0 && bc[3] > 0.02 ? mixRgb(next, [bc[0], bc[1], bc[2]], bc[3]) : null;
          unpaintable = cannot || (fill[3] < 0.02 && !nextBorder);
          const now = sampled ? mixRgb(color[0], color[1], colorT) : next;
          const nowBorder = sampled && border ? mixRgb(border[0], border[1], colorT) : (nextBorder ?? next);
          const changed =
            sampled && (now.some((v, i) => Math.abs(v - next[i]) > 0.004) || !!border !== !!nextBorder);
          color = [now, next];
          border = nextBorder ? [nowBorder, nextBorder] : null;
          colorT = changed ? 0 : 1;
          sampled = true;
          if (changed) engine.wake();
        }
      }

      if (w < 2 || h < 2) return null;
      if (unpaintable) {
        if (ready) {
          ready = false;
          delete host.dataset.glassReady;
        }
        return null;
      }

      const p = clamp(press.x, -0.12, 1.15);
      const s = Math.max(0.5, scale.x);
      const k = lerp(1, Math.min(PRESS_SCALE, maxScale()), p) / s;
      const grow = (h * HOVER_GROW) / s;
      const sh = Math.max(1, h);
      const hy = (h / 2) * k + grow * growY.x;
      const reach = (w / 2) * k + grow * growX.x;

      const px = view.pulled?.sx ?? 1;
      const py = view.pulled?.sy ?? 1;
      const most = px === 1 && py === 1 ? 0 : Math.max(w, h) <= PULL.smallUntil ? PULL.smallStretchMax : PULL.stretchMax;
      const melt = swell ? Math.ceil(cohesionSoftness(h) / 4) + 3 : 0;
      const tuned = optics;
      const cast = (tuned?.shadow ?? 1) > 0;
      const softly = (swell ? 34 : 34 * 0.6) * Math.max(0.05, tuned?.shadowSoftness ?? 1) * 1.5;
      const below = ((swell ? 22 : 22 * 0.5) * Math.max(0, tuned?.shadowOffset ?? 1) * 1.6 + softly) / 120;
      const beside = cast && (tuned?.shadowSoftness ?? 1) > 1 ? Math.ceil((sh * softly) / 120) + 8 : 0;

      const besideFor = (stretch) => Math.max(8, Math.ceil(reach * (1 + stretch) - w / 2 + 2), melt, beside);
      const aboveFor = (stretch) => Math.max(10, Math.ceil(hy * (1 + stretch) - h / 2 + 2), melt, Math.ceil(beside / 3));
      const padX = besideFor(most);
      const above = aboveFor(most);
      const padBottom = !cast ? above : Math.round(sh * Math.max(0.8, below + 0.08) + 4) + (beside ? 8 : 0);
      const padTop = above + (roomX > 0 || roomY > 0 ? (GROW - ((Math.ceil(h) + above + padBottom) % GROW)) % GROW : 0);
      const pullRoom = most ? { x: padX - besideFor(0), top: above - aboveFor(0) } : undefined;
      const spare = roomX > 0 && !fixedWidth ? (GROW_WIDE - ((Math.ceil(w) + 2 * padX) % GROW_WIDE)) % GROW_WIDE : 0;
      const origin = `${padX + w / 2}px ${padTop + h / 2}px`;
      const undo = px === 1 && py === 1 ? '' : `${(1 / px).toFixed(6)} ${(1 / py).toFixed(6)}`;
      if (undo !== unstretched || (undo && origin !== unstretchedAt)) {
        canvas.style.transformOrigin = unstretchedAt = origin;
        canvas.style.scale = unstretched = undo;
      }

      const rect = host.getBoundingClientRect();
      const pc = clamp(press.x);
      const unit = sh / 120;
      const bevel = lerp(120 * 0.42, 62, pc);
      const radius = corner === null ? 999 : corner * (hy / (h / 2));
      const each = corners ? corners.map((r) => r * (hy / (h / 2))) : undefined;
      const strength = Math.max(clamp(optics?.light ?? 1, 0, 3), 1e-4);

      return {
        left: -padX - host.clientLeft,
        top: -padTop - host.clientTop,
        width: w + 2 * padX + spare,
        height: h + padTop + padBottom,
        room: pullRoom,
        unit,
        cx: padX + w / 2,
        cy: padTop + h / 2,
        hx: ((w / 2) * k + grow * growX.x) * px,
        hy: hy * py,
        radius,
        corners: each,
        bodyX: 0,
        bevel: (corner === null ? bevel : Math.min(bevel, (radius / unit) * 1.2)) * Math.max(0.05, optics?.bevel ?? 1),
        band: corner === null ? undefined : bevel * 0.35 * Math.max(0.05, optics?.bendDepth ?? 1),
        shadow: (0.12 * lerp(0.55, 1, pc) * Math.max(0, optics?.shadow ?? 1)) / strength,
        shadowSoftness: 34 * lerp(0.6, 1, pc) * Math.max(0.05, optics?.shadowSoftness ?? 1),
        shadowOffset: 22 * lerp(0.5, 1, pc) * Math.max(0, optics?.shadowOffset ?? 1),
        shadowFlush: optics?.shadowFlush,
        strength,
        tune: optics && {
          rim: optics.rim,
          rimWidth: optics.rimWidth,
          fresnel: optics.fresnel,
          inner: optics.inner,
          reflection: optics.reflection,
          caustic: optics.caustic,
          mirror: optics.mirror,
          bendCurve: optics.bendCurve,
          bendDepth: optics.bendDepth,
          saturation: optics.saturation,
          frostEdge: optics.frostEdge,
        },
        color: mixRgb(color[0], color[1], colorT),
        border: border ? mixRgb(border[0], border[1], colorT) : undefined,
        borderAlpha: clear ? borderAlpha : undefined,
        borderWidth: clear ? optics?.borderWidth : undefined,
        outline: clear && outline ? { ...outline, width: Math.max(0, optics?.outlineWidth ?? 1) } : undefined,
        surface,
        edgeClear: 0.2,
        cursorLight: optics?.cursorLight ?? true,
        pointerLight: true,
        reflection: !clear
          ? undefined
          : {
              height: sh,
              live: false,
              paint: (around, reachPx) => {
                const r = host.getBoundingClientRect();
                const box = {
                  left: r.left + (r.width - w) / 2 - padX,
                  top: r.top + (r.height - h) / 2 - padTop,
                  width: w + 2 * padX + spare,
                  height: h + padTop + padBottom,
                };
                drawAround(around, (backdropSel ? host.closest(backdropSel) : null) ?? document.body, box, reachPx, {
                  skip: (el) => el === host || el.hasAttribute('data-glass-skip') || el.hasAttribute('data-lg-canvas'),
                  onStale: dirty,
                });
              },
            },
        refraction: clear
          ? {
              paint: (back) => {
                back.translate(padX, padTop);
                const fill = rgbCss(surface);
                const recoloured = fill !== page.fill;
                page.fill = fill;
                back.fillStyle = fill;
                back.fillRect(-padX, -padTop, w + 2 * padX + spare, h + padTop + padBottom);
                const root = (backdropSel ? host.closest(backdropSel) : null) ?? document.body;
                const r = host.getBoundingClientRect();
                const lx = r.left + (r.width - w) / 2;
                const ly = r.top + (r.height - h) / 2;
                const target = back.canvas;
                const key = `${target.width}:${target.height}:${Math.round(lx * 2)}:${Math.round(ly * 2)}:${Math.round(scrollX)}:${Math.round(scrollY)}`;
                const now = performance.now();
                if (!page.ctx) page.ctx = page.canvas.getContext('2d');
                const region = { left: lx - padX, top: ly - padTop, right: lx + w + padX, bottom: ly + h + padBottom };
                const dx = lx - page.lx + scrollX - page.sx;
                const dy = ly - page.ly + scrollY - page.sy;
                const touching = page.pinned.filter((el) => {
                  const b = el.getBoundingClientRect();
                  return b.width > 0 && b.height > 0 && b.right > region.left && b.left < region.right && b.bottom > region.top && b.top < region.bottom;
                });
                const still =
                  scrollX === page.sx && scrollY === page.sy
                    ? touching.every((el) => page.painted.includes(el))
                    : page.rigid &&
                      !touching.length &&
                      !page.pins.some((b) => b.right > dx - padX && b.left < dx + w + padX && b.bottom > dy - padTop && b.top < dy + h + padBottom);
                const rides = !still ? false : page.size === `${target.width}:${target.height}` && Math.abs(dx) < 0.05 && Math.abs(dy) < 0.05;
                const at = back.getTransform();
                const moved = key !== page.key;
                const byScroll = page.scrolled;
                page.scrolled = false;
                if (page.near !== view.near) {
                  page.near = view.near;
                  page.stale = true;
                }
                const aged = now - page.at > 120;
                const carried = rides && byScroll;
                const again = !!page.ctx && (page.stale || (moved && !rides) || (aged && !carried));
                clearTimeout(page.timer);
                page.timer = 0;
                if (page.ctx && again) {
                  page.stale = false;
                  page.key = key;
                  page.at = now;
                  page.size = `${target.width}:${target.height}`;
                  page.lx = lx;
                  page.ly = ly;
                  page.sx = scrollX;
                  page.sy = scrollY;
                  page.ex = 0;
                  page.ey = 0;
                  page.a = at.a;
                  page.d = at.d;
                  page.e = at.e;
                  page.f = at.f;
                  page.box = { left: -padX, top: -padTop, right: w + padX, bottom: h + padBottom };
                  if (page.canvas.width !== target.width || page.canvas.height !== target.height) {
                    page.canvas.width = target.width;
                    page.canvas.height = target.height;
                  }
                  const pc2 = page.ctx;
                  pc2.setTransform(1, 0, 0, 1, 0, 0);
                  pc2.clearRect(0, 0, page.canvas.width, page.canvas.height);
                  pc2.setTransform(at.a, at.b, at.c, at.d, at.e, at.f);
                  const found = { pinned: [], touched: false, loose: false };
                  drawDom(pc2, root, {
                    origin: { left: lx, top: ly },
                    region,
                    pinnedIn: region,
                    skip: (el) => el === host || el.hasAttribute('data-glass-skip') || el.hasAttribute('data-lg-canvas') || !!view.near?.includes(el),
                    onStale: () => {
                      page.stale = true;
                      view.dirty = true;
                      engine.wake();
                    },
                    found,
                  });
                  page.pinned = found.pinned;
                  page.rigid = !found.loose;
                  page.painted = [];
                  page.pins = [];
                  for (const el of found.touched ? found.pinned : []) {
                    const b = el.getBoundingClientRect();
                    if (!(b.width > 0 && b.height > 0 && b.right > region.left && b.left < region.right && b.bottom > region.top && b.top < region.bottom)) continue;
                    page.painted.push(el);
                    page.pins.push({ left: b.left - lx, top: b.top - ly, right: b.right - lx, bottom: b.bottom - ly });
                  }
                }
                back.save();
                back.setTransform(1, 0, 0, 1, 0, 0);
                back.drawImage(page.canvas, 0, 0);
                back.restore();
                if (carried && aged && !again) {
                  whenSettled(
                    (timer) => (page.timer = timer),
                    () => {
                      page.stale = true;
                      view.repaint = true;
                      engine.wake();
                    }
                  );
                }
                const read = `${target.width}:${target.height}:0:0`;
                const shifted = read !== page.read;
                page.read = read;
                if (shifted) movedAt = now;
                return again || recoloured || shifted;
              },
              refract: lerp(44, 37, pc) * Math.max(0, optics?.refraction ?? 1),
              magnify: Math.max(0, optics?.magnify ?? 0),
              dispersion: Math.max(0, optics?.dispersion ?? 0.12),
              blurCenter: Math.max(0, optics?.clearBlur ?? 0.35),
              blurEdge: Math.max(0, optics?.clearBlurEdge ?? 2.2),
              frost: clamp(darkGlass ? (optics?.dark?.tint ?? tintVal) : tintVal),
              blur: blurVal,
              blurMix: optics?.frostMix,
              radial: optics?.bendMode === 'radial' ? 0.065 * Math.max(0, optics?.refraction ?? 1) : undefined,
            }
          : undefined,
        screenX: rect.left + rect.width / 2,
        screenY: rect.top + rect.height / 2,
        scale: rect.width / Math.max(w * px, 1e-3),
      };
    },
    drawn: () => {
      if (ready) return;
      ready = true;
      host.dataset.glassReady = '';
    },
    lost: () => {
      delete host.dataset.glassReady;
      view.grow = 1;
    },
  };

  const isDisabled = () => host.matches(":disabled, [aria-disabled='true']");
  const dirty = () => {
    view.dirty = true;
    engine.wake();
  };
  const onDown = () => {
    if (!swell || isDisabled()) return;
    pressed = true;
    engine.wake();
  };
  const onUp = () => {
    pressed = false;
    engine.wake();
  };
  const onEnter = (e) => {
    if (!swell || e.pointerType !== 'mouse' || isDisabled()) return;
    hovered = true;
    dirty();
  };
  const onLeave = () => {
    pressed = false;
    hovered = false;
    dirty();
  };

  host.addEventListener('pointerdown', onDown);
  host.addEventListener('pointerup', onUp);
  host.addEventListener('pointercancel', onUp);
  host.addEventListener('pointerenter', onEnter);
  host.addEventListener('pointerleave', onLeave);

  const io = new IntersectionObserver(([entry]) => {
    view.visible = entry.isIntersecting;
    dirty();
  });
  io.observe(host);

  const ro = new ResizeObserver(dirty);
  ro.observe(host);

  host.addEventListener('glass-measure', dirty);

  const mo = new MutationObserver(dirty);
  mo.observe(host, {
    childList: false,
    attributes: true,
    attributeFilter: ['class', 'disabled', 'aria-pressed', 'aria-checked', 'aria-selected', 'aria-expanded', 'data-state'],
  });

  const onScroll = (e) => {
    const box = e.target instanceof Element ? e.target : null;
    if (!box) page.scrolled = true;
    else if (box.contains(host)) page.stale = true;
    else {
      const a = box.getBoundingClientRect();
      const b = canvas.getBoundingClientRect();
      if (!(a.right > b.left && a.left < b.right && a.bottom > b.top && a.top < b.bottom)) return;
    }
    view.repaint = true;
    engine.wake();
  };
  if (clear) window.addEventListener('scroll', onScroll, { passive: true, capture: true });

  engine.add(view);

  return () => {
    engine.remove(view);
    clearTimeout(page.timer);
    io.disconnect();
    ro.disconnect();
    mo.disconnect();
    host.removeEventListener('glass-measure', dirty);
    if (clear) window.removeEventListener('scroll', onScroll, { capture: true });
    host.removeEventListener('pointerdown', onDown);
    host.removeEventListener('pointerup', onUp);
    host.removeEventListener('pointercancel', onUp);
    host.removeEventListener('pointerenter', onEnter);
    host.removeEventListener('pointerleave', onLeave);
    canvas.remove();
    if (shadowSpan) shadowSpan.remove();
    delete host.dataset.glassHost;
    delete host.dataset.glassReady;
    delete host.dataset.glassTone;
    host.style.scale = '';
    host.style.translate = '';
  };
}

const mountedHosts = new Map();
let domObserver = null;
let themeObserver = null;
let syncRaf = 0;

function isHostEligible(el) {
  if (!el || !el.isConnected) return false;
  if (el.hasAttribute('data-glass-skip')) return false;
  if (el.closest('.hidden, [hidden]')) return false;
  const rect = el.getBoundingClientRect();
  return rect.width >= 18 && rect.height >= 18;
}

function classifyHost(el) {
  const inDialog = Boolean(el.closest('dialog'));
  const backdrop = inDialog ? 'dialog' : undefined;

  if (el.matches('.btn-primary, .btn-danger, .ws-ai-fab, .ws-pill.active')) {
    return {
      key: `tinted:${backdrop || 'doc'}`,
      opts: { material: 'tinted', swell: true, pull: true, backdrop },
    };
  }
  if (el.matches('.btn-secondary, .dm-theme-orb, .dm-nav-menu-btn, .ws-pill')) {
    return {
      key: `clear-btn:${backdrop || 'doc'}`,
      opts: {
        material: 'clear',
        tint: 0.52,
        blur: 1.5,
        swell: true,
        pull: true,
        backdrop,
        optics: CLEAR_BTN_OPTICS,
      },
    };
  }
  if (el.matches('.ws-panel, .ws-quad-col, .ws-note-card, .ws-stat-card, .ws-guest-card, .card, .showcase-window')) {
    return {
      key: `card:${backdrop || 'doc'}`,
      opts: {
        material: 'clear',
        tint: 0.80,
        blur: 3,
        swell: false,
        pull: false,
        backdrop,
        cardShadow: true,
        optics: CARD_OPTICS,
      },
    };
  }
  return null;
}

const HOST_SELECTOR =
  '.btn-primary, .btn-danger, .ws-ai-fab, .btn-secondary, .dm-theme-orb, .dm-nav-menu-btn, .ws-pill, .ws-panel, .ws-quad-col, .ws-note-card, .ws-stat-card, .ws-guest-card, .card, .showcase-window';

function unmountAll() {
  if (syncRaf) {
    window.cancelAnimationFrame(syncRaf);
    syncRaf = 0;
  }
  if (domObserver) {
    domObserver.disconnect();
    domObserver = null;
  }
  if (themeObserver) {
    themeObserver.disconnect();
    themeObserver = null;
  }
  for (const [, entry] of mountedHosts) {
    try {
      entry.destroy();
    } catch {}
  }
  mountedHosts.clear();
}

async function syncMountedHosts() {
  syncRaf = 0;
  if (!isEnabled()) {
    unmountAll();
    return;
  }

  let vendor;
  try {
    vendor = await loadVendor();
  } catch {
    return;
  }
  if (!isEnabled()) return;

  const candidates = new Set(document.querySelectorAll(HOST_SELECTOR));

  for (const [el, entry] of [...mountedHosts.entries()]) {
    const spec = candidates.has(el) && isHostEligible(el) ? classifyHost(el) : null;
    if (!spec || spec.key !== entry.key) {
      entry.destroy();
      mountedHosts.delete(el);
    }
  }

  for (const el of candidates) {
    if (mountedHosts.has(el) || !isHostEligible(el)) continue;
    const spec = classifyHost(el);
    if (!spec) continue;
    const destroy = mountGlassHost(el, spec.opts, vendor);
    if (destroy) {
      mountedHosts.set(el, { key: spec.key, destroy });
    }
  }
}

function scheduleSync() {
  if (!isEnabled() || syncRaf) return;
  syncRaf = window.requestAnimationFrame(syncMountedHosts);
}

function refreshAllColors() {
  for (const [el] of mountedHosts) {
    el.dispatchEvent(new Event('glass-measure'));
  }
}

function ensureObservers() {
  if (!domObserver && document.body) {
    domObserver = new MutationObserver(() => {
      scheduleSync();
    });
    domObserver.observe(document.body, {
      childList: true,
      subtree: true,
      attributes: true,
      attributeFilter: ['class', 'hidden', 'open'],
    });
  }
  if (!themeObserver) {
    themeObserver = new MutationObserver(() => {
      refreshAllColors();
    });
    themeObserver.observe(document.documentElement, {
      attributes: true,
      attributeFilter: ['data-theme'],
    });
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
    ensureObservers();
    scheduleSync();
  } else {
    document.documentElement.removeAttribute('data-surface');
    unmountAll();
  }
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
  applySurface(isEnabled());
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

  if (window.matchMedia) {
    const mq = window.matchMedia('(prefers-color-scheme: dark)');
    if (typeof mq.addEventListener === 'function') {
      mq.addEventListener('change', refreshAllColors);
    }
  }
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
