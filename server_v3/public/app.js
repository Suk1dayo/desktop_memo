(() => {
  'use strict';

  const THEME_STORAGE_KEY = 'color-scheme';
  const KEEP_EXISTING = '__KEEP_EXISTING__';

  const state = {
    siteMeta: null,
    user: null,
    wechatBinding: null,
    activeTab: 'login',
    captchas: { reg: '', reset: '' },
    cooldownTimers: { register: 0, reset: 0 },
    hasStoredApiKey: false,
    wx: {
      ticket: '',
      purpose: 'login',
      pollTimer: 0,
      pendingStatus: '',
    },
  };

  function $(id) {
    return document.getElementById(id);
  }

  function formatBytes(bytes) {
    const n = Number(bytes) || 0;
    if (n <= 0) return '';
    if (n < 1024) return `${n} B`;
    if (n < 1024 * 1024) return `${(n / 1024).toFixed(1)} KB`;
    return `${(n / (1024 * 1024)).toFixed(2)} MB`;
  }

  async function apiFetch(url, options = {}) {
    const headers = { ...(options.headers || {}) };
    if (options.body && !(options.body instanceof FormData) && !headers['Content-Type']) {
      headers['Content-Type'] = 'application/json';
    }
    const res = await fetch(url, {
      credentials: 'same-origin',
      ...options,
      headers,
    });
    const text = await res.text();
    let json = {};
    try {
      json = text ? JSON.parse(text) : {};
    } catch {
      json = { message: text };
    }
    if (!res.ok) {
      const err = new Error(json.message || `请求失败 (${res.status})`);
      err.status = res.status;
      err.code = json.error || 'ERROR';
      throw err;
    }
    return json;
  }

  // ---------- Color Scheme (3-state: light dark / light / dark) ----------
  function getStoredTheme() {
    try {
      return localStorage.getItem(THEME_STORAGE_KEY) || 'light dark';
    } catch {
      return 'light dark';
    }
  }

  function applyTheme(value, persist = true) {
    const normalized = value === 'light' || value === 'dark' ? value : 'light dark';
    const meta = document.querySelector('meta[name="color-scheme"]');
    if (meta) meta.content = normalized;
    if (persist) {
      try {
        if (normalized === 'light dark') {
          localStorage.removeItem(THEME_STORAGE_KEY);
        } else {
          localStorage.setItem(THEME_STORAGE_KEY, normalized);
        }
      } catch {
        // Ignore storage blocked environments
      }
    }
    document.querySelectorAll('[data-theme-option]').forEach((btn) => {
      const active = btn.dataset.themeOption === normalized;
      btn.classList.toggle('active', active);
      btn.setAttribute('aria-checked', String(active));
    });
  }

  function initThemeControls() {
    applyTheme(getStoredTheme(), false);
    document.addEventListener('click', (e) => {
      const btn = e.target.closest('[data-theme-option]');
      if (btn) applyTheme(btn.dataset.themeOption, true);
    });
    window.addEventListener('storage', (e) => {
      if (e.key === THEME_STORAGE_KEY) {
        applyTheme(e.newValue || 'light dark', false);
      }
    });
  }

  // ---------- Top-Layer Dialog Exit Animation & Light-Dismiss Fallback ----------
  let supportsDisplayTransition;
  function canTransitionDisplay() {
    if (supportsDisplayTransition !== undefined) return supportsDisplayTransition;
    if (!window.CSS?.supports?.('transition-behavior', 'allow-discrete') || !document.body) {
      return false;
    }
    const probe = document.createElement('div');
    probe.style.cssText = 'transition: display 1s allow-discrete !important; display: block;';
    document.body.appendChild(probe);
    getComputedStyle(probe).display;
    probe.style.display = 'none';
    supportsDisplayTransition = getComputedStyle(probe).display === 'block';
    probe.remove();
    return supportsDisplayTransition;
  }

  function supportsTopLayerExit() {
    return Boolean(window.CSS?.supports?.('overlay', 'auto') && canTransitionDisplay());
  }

  async function closeTopLayer(dialog) {
    if (!dialog || !dialog.open) return;
    if (!supportsTopLayerExit()) {
      dialog.setAttribute('data-closing', '');
      const animations = dialog.getAnimations({ subtree: true });
      if (animations.length > 0) {
        await Promise.race([
          Promise.allSettled(animations.map((a) => a.finished)),
          new Promise((r) => setTimeout(r, 1200)),
        ]);
      }
      if (!dialog.hasAttribute('data-closing')) return;
      dialog.removeAttribute('data-closing');
    }
    dialog.close();
  }

  function setupDialog(dialog) {
    if (!dialog) return;
    dialog.addEventListener('close', () => {
      dialog.removeAttribute('data-closing');
      dialog.returnValue = '';
    });
    dialog.addEventListener('cancel', (e) => {
      e.preventDefault();
      closeTopLayer(dialog);
    });
    if (!('closedBy' in HTMLDialogElement.prototype) && dialog.getAttribute('closedby') === 'any') {
      const outside = (e) => {
        const r = dialog.getBoundingClientRect();
        return e.clientX < r.left || e.clientX > r.right || e.clientY < r.top || e.clientY > r.bottom;
      };
      let pressedOutside = false;
      dialog.addEventListener('pointerdown', (e) => { pressedOutside = outside(e); });
      dialog.addEventListener('pointerup', (e) => {
        if (pressedOutside && outside(e)) closeTopLayer(dialog);
        pressedOutside = false;
      });
    }
  }

  // ---------- Accessible Validation & ARIA Sync ----------
  function initFormValidationAccessibility() {
    const linkError = (el, shown) => {
      const errorId = el.dataset.error;
      if (!errorId) return;
      const ids = (el.getAttribute('aria-describedby') || '').split(/\s+/).filter((id) => id && id !== errorId);
      if (shown) ids.push(errorId);
      if (ids.length) el.setAttribute('aria-describedby', ids.join(' '));
      else el.removeAttribute('aria-describedby');
    };

    const announcer = document.createElement('div');
    announcer.setAttribute('aria-live', 'polite');
    announcer.className = 'visually-hidden';
    document.body.append(announcer);
    let announceTimer;
    let announcedField;

    const announceError = (el) => {
      const errEl = el.dataset.error ? document.getElementById(el.dataset.error) : null;
      if (!errEl) return;
      const label = el.labels && el.labels[0] ? `${el.labels[0].textContent.trim()}: ` : '';
      clearTimeout(announceTimer);
      announcer.textContent = '';
      announcedField = el;
      announceTimer = setTimeout(() => {
        announcer.textContent = label + errEl.textContent.trim();
      }, 450);
    };

    const supportsUserInvalid = CSS.supports('selector(:user-invalid)');
    const dirtyState = new WeakMap();
    const flagged = new WeakSet();
    const announced = new WeakSet();

    const syncAria = (el, announce = false) => {
      if (!el.matches || !el.matches('input, select, textarea')) return;
      const isInvalid = supportsUserInvalid
        ? el.matches(':user-invalid')
        : el.classList.contains('user-invalid-fallback');
      if (isInvalid) {
        if (announce && !announced.has(el)) {
          announceError(el);
          announced.add(el);
        }
        el.setAttribute('aria-invalid', 'true');
        linkError(el, true);
        flagged.add(el);
      } else if (flagged.has(el) || el.getAttribute('aria-invalid') !== 'true') {
        el.setAttribute('aria-invalid', 'false');
        linkError(el, false);
        flagged.delete(el);
        announced.delete(el);
        if (announcedField === el) {
          clearTimeout(announceTimer);
          announcer.textContent = '';
        }
      }
    };

    document.querySelectorAll('input, select, textarea').forEach((el) => {
      if (el.type !== 'checkbox' && el.type !== 'radio') {
        syncAria(el, false);
      }
    });

    if (!supportsUserInvalid) {
      const updateFallback = (input) => {
        const valid = input.validity.valid;
        input.classList.toggle('user-invalid-fallback', !valid);
        input.classList.toggle('user-valid-fallback', valid);
      };
      document.addEventListener('blur', (e) => {
        const t = e.target;
        if (!t.checkValidity) return;
        const st = dirtyState.get(t) || { interacted: false, blurred: false };
        st.blurred = true;
        dirtyState.set(t, st);
        if (st.interacted) updateFallback(t);
        syncAria(t, true);
      }, true);
      document.addEventListener('input', (e) => {
        const t = e.target;
        if (!t.checkValidity) return;
        const st = dirtyState.get(t) || { interacted: false, blurred: false };
        st.interacted = true;
        dirtyState.set(t, st);
        if (st.blurred) updateFallback(t);
        syncAria(t, false);
      });
      document.addEventListener('invalid', (e) => {
        const t = e.target;
        dirtyState.set(t, { interacted: true, blurred: true });
        updateFallback(t);
        announced.add(t);
        syncAria(t, false);
      }, true);
    } else {
      document.addEventListener('blur', (e) => syncAria(e.target, true), true);
      document.addEventListener('input', (e) => {
        if (e.target.hasAttribute('aria-invalid')) syncAria(e.target, false);
      });
      document.addEventListener('change', (e) => syncAria(e.target, true), true);
      document.addEventListener('invalid', (e) => {
        announced.add(e.target);
        syncAria(e.target, false);
      }, true);
    }

    document.addEventListener('reset', (e) => {
      setTimeout(() => {
        for (const el of e.target.elements || []) {
          el.classList.remove('user-invalid-fallback', 'user-valid-fallback');
          syncAria(el, false);
        }
      });
    }, true);
  }

  function initPasswordToggles() {
    document.addEventListener('click', (e) => {
      const btn = e.target.closest('[data-toggle-target]');
      if (!btn) return;
      const input = document.getElementById(btn.dataset.toggleTarget);
      if (!input) return;
      const showing = input.type === 'text';
      input.type = showing ? 'password' : 'text';
      btn.textContent = showing ? '显示' : '隐藏';
      btn.setAttribute('aria-pressed', String(!showing));
    });
  }

  // ---------- Site Metadata & Footer ICP Rendering ----------
  async function loadSiteMeta() {
    try {
      const meta = await apiFetch('/api/site-meta');
      state.siteMeta = meta;
      const f = meta.filing || {};

      if ($('headerSiteName') && f.siteName) $('headerSiteName').textContent = f.siteName;
      if ($('footerSiteName') && f.siteName) $('footerSiteName').textContent = f.siteName;
      if ($('footerOwnerRow') && f.ownerName) {
        $('footerOwnerRow').textContent = `运营主体：${f.ownerName}`;
      }
      if ($('footerContactLink') && f.contactEmail) {
        $('footerContactLink').href = `mailto:${f.contactEmail}`;
        $('footerContactLink').textContent = `联系邮箱：${f.contactEmail}`;
      }
      if ($('legalContactEmail') && f.contactEmail) {
        $('legalContactEmail').href = `mailto:${f.contactEmail}`;
        $('legalContactEmail').textContent = f.contactEmail;
      }

      if ($('icpText')) $('icpText').textContent = f.icpNumber || 'ICP备案准备中';
      if ($('icpLink') && f.icpUrl) $('icpLink').href = f.icpUrl;
      if ($('icpSampleTag')) $('icpSampleTag').classList.toggle('hidden', !f.isSampleIcp);

      if ($('psbLink') && f.psbNumber) {
        $('psbLink').classList.remove('hidden');
        $('psbText').textContent = f.psbNumber;
        const basePsb = f.psbUrl || 'https://beian.mps.gov.cn/#/query/webSearch?code=';
        $('psbLink').href = f.psbCode ? `${basePsb}${encodeURIComponent(f.psbCode)}` : basePsb;
      }

      if ($('copyrightText')) {
        const yr = f.copyrightYear || String(new Date().getFullYear());
        $('copyrightText').textContent = `© ${yr} ${f.siteName || 'DesktopMemo'}`;
      }

      const reviewOn = Boolean(meta.reviewMode);
      const wxEnabled = Boolean(meta.wechatLogin && meta.wechatLogin.enabled);
      if ($('tabWechatBtn')) $('tabWechatBtn').classList.toggle('hidden', !wxEnabled);
      if ($('wxBindingCard')) {
        const hasBound = Boolean(state.wechatBinding && state.wechatBinding.bound);
        $('wxBindingCard').classList.toggle('hidden', !wxEnabled && !hasBound);
      }
      if ($('reviewNoticeBanner')) $('reviewNoticeBanner').classList.toggle('hidden', !reviewOn);
      if ($('headerAuthArea')) $('headerAuthArea').classList.toggle('hidden', reviewOn);
      if ($('heroAuthBtn')) $('heroAuthBtn').classList.toggle('hidden', reviewOn);
    } catch {
      // Keep graceful defaults when meta temporarily unavailable
    }
  }

  // ---------- Dedicated /download Page (Installer Only + GitHub Redirect) ----------
  async function loadDedicatedDownloadPage() {
    const btn = $('installerDownloadBtn');
    if (!btn) return;
    try {
      const data = await apiFetch('/api/releases/latest');
      const platforms = Array.isArray(data.platforms) ? data.platforms : [];
      const installer = platforms.find((p) => p.platform === 'windows_setup' && p.available)
        || platforms.find((p) => p.available);

      if ($('githubReleasesLink') && data.githubReleasesUrl) {
        $('githubReleasesLink').href = data.githubReleasesUrl;
      }
      if ($('installerReleaseNotes') && data.releaseNotes) {
        $('installerReleaseNotes').textContent = data.releaseNotes;
      }

      if (!installer || !installer.downloadUrl) {
        if ($('installerVersionBadge')) $('installerVersionBadge').textContent = '暂无可用安装包';
        btn.textContent = '请前往 GitHub Releases 下载';
        btn.href = data.githubReleasesUrl || 'https://github.com/Suk1dayo/desktop_memo/releases';
        btn.removeAttribute('aria-disabled');
        btn.target = '_blank';
        btn.rel = 'noopener noreferrer';
        return;
      }

      if ($('installerLabel') && installer.label) {
        $('installerLabel').textContent = installer.label;
      }
      if ($('installerVersionBadge')) {
        $('installerVersionBadge').textContent = `最新 v${installer.version || data.latestVersion || '2.11'}`;
      }
      if ($('installerSubtitle') && installer.note) {
        $('installerSubtitle').textContent = installer.note;
      }

      btn.href = installer.downloadUrl;
      if (installer.fileName) btn.setAttribute('download', installer.fileName);
      btn.removeAttribute('aria-disabled');
      btn.textContent = `立即下载安装包 (v${installer.version || data.latestVersion || '2.11'})`;

      if ($('installerMetaText')) {
        const sizeLabel = formatBytes(installer.fileSize);
        const parts = [];
        if (installer.fileName) parts.push(installer.fileName);
        if (sizeLabel) parts.push(sizeLabel);
        $('installerMetaText').textContent = parts.join(' · ');
      }

      const hashBtn = $('installerCopyHashBtn');
      if (hashBtn && installer.sha256) {
        hashBtn.classList.remove('hidden');
        hashBtn.addEventListener('click', async () => {
          try {
            await navigator.clipboard.writeText(installer.sha256);
            hashBtn.textContent = '已复制 SHA-256';
          } catch {
            hashBtn.textContent = installer.sha256.slice(0, 16) + '...';
          }
        });
      }
    } catch (err) {
      if ($('installerVersionBadge')) $('installerVersionBadge').textContent = '获取失败';
      btn.textContent = '前往 GitHub Releases 下载';
      btn.href = 'https://github.com/Suk1dayo/desktop_memo/releases';
      btn.removeAttribute('aria-disabled');
    }
  }

  // ---------- Auth Modal, Captcha & Session State ----------
  function showAlert(el, msg, type = 'error') {
    if (!el) return;
    if (!msg) {
      el.className = 'dialog-alert hidden';
      el.textContent = '';
      return;
    }
    el.className = `dialog-alert ${type}`;
    el.textContent = msg;
  }

  function setInlineFeedback(el, msg, type = '') {
    if (!el) return;
    el.textContent = msg || '';
    el.className = `feedback-inline ${type}`.trim();
  }

  async function refreshCaptcha(kind) {
    const img = $(kind === 'reset' ? 'resetCaptchaImg' : 'regCaptchaImg');
    if (!img) return;
    try {
      const data = await apiFetch('/api/captcha');
      state.captchas[kind] = data.captchaId;
      img.src = `data:image/svg+xml;charset=utf-8,${encodeURIComponent(data.svg)}`;
    } catch {
      // Ignore transient captcha fetch error
    }
  }

  function stopWxQrPolling() {
    if (state.wx.pollTimer) {
      clearTimeout(state.wx.pollTimer);
      state.wx.pollTimer = 0;
    }
  }

  function setWxQrStatus(text, tone = '') {
    const el = $('wxQrStatus');
    if (!el) return;
    el.textContent = text;
    el.className = tone ? `wx-qr-status ${tone}` : 'wx-qr-status';
  }

  async function startWeChatQrSession(purpose = 'login') {
    stopWxQrPolling();
    state.wx.purpose = purpose === 'bind' ? 'bind' : 'login';
    state.wx.ticket = '';
    state.wx.pendingStatus = '';

    const img = $('wxQrImg');
    const ph = $('wxQrPlaceholder');
    const bindBox = $('wxNeedsBindBox');
    if (bindBox) bindBox.classList.add('hidden');
    if (img) img.classList.add('hidden');
    if (ph) {
      ph.textContent = '正在加载小程序码...';
      ph.classList.remove('hidden');
    }
    setWxQrStatus(state.wx.purpose === 'bind' ? '正在生成微信绑定二维码...' : '正在加载微信小程序登录码...');

    try {
      const res = await apiFetch('/api/auth/wechat/qr/create', {
        method: 'POST',
        body: JSON.stringify({ purpose: state.wx.purpose, clientType: 'web' }),
      });
      if (state.activeTab !== 'wechat') return;
      state.wx.ticket = res.ticket || '';
      if (img && res.qrImageDataUrl) {
        img.src = res.qrImageDataUrl;
        img.classList.remove('hidden');
      }
      if (ph) ph.classList.add('hidden');
      setWxQrStatus(state.wx.purpose === 'bind' ? '请使用微信扫码确认绑定到当前账号' : '请使用微信扫描上方小程序码登录');
      scheduleWxPoll();
    } catch (err) {
      if (ph) {
        ph.textContent = err.code === 'WECHAT_NOT_CONFIGURED' ? '暂未启用' : '加载失败';
        ph.classList.remove('hidden');
      }
      setWxQrStatus(err.message || '获取二维码失败', 'error');
    }
  }

  function scheduleWxPoll(delayMs = 2000) {
    stopWxQrPolling();
    if (!state.wx.ticket || state.activeTab !== 'wechat') return;
    const dlg = $('authDialog');
    if (!dlg || !dlg.open) return;
    if (document.visibilityState === 'hidden') return;
    state.wx.pollTimer = setTimeout(pollWeChatQrOnce, delayMs);
  }

  async function pollWeChatQrOnce() {
    state.wx.pollTimer = 0;
    if (!state.wx.ticket || state.activeTab !== 'wechat') return;
    const dlg = $('authDialog');
    if (!dlg || !dlg.open) return;

    try {
      const res = await apiFetch(`/api/auth/wechat/qr/poll?ticket=${encodeURIComponent(state.wx.ticket)}`);
      state.wx.pendingStatus = res.status || '';
      if (res.status === 'pending') {
        scheduleWxPoll(2000);
        return;
      }
      if (res.status === 'scanned') {
        setWxQrStatus('✓ 已扫码，请在手机微信上点击确认', 'ok');
        scheduleWxPoll(1500);
        return;
      }
      if (res.status === 'needs_bind') {
        setWxQrStatus('扫码成功，请完成账号绑定', 'ok');
        if ($('wxNeedsBindHint')) {
          $('wxNeedsBindHint').textContent = res.wxNickname
            ? `已识别微信「${res.wxNickname}」，首次登录请绑定已有邮箱账号或直接新建账号：`
            : '微信扫码成功，首次登录请绑定已有邮箱账号或直接新建账号：';
        }
        if ($('wxNeedsBindBox')) $('wxNeedsBindBox').classList.remove('hidden');
        return;
      }
      if (res.status === 'confirmed') {
        stopWxQrPolling();
        setWxQrStatus(res.purpose === 'bind' ? '✓ 微信绑定成功' : '✓ 登录成功，正在进入...', 'ok');
        await closeTopLayer(dlg);
        await refreshSessionAndDashboard();
        return;
      }
      if (res.status === 'expired' || res.status === 'consumed') {
        stopWxQrPolling();
        setWxQrStatus('二维码已失效，请点击刷新重试', 'error');
        return;
      }
      scheduleWxPoll(2200);
    } catch {
      scheduleWxPoll(3000);
    }
  }

  function switchAuthTab(tab, options = {}) {
    state.activeTab = tab;
    const dialog = $('authDialog');
    if (!dialog) return;
    const purpose = options.purpose === 'bind' ? 'bind' : 'login';
    const titleMap = {
      login: '登录 DesktopMemo 云端账号',
      wechat: purpose === 'bind' ? '微信扫码绑定到当前账号' : '微信小程序扫码登录',
      register: '注册 DesktopMemo 账号',
      reset: '找回 / 重置密码',
    };
    $('authDialogTitle').textContent = titleMap[tab] || titleMap.login;
    document.querySelectorAll('[data-auth-tab]').forEach((btn) => {
      const active = btn.dataset.authTab === tab;
      btn.classList.toggle('active', active);
      btn.setAttribute('aria-selected', String(active));
    });
    $('loginForm').classList.toggle('hidden', tab !== 'login');
    $('registerForm').classList.toggle('hidden', tab !== 'register');
    $('resetForm').classList.toggle('hidden', tab !== 'reset');
    const wxPanel = $('wechatLoginPanel');
    if (wxPanel) {
      if (tab === 'wechat') {
        wxPanel.removeAttribute('hidden');
      } else {
        wxPanel.setAttribute('hidden', '');
      }
    }
    showAlert($('authGlobalFeedback'), '');

    if (tab === 'wechat') {
      startWeChatQrSession(purpose);
    } else {
      stopWxQrPolling();
    }
    if (tab === 'register' && !state.captchas.reg) refreshCaptcha('reg');
    if (tab === 'reset' && !state.captchas.reset) refreshCaptcha('reset');
  }

  function openAuthDialog(tab = 'login', options = {}) {
    if (state.siteMeta && state.siteMeta.reviewMode && options.purpose !== 'bind') return;
    const dlg = $('authDialog');
    if (dlg && !dlg.open) dlg.showModal();
    switchAuthTab(tab, options);
  }

  function startCooldown(btn, purpose, seconds) {
    if (state.cooldownTimers[purpose]) {
      clearInterval(state.cooldownTimers[purpose]);
    }
    let left = seconds;
    btn.disabled = true;
    btn.textContent = `${left}s 后重试`;
    state.cooldownTimers[purpose] = setInterval(() => {
      left -= 1;
      if (left <= 0) {
        clearInterval(state.cooldownTimers[purpose]);
        state.cooldownTimers[purpose] = 0;
        btn.disabled = false;
        btn.textContent = '获取验证码';
      } else {
        btn.textContent = `${left}s 后重试`;
      }
    }, 1000);
  }

  async function refreshSessionAndDashboard() {
    if (state.siteMeta && state.siteMeta.reviewMode) {
      updateAuthUi(null);
      return;
    }
    try {
      const me = await apiFetch('/api/auth/me');
      updateAuthUi(me);
      if ($('cloudConfigForm')) {
        await loadCloudConfigForm();
      }
    } catch {
      updateAuthUi(null);
    }
  }

  function updateAuthUi(mePayload) {
    state.user = mePayload ? mePayload.user : null;
    state.wechatBinding = mePayload ? mePayload.wechatBinding : null;
    const loggedIn = Boolean(state.user);

    if ($('openLoginBtn')) $('openLoginBtn').classList.toggle('hidden', loggedIn);
    if ($('openRegisterBtn')) $('openRegisterBtn').classList.toggle('hidden', loggedIn);
    if ($('userChip')) $('userChip').classList.toggle('hidden', !loggedIn);
    if ($('userChipName') && state.user) {
      $('userChipName').textContent = state.user.nickname || state.user.email;
    }
    if ($('workspaceEntryLink')) {
      $('workspaceEntryLink').classList.toggle('hidden', !loggedIn);
    }
    if ($('adminEntryLink')) {
      $('adminEntryLink').classList.toggle('hidden', !(loggedIn && state.user.isAdmin));
    }
    if ($('navCloudLink')) $('navCloudLink').classList.toggle('hidden', !loggedIn);
    if ($('cloud')) $('cloud').classList.toggle('hidden', !loggedIn);

    if ($('heroAuthBtn')) {
      $('heroAuthBtn').textContent = loggedIn ? '进入云端配置中心' : '登录并管理云端配置';
    }

    if ($('wxBindingCard')) {
      const wxOn = Boolean(state.siteMeta && state.siteMeta.wechatLogin && state.siteMeta.wechatLogin.enabled);
      const bound = Boolean(state.wechatBinding && state.wechatBinding.bound);
      $('wxBindingCard').classList.toggle('hidden', !wxOn && !bound);
    }

    if ($('wxBindingStatusText')) {
      const bound = Boolean(state.wechatBinding && state.wechatBinding.bound);
      const wxNick = (state.wechatBinding && state.wechatBinding.nickname) || '微信用户';
      $('wxBindingStatusText').textContent = bound
        ? `✓ 已绑定微信（${wxNick}），可直接微信扫码快捷登录。`
        : '当前未绑定微信，绑定后可在网页与电脑端直接扫码登录。';
      if ($('wxBindStartBtn')) {
        $('wxBindStartBtn').textContent = bound ? '换绑微信' : '扫码绑定微信';
      }
      if ($('wxUnbindBtn')) {
        const isSyntheticWxOnly = Boolean(state.user && String(state.user.email || '').endsWith('@wechat.desktopmemo.local'));
        $('wxUnbindBtn').classList.toggle('hidden', !bound || isSyntheticWxOnly);
      }
    }

    if (mePayload && mePayload.syncSummary) {
      const s = mePayload.syncSummary;
      if ($('statSyncVersion')) $('statSyncVersion').textContent = (s.syncVersion || 0) > 0 ? '已同步' : '待同步';
      if ($('statTasks')) $('statTasks').textContent = String(s.taskCount || 0);
      if ($('statStickies')) $('statStickies').textContent = String(s.stickyCount || 0);
      if ($('statCourses')) $('statCourses').textContent = String(s.courseCount || 0);
      if ($('cloudWelcomeText') && state.user) {
        $('cloudWelcomeText').textContent = `欢迎回来，${state.user.nickname}（${state.user.email}）。所有 API Key 已通过加密保护托管。`;
      }
    }
  }

  async function loadCloudConfigForm() {
    try {
      const res = await apiFetch('/api/sync/config?masked=1');
      const c = res.config || {};
      state.hasStoredApiKey = Boolean(res.hasApiKey);
      if ($('cfgPreset')) $('cfgPreset').value = c.AiProviderPreset || 'deepseek_flash';
      if ($('cfgModel')) $('cfgModel').value = c.AiModel || 'deepseek-flash';
      if ($('cfgBaseUrl')) $('cfgBaseUrl').value = c.AiBaseUrl || 'https://api.deepseek.com/v1';
      if ($('cfgApiKey')) {
        $('cfgApiKey').value = '';
        $('cfgApiKey').placeholder = res.hasApiKey
          ? `已加密托管 (${res.maskedApiKey || '****'})，留空表示保持不变`
          : '填写你的 DeepSeek / OpenAI API Key';
      }
      if ($('cfgKeyStatusHint')) {
        $('cfgKeyStatusHint').textContent = res.hasApiKey ? `（已托管：${res.maskedApiKey}）` : '（尚未设置）';
      }
      if ($('cfgMisUrl')) $('cfgMisUrl').value = c.MisUrl || '';
      if ($('cfgMisEnabled')) $('cfgMisEnabled').checked = Boolean(c.MisEnabled);
      if ($('cfgTodayInQ')) $('cfgTodayInQ').checked = Boolean(c.ShowTodayCoursesInQuadrants);
      if ($('cfgPrompt')) $('cfgPrompt').value = c.AiCustomInstruction || '';
    } catch {
      // Ignore when logged out
    }
  }

  function initHomePageHandlers() {
    const authDialog = $('authDialog');
    const deleteDialog = $('deleteAccountDialog');
    setupDialog(authDialog);
    setupDialog(deleteDialog);

    if ($('openLoginBtn')) $('openLoginBtn').addEventListener('click', () => openAuthDialog('login'));
    if ($('openRegisterBtn')) $('openRegisterBtn').addEventListener('click', () => openAuthDialog('register'));
    if ($('heroAuthBtn')) {
      $('heroAuthBtn').addEventListener('click', () => {
        if (state.user) {
          $('cloud').scrollIntoView({ behavior: 'smooth' });
        } else {
          openAuthDialog('login');
        }
      });
    }
    if ($('closeAuthDialogBtn')) $('closeAuthDialogBtn').addEventListener('click', () => closeTopLayer(authDialog));
    if (authDialog) {
      authDialog.addEventListener('close', () => stopWxQrPolling());
    }
    document.addEventListener('visibilitychange', () => {
      if (document.visibilityState === 'hidden') {
        stopWxQrPolling();
      } else if (authDialog && authDialog.open && state.activeTab === 'wechat' && state.wx.ticket && (state.wx.pendingStatus === 'pending' || state.wx.pendingStatus === 'scanned' || !state.wx.pendingStatus)) {
        scheduleWxPoll(400);
      }
    });
    if ($('wxQrRefreshBtn')) {
      $('wxQrRefreshBtn').addEventListener('click', () => startWeChatQrSession(state.wx.purpose));
    }
    if ($('wxBindStartBtn')) {
      $('wxBindStartBtn').addEventListener('click', () => openAuthDialog('wechat', { purpose: 'bind' }));
    }
    if ($('wxUnbindBtn')) {
      $('wxUnbindBtn').addEventListener('click', async () => {
        if (!window.confirm('确定解除当前账号的微信绑定吗？')) return;
        try {
          await apiFetch('/api/auth/wechat/unbind', { method: 'POST', body: '{}' });
          await refreshSessionAndDashboard();
        } catch (err) {
          if ($('wxBindingStatusText')) $('wxBindingStatusText').textContent = err.message;
        }
      });
    }
    if ($('wxBindExistingForm')) {
      $('wxBindExistingForm').addEventListener('submit', async (e) => {
        e.preventDefault();
        if (!e.target.reportValidity()) return;
        showAlert($('authGlobalFeedback'), '');
        try {
          await apiFetch('/api/auth/wechat/complete-bind', {
            method: 'POST',
            body: JSON.stringify({
              ticket: state.wx.ticket,
              mode: 'existing',
              email: $('wxBindEmail').value.trim(),
              password: $('wxBindPassword').value,
            }),
          });
          stopWxQrPolling();
          await closeTopLayer(authDialog);
          await refreshSessionAndDashboard();
        } catch (err) {
          showAlert($('authGlobalFeedback'), err.message, 'error');
        }
      });
    }
    if ($('wxCreateAccountBtn')) {
      $('wxCreateAccountBtn').addEventListener('click', async () => {
        showAlert($('authGlobalFeedback'), '');
        try {
          await apiFetch('/api/auth/wechat/complete-bind', {
            method: 'POST',
            body: JSON.stringify({
              ticket: state.wx.ticket,
              mode: 'create',
            }),
          });
          stopWxQrPolling();
          await closeTopLayer(authDialog);
          await refreshSessionAndDashboard();
        } catch (err) {
          showAlert($('authGlobalFeedback'), err.message, 'error');
        }
      });
    }
    if ($('closeDeleteDialogBtn')) $('closeDeleteDialogBtn').addEventListener('click', () => closeTopLayer(deleteDialog));
    if ($('cancelDeleteBtn')) $('cancelDeleteBtn').addEventListener('click', () => closeTopLayer(deleteDialog));
    if ($('openDeleteAccountBtn')) {
      $('openDeleteAccountBtn').addEventListener('click', () => {
        showAlert($('deleteDialogAlert'), '');
        $('deleteAccountForm').reset();
        deleteDialog.showModal();
      });
    }

    document.querySelectorAll('[data-auth-tab], [data-switch-tab]').forEach((btn) => {
      btn.addEventListener('click', () => {
        switchAuthTab(btn.dataset.authTab || btn.dataset.switchTab);
      });
    });

    document.querySelectorAll('[data-refresh-captcha]').forEach((btn) => {
      btn.addEventListener('click', () => refreshCaptcha(btn.dataset.refreshCaptcha));
    });

    document.querySelectorAll('[data-send-code]').forEach((btn) => {
      btn.addEventListener('click', async () => {
        const purpose = btn.dataset.sendCode;
        const isReset = purpose === 'reset';
        const emailEl = $(isReset ? 'resetEmail' : 'regEmail');
        const capEl = $(isReset ? 'resetCaptcha' : 'regCaptcha');
        const kind = isReset ? 'reset' : 'reg';
        if (!emailEl.reportValidity() || !capEl.reportValidity()) return;

        showAlert($('authGlobalFeedback'), '');
        try {
          btn.disabled = true;
          const res = await apiFetch('/api/auth/send-code', {
            method: 'POST',
            body: JSON.stringify({
              email: emailEl.value.trim(),
              purpose,
              captchaId: state.captchas[kind],
              captchaText: capEl.value.trim(),
            }),
          });
          showAlert($('authGlobalFeedback'), res.message || '验证码已发送', 'ok');
          startCooldown(btn, purpose, res.cooldownSeconds || 60);
        } catch (err) {
          btn.disabled = false;
          showAlert($('authGlobalFeedback'), err.message, 'error');
          refreshCaptcha(kind);
          capEl.value = '';
        }
      });
    });

    if ($('loginForm')) {
      $('loginForm').addEventListener('submit', async (e) => {
        e.preventDefault();
        if (!e.target.reportValidity()) return;
        showAlert($('authGlobalFeedback'), '');
        try {
          await apiFetch('/api/auth/login', {
            method: 'POST',
            body: JSON.stringify({
              email: $('loginEmail').value.trim(),
              password: $('loginPassword').value,
            }),
          });
          await closeTopLayer(authDialog);
          await refreshSessionAndDashboard();
        } catch (err) {
          showAlert($('authGlobalFeedback'), err.message, 'error');
        }
      });
    }

    if ($('registerForm')) {
      $('registerForm').addEventListener('submit', async (e) => {
        e.preventDefault();
        if (!e.target.reportValidity()) return;
        showAlert($('authGlobalFeedback'), '');
        try {
          await apiFetch('/api/auth/register', {
            method: 'POST',
            body: JSON.stringify({
              email: $('regEmail').value.trim(),
              nickname: $('regNickname').value.trim(),
              emailCode: $('regEmailCode').value.trim(),
              password: $('regPassword').value,
            }),
          });
          await closeTopLayer(authDialog);
          await refreshSessionAndDashboard();
        } catch (err) {
          showAlert($('authGlobalFeedback'), err.message, 'error');
        }
      });
    }

    if ($('resetForm')) {
      $('resetForm').addEventListener('submit', async (e) => {
        e.preventDefault();
        if (!e.target.reportValidity()) return;
        showAlert($('authGlobalFeedback'), '');
        try {
          const res = await apiFetch('/api/auth/reset-password', {
            method: 'POST',
            body: JSON.stringify({
              email: $('resetEmail').value.trim(),
              emailCode: $('resetEmailCode').value.trim(),
              newPassword: $('resetPassword').value,
            }),
          });
          switchAuthTab('login');
          $('loginEmail').value = $('resetEmail').value.trim();
          showAlert($('authGlobalFeedback'), res.message || '密码已重置，请登录', 'ok');
        } catch (err) {
          showAlert($('authGlobalFeedback'), err.message, 'error');
        }
      });
    }

    if ($('cfgPreset')) {
      $('cfgPreset').addEventListener('change', (e) => {
        if (e.target.value === 'deepseek_flash') {
          $('cfgBaseUrl').value = 'https://api.deepseek.com/v1';
          $('cfgModel').value = 'deepseek-flash';
        } else if (e.target.value === 'openai') {
          $('cfgBaseUrl').value = 'https://api.openai.com/v1';
          $('cfgModel').value = 'gpt-4o-mini';
        }
      });
    }

    if ($('cloudConfigForm')) {
      $('cloudConfigForm').addEventListener('submit', async (e) => {
        e.preventDefault();
        if (!e.target.reportValidity()) return;
        const fb = $('cloudConfigFeedback');
        setInlineFeedback(fb, '正在加密保存...');
        const rawKeyInput = $('cfgApiKey').value.trim();
        const apiKeyToSend = rawKeyInput ? rawKeyInput : (state.hasStoredApiKey ? KEEP_EXISTING : '');
        try {
          const res = await apiFetch('/api/sync/config', {
            method: 'PUT',
            body: JSON.stringify({
              AiProviderPreset: $('cfgPreset').value,
              AiModel: $('cfgModel').value.trim(),
              AiBaseUrl: $('cfgBaseUrl').value.trim(),
              AiApiKey: apiKeyToSend,
              MisUrl: $('cfgMisUrl').value.trim(),
              MisEnabled: $('cfgMisEnabled').checked,
              ShowTodayCoursesInQuadrants: $('cfgTodayInQ').checked,
              AiCustomInstruction: $('cfgPrompt').value.trim(),
            }),
          });
          state.hasStoredApiKey = Boolean(res.hasApiKey);
          setInlineFeedback(fb, '已加密保存', 'ok');
          await loadCloudConfigForm();
        } catch (err) {
          setInlineFeedback(fb, err.message, 'error');
        }
      });
    }

    if ($('changePasswordForm')) {
      $('changePasswordForm').addEventListener('submit', async (e) => {
        e.preventDefault();
        if (!e.target.reportValidity()) return;
        const fb = $('changePwFeedback');
        setInlineFeedback(fb, '提交中...');
        try {
          const res = await apiFetch('/api/auth/change-password', {
            method: 'POST',
            body: JSON.stringify({
              currentPassword: $('curPwInput').value,
              newPassword: $('newPwChangeInput').value,
            }),
          });
          e.target.reset();
          setInlineFeedback(fb, res.message || '密码已更新', 'ok');
        } catch (err) {
          setInlineFeedback(fb, err.message, 'error');
        }
      });
    }

    if ($('deleteAccountForm')) {
      $('deleteAccountForm').addEventListener('submit', async (e) => {
        e.preventDefault();
        if (!e.target.reportValidity()) return;
        try {
          await apiFetch('/api/auth/account', {
            method: 'DELETE',
            body: JSON.stringify({ password: $('deleteConfirmPassword').value }),
          });
          await closeTopLayer(deleteDialog);
          updateAuthUi(null);
        } catch (err) {
          showAlert($('deleteDialogAlert'), err.message, 'error');
        }
      });
    }

    if ($('exportBackupBtn')) {
      $('exportBackupBtn').addEventListener('click', () => {
        window.location.href = '/api/sync/export';
      });
    }

    // Open requested auth modal when redirected from /download?auth=login|register
    const params = new URLSearchParams(window.location.search);
    const reqAuth = params.get('auth');
    if ((reqAuth === 'login' || reqAuth === 'register' || reqAuth === 'reset') && !(state.siteMeta && state.siteMeta.reviewMode)) {
      openAuthDialog(reqAuth);
      window.history.replaceState({}, '', window.location.pathname + window.location.hash);
    }
  }

  function runOpeningCurtainOnce() {
    const curtain = $('dmIntroOverlay');
    if (!curtain) return;
    try {
      if (sessionStorage.getItem('dm_v3_intro_seen') === '1') return;
      sessionStorage.setItem('dm_v3_intro_seen', '1');
    } catch {
      return;
    }
    if (window.matchMedia && window.matchMedia('(prefers-reduced-motion: reduce)').matches) {
      return;
    }
    curtain.classList.remove('hidden');
    let closed = false;
    const hideNow = () => {
      if (closed) return;
      closed = true;
      curtain.classList.add('is-leaving');
      const done = () => curtain.classList.add('hidden');
      if (curtain.getAnimations && curtain.getAnimations().length > 0) {
        curtain.addEventListener('transitionend', done, { once: true });
        setTimeout(done, 420);
      } else {
        setTimeout(done, 340);
      }
    };
    curtain.addEventListener('click', hideNow, { once: true });
    setTimeout(hideNow, 650);
  }

  async function boot() {
    initThemeControls();
    initPasswordToggles();
    initFormValidationAccessibility();
    runOpeningCurtainOnce();
    await loadSiteMeta();
    await loadDedicatedDownloadPage();
    if ($('logoutBtn')) {
      $('logoutBtn').addEventListener('click', async () => {
        await apiFetch('/api/auth/logout', { method: 'POST' }).catch(() => {});
        updateAuthUi(null);
      });
    }
    if ($('authDialog')) {
      initHomePageHandlers();
    }
    if ($('userChip')) {
      await refreshSessionAndDashboard();
    }
  }

  document.addEventListener('DOMContentLoaded', boot);
})();
