(() => {
  'use strict';

  const STORAGE_KEY = 'color-scheme';
  const LEGACY_KEY = 'dm_theme_v3';

  function readStoredScheme() {
    try {
      const val = localStorage.getItem(STORAGE_KEY);
      if (val === 'light' || val === 'dark') return val;
      const legacy = localStorage.getItem(LEGACY_KEY);
      if (legacy === 'light' || legacy === 'dark') {
        localStorage.setItem(STORAGE_KEY, legacy);
        localStorage.removeItem(LEGACY_KEY);
        return legacy;
      }
      if (legacy === 'system') {
        localStorage.removeItem(LEGACY_KEY);
      }
    } catch {}
    return null;
  }

  function writeStoredScheme(value) {
    try {
      if (value === 'light' || value === 'dark') {
        localStorage.setItem(STORAGE_KEY, value);
      } else {
        localStorage.removeItem(STORAGE_KEY);
      }
      localStorage.removeItem(LEGACY_KEY);
    } catch {}
  }

  function getSystemScheme() {
    try {
      return window.matchMedia && window.matchMedia('(prefers-color-scheme: dark)').matches ? 'dark' : 'light';
    } catch {
      return 'light';
    }
  }

  function resolveScheme(pref) {
    if (pref === 'light' || pref === 'dark') return pref;
    return getSystemScheme();
  }

  function normalizePref(input) {
    if (input === 'light' || input === 'dark') return input;
    return 'light dark';
  }

  function buildOrbMarkup() {
    return (
      '<svg class="dm-orb-svg" viewBox="0 0 28 28" width="22" height="22" fill="none" aria-hidden="true">' +
        '<g class="dm-orb-sun">' +
          '<circle cx="14" cy="14" r="4.6" fill="currentColor" fill-opacity="0.16" stroke="currentColor" stroke-width="1.85"/>' +
          '<path d="M14 2.8v2.6M14 22.6v2.6M2.8 14h2.6M22.6 14h2.6M6.08 6.08l1.84 1.84M20.08 20.08l1.84 1.84M21.92 6.08l-1.84 1.84M7.92 20.08l-1.84 1.84" stroke="currentColor" stroke-width="1.85" stroke-linecap="round"/>' +
        '</g>' +
        '<g class="dm-orb-moon">' +
          '<path d="M21.1 16.35A7.6 7.6 0 0 1 11.65 6.9a7.75 7.75 0 1 0 9.45 9.45Z" fill="currentColor" fill-opacity="0.18" stroke="currentColor" stroke-width="1.8" stroke-linejoin="round"/>' +
          '<path d="M19.8 5.2l.45 1.35 1.35.45-1.35.45-.45 1.35-.45-1.35-1.35-.45 1.35-.45.45-1.35Z" fill="currentColor"/>' +
          '<circle cx="22.8" cy="11.2" r="0.95" fill="currentColor"/>' +
        '</g>' +
      '</svg>' +
      '<span class="visually-hidden dm-orb-sr">切换明暗主题</span>'
    );
  }

  function hydrateOrbButtons() {
    document.querySelectorAll('[data-theme-toggle]').forEach((btn) => {
      if (!btn.querySelector('.dm-orb-svg')) {
        btn.innerHTML = buildOrbMarkup();
      }
    });
  }

  function syncUiIndicators(pref) {
    const norm = normalizePref(pref);
    const resolved = resolveScheme(norm);
    const choiceVal = norm === 'light' || norm === 'dark' ? norm : 'system';

    const meta = document.querySelector('meta[name="color-scheme"]');
    if (meta) meta.content = norm;

    if (norm === 'light' || norm === 'dark') {
      document.documentElement.setAttribute('data-theme', norm);
    } else {
      document.documentElement.removeAttribute('data-theme');
    }

    document.querySelectorAll('[data-theme-option]').forEach((btn) => {
      const active = btn.dataset.themeOption === norm;
      btn.classList.toggle('active', active);
      btn.setAttribute('aria-checked', String(active));
    });

    document.querySelectorAll('.theme-seg-btn, [data-theme-choice]').forEach((btn) => {
      const active = btn.dataset.themeChoice === choiceVal;
      btn.classList.toggle('active', active);
      btn.setAttribute('aria-pressed', String(active));
    });

    hydrateOrbButtons();
    const actionLabel = resolved === 'dark' ? '切换至浅色模式' : '切换至深色模式';
    document.querySelectorAll('[data-theme-toggle]').forEach((btn) => {
      btn.setAttribute('aria-label', actionLabel);
      btn.setAttribute('title', actionLabel + (norm === 'light dark' ? '（当前跟随系统）' : ''));
      btn.setAttribute('aria-pressed', String(resolved === 'dark'));
      const sr = btn.querySelector('.dm-orb-sr');
      if (sr) sr.textContent = actionLabel;
    });
  }

  function applyTheme(pref, persist = true) {
    const norm = normalizePref(pref);
    if (persist) {
      writeStoredScheme(norm === 'light dark' ? null : norm);
    }
    syncUiIndicators(norm);
  }

  function computeOriginFromEvent(triggerEl, ev) {
    if (ev && typeof ev.clientX === 'number' && typeof ev.clientY === 'number' && (ev.clientX !== 0 || ev.clientY !== 0)) {
      return { x: ev.clientX, y: ev.clientY };
    }
    if (triggerEl && typeof triggerEl.getBoundingClientRect === 'function') {
      const r = triggerEl.getBoundingClientRect();
      return { x: r.left + r.width / 2, y: r.top + r.height / 2 };
    }
    return { x: window.innerWidth / 2, y: 32 };
  }

  function runFallbackRipple(x, y, maxRadius) {
    if (!document.body) return;
    const ripple = document.createElement('div');
    ripple.className = 'dm-theme-ripple-fallback';
    const size = Math.ceil(maxRadius * 2);
    ripple.style.width = `${size}px`;
    ripple.style.height = `${size}px`;
    ripple.style.left = `${x - maxRadius}px`;
    ripple.style.top = `${y - maxRadius}px`;
    document.body.appendChild(ripple);
    const anim = ripple.animate(
      [
        { transform: 'scale(0.02)', opacity: 0.45 },
        { transform: 'scale(1)', opacity: 0 },
      ],
      { duration: 500, easing: 'cubic-bezier(0.22, 1, 0.36, 1)', fill: 'forwards' }
    );
    anim.finished.catch(() => {}).finally(() => ripple.remove());
  }

  function transitionToTheme(nextPref, triggerEl, ev) {
    const norm = normalizePref(nextPref);
    const currentStored = readStoredScheme() || 'light dark';
    if (norm === currentStored) {
      syncUiIndicators(norm);
      return;
    }

    const reduceMotion = Boolean(
      window.matchMedia && window.matchMedia('(prefers-reduced-motion: reduce)').matches
    );
    const { x, y } = computeOriginFromEvent(triggerEl, ev);
    const endRadius = Math.hypot(
      Math.max(x, window.innerWidth - x),
      Math.max(y, window.innerHeight - y)
    );

    if (reduceMotion) {
      applyTheme(norm, true);
      return;
    }

    if (typeof document.startViewTransition !== 'function') {
      applyTheme(norm, true);
      runFallbackRipple(x, y, endRadius);
      return;
    }

    document.documentElement.classList.add('dm-theme-vt');
    let vt;
    try {
      vt = document.startViewTransition(() => {
        applyTheme(norm, true);
      });
    } catch {
      document.documentElement.classList.remove('dm-theme-vt');
      applyTheme(norm, true);
      return;
    }

    vt.ready
      .then(() => {
        document.documentElement.animate(
          {
            clipPath: [
              `circle(0px at ${x}px ${y}px)`,
              `circle(${Math.ceil(endRadius)}px at ${x}px ${y}px)`,
            ],
          },
          {
            duration: 560,
            easing: 'cubic-bezier(0.22, 1, 0.36, 1)',
            pseudoElement: '::view-transition-new(root)',
          }
        );
      })
      .catch(() => {});

    vt.finished.finally(() => {
      document.documentElement.classList.remove('dm-theme-vt');
    });
  }

  function toggleTwoStateTheme(triggerEl, ev) {
    const stored = readStoredScheme();
    const currentlyRendered = resolveScheme(stored || 'light dark');
    const target = currentlyRendered === 'dark' ? 'light' : 'dark';
    const osScheme = getSystemScheme();
    // Follow dark-mode-toggle rule: if target matches OS, clear stored override to return to system default
    const nextPref = target === osScheme ? 'light dark' : target;
    transitionToTheme(nextPref, triggerEl, ev);
  }

  function initResponsiveSiteNav() {
    const navList = document.getElementById('siteMobileNav');
    if (!navList || !window.matchMedia) return;
    const mq = window.matchMedia('(max-width: 760px)');
    const syncNavPopover = () => {
      if (mq.matches) {
        navList.setAttribute('popover', 'auto');
      } else {
        try {
          if (navList.matches(':popover-open') && typeof navList.hidePopover === 'function') {
            navList.hidePopover();
          }
        } catch {}
        navList.removeAttribute('popover');
      }
    };
    syncNavPopover();
    if (typeof mq.addEventListener === 'function') {
      mq.addEventListener('change', syncNavPopover);
    }
    navList.addEventListener('click', (e) => {
      if (mq.matches && e.target.closest('a') && typeof navList.hidePopover === 'function') {
        try { navList.hidePopover(); } catch {}
      }
    });
  }

  let initialized = false;
  function initThemeFx() {
    syncUiIndicators(readStoredScheme() || 'light dark');
    initResponsiveSiteNav();
    if (initialized) return;
    initialized = true;

    document.addEventListener('click', (e) => {
      const orbBtn = e.target.closest('[data-theme-toggle]');
      if (orbBtn) {
        toggleTwoStateTheme(orbBtn, e);
        return;
      }
      const optBtn = e.target.closest('[data-theme-option]');
      if (optBtn) {
        transitionToTheme(optBtn.dataset.themeOption, optBtn, e);
        return;
      }
      const choiceBtn = e.target.closest('[data-theme-choice]');
      if (choiceBtn) {
        const raw = choiceBtn.dataset.themeChoice;
        transitionToTheme(raw === 'system' ? 'light dark' : raw, choiceBtn, e);
      }
    });

    window.addEventListener('storage', (e) => {
      if (e.key === STORAGE_KEY) {
        syncUiIndicators(readStoredScheme() || 'light dark');
      }
    });

    if (window.matchMedia) {
      const mq = window.matchMedia('(prefers-color-scheme: dark)');
      if (typeof mq.addEventListener === 'function') {
        mq.addEventListener('change', () => {
          // Only update visual indicators if following system; NEVER wipe explicit stored preference
          syncUiIndicators(readStoredScheme() || 'light dark');
        });
      }
    }
  }

  window.DesktopMemoTheme = {
    init: initThemeFx,
    apply: applyTheme,
    transitionTo: transitionToTheme,
    toggle: toggleTwoStateTheme,
  };

  if (document.readyState === 'loading') {
    document.addEventListener('DOMContentLoaded', initThemeFx);
  } else {
    initThemeFx();
  }
})();
