(() => {
  'use strict';

  const THEME_STORAGE_KEY = 'color-scheme';
  const KEEP_EXISTING = '__KEEP_EXISTING__';
  const CSRF_KEY = 'dm_admin_csrf';
  const SESS_KEY = 'dm_admin_session_tok';

  const state = {
    csrfToken: sessionStorage.getItem(CSRF_KEY) || '',
    adminSessionToken: sessionStorage.getItem(SESS_KEY) || '',
    me: null,
    overview: null,
  };

  function saveAdminTokens(csrf, sess) {
    state.csrfToken = csrf || '';
    state.adminSessionToken = sess || '';
    try {
      if (state.csrfToken) sessionStorage.setItem(CSRF_KEY, state.csrfToken);
      else sessionStorage.removeItem(CSRF_KEY);
      if (state.adminSessionToken) sessionStorage.setItem(SESS_KEY, state.adminSessionToken);
      else sessionStorage.removeItem(SESS_KEY);
    } catch {}
  }

  function $(id) {
    return document.getElementById(id);
  }

  function applyTheme(value, persist = true) {
    const normalized = value === 'light' || value === 'dark' ? value : 'light dark';
    const meta = document.querySelector('meta[name="color-scheme"]');
    if (meta) meta.content = normalized;
    if (persist) {
      try {
        if (normalized === 'light dark') localStorage.removeItem(THEME_STORAGE_KEY);
        else localStorage.setItem(THEME_STORAGE_KEY, normalized);
      } catch {}
    }
    document.querySelectorAll('[data-theme-option]').forEach((btn) => {
      const active = btn.dataset.themeOption === normalized;
      btn.classList.toggle('active', active);
      btn.setAttribute('aria-checked', String(active));
    });
  }

  function initThemeButtons() {
    let cur = 'light dark';
    try { cur = localStorage.getItem(THEME_STORAGE_KEY) || 'light dark'; } catch {}
    applyTheme(cur, false);
    document.addEventListener('click', (e) => {
      const btn = e.target.closest('[data-theme-option]');
      if (btn) applyTheme(btn.dataset.themeOption, true);
    });
    window.addEventListener('storage', (e) => {
      if (e.key === THEME_STORAGE_KEY) applyTheme(e.newValue || 'light dark', false);
    });
  }

  function showBanner(msg, type = 'error') {
    const el = $('adminBannerAlert');
    if (!el) return;
    if (!msg) {
      el.className = 'dialog-alert hidden';
      el.textContent = '';
      return;
    }
    el.className = `dialog-alert ${type}`;
    el.textContent = msg;
  }

  function toBase64Utf8(str) {
    const bytes = new TextEncoder().encode(String(str || ''));
    let bin = '';
    for (let i = 0; i < bytes.length; i++) bin += String.fromCharCode(bytes[i]);
    return btoa(bin);
  }

  async function api(url, options = {}) {
    const headers = { ...(options.headers || {}) };
    if (state.csrfToken && !headers['X-Admin-CSRF']) {
      headers['X-Admin-CSRF'] = state.csrfToken;
    }
    if (state.adminSessionToken && !headers['X-Admin-Session']) {
      headers['X-Admin-Session'] = state.adminSessionToken;
    }
    if (options.body && typeof options.body === 'string' && !headers['Content-Type']) {
      headers['Content-Type'] = 'application/json';
    }
    const res = await fetch(url, { credentials: 'same-origin', ...options, headers });
    const text = await res.text();
    let json = {};
    try { json = text ? JSON.parse(text) : {}; } catch { json = { message: text }; }
    if (!res.ok) {
      const err = new Error(json.message || `请求失败 (${res.status})`);
      err.status = res.status;
      err.code = json.error;
      throw err;
    }
    return json;
  }

  function setVisibleView(viewId) {
    ['adminLoginView', 'adminDeniedView', 'adminElevateView', 'adminConsoleView'].forEach((id) => {
      const el = $(id);
      if (el) el.classList.toggle('hidden', id !== viewId);
    });
  }

  function formatBytes(b) {
    const n = Number(b) || 0;
    if (n < 1024) return `${n} B`;
    if (n < 1024 * 1024) return `${(n / 1024).toFixed(1)} KB`;
    return `${(n / (1024 * 1024)).toFixed(2)} MB`;
  }

  function renderReleasesAndAudit(overview) {
    const relList = $('adminReleasesList');
    relList.textContent = '';
    const releases = Array.isArray(overview.releases) ? overview.releases : [];
    if (releases.length === 0) {
      relList.textContent = '暂无后台上传的版本记录。';
    } else {
      for (const r of releases) {
        const row = document.createElement('div');
        row.className = 'admin-list-item';
        const info = document.createElement('div');
        const title = document.createElement('strong');
        title.textContent = `${r.platform} · ${r.version}${r.is_latest ? ' [当前最新]' : ''}`;
        const meta = document.createElement('div');
        meta.className = 'muted-note';
        meta.textContent = `${r.file_name || '外部链接'} (${formatBytes(r.file_size)}) · ${r.changelog || '无更新日志'}`;
        info.append(title, meta);

        const delBtn = document.createElement('button');
        delBtn.type = 'button';
        delBtn.className = 'btn btn-ghost btn-sm';
        delBtn.textContent = '删除';
        delBtn.addEventListener('click', async () => {
          try {
            await api(`/api/admin/releases/${r.id}`, { method: 'DELETE' });
            await loadOverview();
          } catch (err) {
            showBanner(err.message, 'error');
          }
        });
        row.append(info, delBtn);
        relList.appendChild(row);
      }
    }

    const auditList = $('adminAuditList');
    auditList.textContent = '';
    const logs = Array.isArray(overview.auditLogs) ? overview.auditLogs : [];
    if (logs.length === 0) {
      auditList.textContent = '暂无操作审计记录。';
    } else {
      for (const l of logs) {
        const row = document.createElement('div');
        row.className = 'admin-list-item';
        const info = document.createElement('div');
        const title = document.createElement('strong');
        title.textContent = `${l.action} · ${l.actor_email}`;
        const meta = document.createElement('div');
        meta.className = 'muted-note';
        meta.textContent = `${l.created_at.slice(0, 19).replace('T', ' ')} · ${l.ip} ${l.detail ? '· ' + l.detail : ''}`;
        info.append(title, meta);
        row.appendChild(info);
        auditList.appendChild(row);
      }
    }
  }

  function populateProfileForm(overview) {
    const p = overview.profile || {};
    const f = p.filing || {};
    const s = p.server || {};
    const a = p.admin || {};
    const sm = p.smtp || {};
    const wx = p.wechatMini || {};

    $('profSiteName').value = f.siteName || '';
    $('profOwnerName').value = f.ownerName || '';
    $('profIcpNumber').value = f.icpNumber || '';
    $('profContactEmail').value = f.contactEmail || '';
    $('profPublicUrl').value = s.publicBaseUrl || '';
    $('profAdminEmails').value = Array.isArray(a.emails) ? a.emails.join(', ') : '';
    $('profReviewMode').checked = Boolean(f.reviewMode);
    $('profSampleIcp').checked = Boolean(f.isSampleIcp);

    $('profSmtpHost').value = sm.host || '';
    $('profSmtpUser').value = sm.user || '';
    $('profSmtpPass').value = '';
    $('profSmtpPass').placeholder = sm.hasPass ? '已设置授权码，留空表示保持不变' : '填写邮箱 SMTP 授权码';
    $('profSmtpEnabled').checked = Boolean(sm.enabled);

    if ($('profWxMiniAppId')) $('profWxMiniAppId').value = wx.appId || '';
    if ($('profWxMiniAppSecret')) {
      $('profWxMiniAppSecret').value = '';
      $('profWxMiniAppSecret').placeholder = wx.hasAppSecret ? '已设置 AppSecret，留空表示保持不变' : '填写小程序 AppSecret';
    }
    if ($('profWxMiniPage')) $('profWxMiniPage').value = wx.loginPage || 'pages/qr-login/index';
    if ($('profWxMiniEnvVersion')) $('profWxMiniEnvVersion').value = wx.envVersion || 'release';
    if ($('profWxMiniEnabled')) $('profWxMiniEnabled').checked = Boolean(wx.enabled);

    const st = overview.stats || {};
    $('adminStatsSummary').textContent = `注册用户 ${st.userCount || 0} 人 · 最新版本 ${st.latestVersion || '-'} · 配置文件 ${overview.profilePath || 'site_profile.json'}`;
  }

  async function loadOverview() {
    const ov = await api('/api/admin/overview');
    state.overview = ov;
    if (ov.csrfToken) state.csrfToken = ov.csrfToken;
    populateProfileForm(ov);
    renderReleasesAndAudit(ov);
  }

  async function refreshAdminState() {
    showBanner('');
    let me;
    try {
      me = await api('/api/auth/me');
    } catch {
      saveAdminTokens('', '');
      $('adminUserBadge').classList.add('hidden');
      $('adminLockBtn').classList.add('hidden');
      $('adminLogoutBtn').classList.add('hidden');
      setVisibleView('adminLoginView');
      return;
    }

    state.me = me;
    $('adminUserBadge').textContent = `${me.user.nickname} (${me.user.email})`;
    $('adminUserBadge').classList.remove('hidden');
    $('adminLogoutBtn').classList.remove('hidden');

    if (!me.user.isAdmin) {
      saveAdminTokens('', '');
      $('adminLockBtn').classList.add('hidden');
      setVisibleView('adminDeniedView');
      return;
    }

    if ($('elevateOtpField')) {
      $('elevateOtpField').classList.toggle('hidden', !me.adminRequireEmailOtp);
    }

    const hasSession = Boolean(me.adminUnlocked || state.adminSessionToken);
    if (!hasSession) {
      $('adminLockBtn').classList.add('hidden');
      setVisibleView('adminElevateView');
      return;
    }

    $('adminLockBtn').classList.remove('hidden');
    setVisibleView('adminConsoleView');
    try {
      await loadOverview();
    } catch (err) {
      saveAdminTokens('', '');
      $('adminLockBtn').classList.add('hidden');
      setVisibleView('adminElevateView');
      showBanner(err.message || '管理会话已失效，请重新验证解锁', 'error');
    }
  }

  function bindEvents() {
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

    $('adminLoginForm').addEventListener('submit', async (e) => {
      e.preventDefault();
      if (!e.target.reportValidity()) return;
      showBanner('');
      try {
        await api('/api/auth/login', {
          method: 'POST',
          body: JSON.stringify({
            email: $('adminLoginEmail').value.trim(),
            password: $('adminLoginPw').value,
          }),
        });
        await refreshAdminState();
      } catch (err) {
        showBanner(err.message, 'error');
      }
    });

    $('adminElevateForm').addEventListener('submit', async (e) => {
      e.preventDefault();
      if (!e.target.reportValidity()) return;
      showBanner('');
      try {
        const res = await api('/api/admin/elevate', {
          method: 'POST',
          body: JSON.stringify({
            password: $('elevatePassword').value,
            emailCode: $('elevateOtpCode').value.trim(),
          }),
        });
        saveAdminTokens(res.csrfToken || '', res.adminSessionToken || '');
        $('elevatePassword').value = '';
        await refreshAdminState();
      } catch (err) {
        if (err.code === 'INVALID_CODE' || err.code === 'CODE_EXPIRED') {
          $('elevateOtpField').classList.remove('hidden');
        }
        showBanner(err.message, 'error');
      }
    });

    $('sendAdminOtpBtn').addEventListener('click', async () => {
      try {
        const res = await api('/api/auth/send-code', {
          method: 'POST',
          body: JSON.stringify({ purpose: 'admin_otp' }),
        });
        showBanner(res.message || '验证码已发送', 'ok');
      } catch (err) {
        showBanner(err.message, 'error');
      }
    });

    $('adminLockBtn').addEventListener('click', async () => {
      await api('/api/admin/lock', { method: 'POST' }).catch(() => {});
      saveAdminTokens('', '');
      await refreshAdminState();
    });

    $('adminLogoutBtn').addEventListener('click', async () => {
      await api('/api/auth/logout', { method: 'POST' }).catch(() => {});
      saveAdminTokens('', '');
      await refreshAdminState();
    });

    $('adminUploadForm').addEventListener('submit', async (e) => {
      e.preventDefault();
      const fb = $('relUploadFeedback');
      const file = $('relFile').files && $('relFile').files[0];
      const version = $('relVersion').value.trim();
      const changelog = $('relChangelog').value.trim();
      if (!file || !version) {
        fb.textContent = '请选择文件并填写版本号';
        fb.className = 'feedback-inline error';
        return;
      }
      fb.textContent = `正在上传 ${file.name}...`;
      fb.className = 'feedback-inline';
      $('relUploadBtn').disabled = true;

      try {
        const res = await api('/api/admin/releases/upload', {
          method: 'POST',
          headers: {
            'Content-Type': 'application/octet-stream',
            'X-Platform': $('relPlatform').value,
            'X-Version': version,
            'X-File-Name': file.name,
            'X-Changelog-B64': toBase64Utf8(changelog),
            'X-Mandatory': $('relMandatory').checked ? '1' : '0',
          },
          body: file,
        });
        fb.textContent = `发布成功：${res.version} (${formatBytes(res.fileSize)})`;
        fb.className = 'feedback-inline ok';
        $('relFile').value = '';
        await loadOverview();
      } catch (err) {
        fb.textContent = err.message;
        fb.className = 'feedback-inline error';
      } finally {
        $('relUploadBtn').disabled = false;
      }
    });

    $('adminProfileForm').addEventListener('submit', async (e) => {
      e.preventDefault();
      const fb = $('profSaveFeedback');
      fb.textContent = '保存中...';
      fb.className = 'feedback-inline';
      try {
        const emails = $('profAdminEmails').value
          .split(/[,，\s]+/)
          .map((s) => s.trim().toLowerCase())
          .filter(Boolean);
        const passInput = $('profSmtpPass').value.trim();
        const wxSecretInput = $('profWxMiniAppSecret') ? $('profWxMiniAppSecret').value.trim() : '';
        await api('/api/admin/profile', {
          method: 'PUT',
          body: JSON.stringify({
            server: { publicBaseUrl: $('profPublicUrl').value.trim() },
            admin: { emails },
            filing: {
              siteName: $('profSiteName').value.trim(),
              ownerName: $('profOwnerName').value.trim(),
              icpNumber: $('profIcpNumber').value.trim(),
              contactEmail: $('profContactEmail').value.trim(),
              reviewMode: $('profReviewMode').checked,
              isSampleIcp: $('profSampleIcp').checked,
            },
            smtp: {
              enabled: $('profSmtpEnabled').checked,
              host: $('profSmtpHost').value.trim(),
              user: $('profSmtpUser').value.trim(),
              fromEmail: $('profSmtpUser').value.trim(),
              pass: passInput || KEEP_EXISTING,
            },
            wechatMini: {
              enabled: $('profWxMiniEnabled') ? $('profWxMiniEnabled').checked : false,
              appId: $('profWxMiniAppId') ? $('profWxMiniAppId').value.trim() : '',
              appSecret: wxSecretInput || KEEP_EXISTING,
              loginPage: $('profWxMiniPage') ? $('profWxMiniPage').value.trim() : 'pages/qr-login/index',
              envVersion: $('profWxMiniEnvVersion') ? $('profWxMiniEnvVersion').value : 'release',
            },
          }),
        });
        fb.textContent = '已写入 site_profile.json 并生效';
        fb.className = 'feedback-inline ok';
        await loadOverview();
      } catch (err) {
        fb.textContent = err.message;
        fb.className = 'feedback-inline error';
      }
    });
  }

  document.addEventListener('DOMContentLoaded', () => {
    initThemeButtons();
    bindEvents();
    refreshAdminState();
  });
})();
