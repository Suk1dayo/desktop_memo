(function () {
  'use strict';

  const AI_FAB_STORAGE_KEY = 'dm_ai_fab_visible';

  const DEFAULT_SECTION_TIMES = [
    [1, '08:00', '08:45'],
    [2, '08:55', '09:40'],
    [3, '10:00', '10:45'],
    [4, '10:55', '11:40'],
    [5, '14:00', '14:45'],
    [6, '14:55', '15:40'],
    [7, '16:00', '16:45'],
    [8, '16:55', '17:40'],
    [9, '19:00', '19:45'],
    [10, '19:55', '20:40'],
    [11, '20:50', '21:35'],
    [12, '21:40', '22:25'],
    [13, '22:30', '23:15'],
    [14, '23:20', '23:55'],
  ];

  const AI_PRESETS = {
    deepseek: { baseUrl: 'https://api.deepseek.com', model: 'deepseek-chat' },
    deepseek_flash: { baseUrl: 'https://api.deepseek.com', model: 'deepseek-chat' },
    deepseek_reasoner: { baseUrl: 'https://api.deepseek.com', model: 'deepseek-reasoner' },
    openai: { baseUrl: 'https://api.openai.com/v1', model: 'gpt-4o-mini' },
    siliconflow: { baseUrl: 'https://api.siliconflow.cn/v1', model: 'Qwen/Qwen2.5-72B-Instruct' },
    qwen: { baseUrl: 'https://dashscope.aliyuncs.com/compatible-mode/v1', model: 'qwen-plus' },
    custom: { baseUrl: '', model: '' },
  };

  const TAB_TITLES = {
    quadrants: '待办',
    schedule: '待办',
    timetable: '每周课表',
    notes: '云端便签',
    parcels: '取件盒',
    extract: 'AI 对话提取',
    account: '个人中心与设置',
  };

  function emptyTombstones() {
    return { Tasks: {}, StickyNotes: {}, Courses: {}, Parcels: {} };
  }

  function normalizeTombstones(raw) {
    const out = emptyTombstones();
    if (!raw || typeof raw !== 'object' || Array.isArray(raw)) return out;
    ['Tasks', 'StickyNotes', 'Courses', 'Parcels'].forEach((kind) => {
      const bucket = raw[kind];
      if (bucket && typeof bucket === 'object' && !Array.isArray(bucket)) {
        Object.keys(bucket).forEach((id) => {
          if (id) out[kind][id] = String(bucket[id] || '');
        });
      }
    });
    return out;
  }

  function cloneTombstones(t) {
    return normalizeTombstones(t);
  }

  function markDeleted(kind, id) {
    if (!id) return;
    if (!state.deletedIds || typeof state.deletedIds !== 'object' || Array.isArray(state.deletedIds)) {
      state.deletedIds = emptyTombstones();
    }
    if (!state.deletedIds[kind] || typeof state.deletedIds[kind] !== 'object') {
      state.deletedIds[kind] = {};
    }
    state.deletedIds[kind][id] = new Date().toISOString();
  }

  const state = {
    user: null,
    wechatEnabled: false,
    wechatBinding: null,
    syncVersion: 0,
    data: null,
    deletedIds: emptyTombstones(),
    configVersion: 0,
    aiConfig: null,
    hasApiKey: false,
    maskedApiKey: '',
    activeTab: 'quadrants',
    tasksViewMode: 'quadrants',
    scheduleFilter: 'active',
    searchQuery: '',
    selectedWeek: 1,
    pendingAttachments: [],
    extractImageBase64: '',
    extractMimeType: 'image/jpeg',
    extractCandidates: [],
    quickAiImageBase64: '',
    quickAiMimeType: 'image/jpeg',
    quickAiCandidates: [],
    noteDayOffsets: {},
    undoSnapshot: null,
    undoTimer: null,
    syncing: false,
    mergeInFlight: false,
    mergeQueued: false,
    mergePendingNotice: '',
    mergePendingRevived: {},
    authTab: 'email',
    wxTicket: '',
    wxPollTimer: 0,
    wxStatus: '',
  };

  function $(id) {
    return document.getElementById(id);
  }

  function uuid() {
    if (window.crypto && typeof window.crypto.randomUUID === 'function') {
      return window.crypto.randomUUID();
    }
    return 'id-' + Math.random().toString(36).slice(2, 10) + Date.now().toString(36);
  }

  function nowIsoLocal() {
    const d = new Date();
    const pad = (n) => String(n).padStart(2, '0');
    return `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())} ${pad(d.getHours())}:${pad(d.getMinutes())}:${pad(d.getSeconds())}`;
  }

  function formatDateYmd(date) {
    const pad = (n) => String(n).padStart(2, '0');
    return `${date.getFullYear()}-${pad(date.getMonth() + 1)}-${pad(date.getDate())}`;
  }

  function parseDeadline(iso) {
    if (!iso || typeof iso !== 'string') return null;
    const normalized = iso.trim().replace(' ', 'T');
    const d = new Date(normalized);
    return Number.isNaN(d.getTime()) ? null : d;
  }

  function deadlineInputValue(iso) {
    if (!iso) return '';
    const d = parseDeadline(iso);
    if (!d) return '';
    const pad = (n) => String(n).padStart(2, '0');
    return `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}T${pad(d.getHours())}:${pad(d.getMinutes())}`;
  }

  function fromDatetimeLocal(val) {
    if (!val) return '';
    return val.replace('T', ' ').slice(0, 16);
  }

  function shortDeadlineBadge(iso, completed) {
    if (!iso) return null;
    const target = parseDeadline(iso);
    if (!target) return { text: iso.slice(5, 16), cls: '' };
    const shortDate = iso.length >= 16 ? iso.slice(5, 16) : iso;
    if (completed) return { text: shortDate, cls: '' };
    const diffMs = target.getTime() - Date.now();
    if (diffMs < 0) {
      const h = Math.max(1, Math.floor(Math.abs(diffMs) / 3600000));
      return { text: `超时 ${h < 48 ? h + 'h' : Math.floor(h / 24) + '天'} · ${shortDate}`, cls: 'overdue' };
    }
    const mins = Math.floor(diffMs / 60000);
    if (mins < 60) return { text: `剩 ${mins}m · ${shortDate}`, cls: 'soon' };
    const hours = Math.floor(diffMs / 3600000);
    if (hours < 48) return { text: `剩 ${hours}h · ${shortDate}`, cls: 'soon' };
    const days = Math.floor(hours / 24);
    return { text: `剩 ${days}天 · ${shortDate}`, cls: '' };
  }

  function normalizeData(raw) {
    const base = raw && typeof raw === 'object' ? raw : {};
    const tt = base.Timetable && typeof base.Timetable === 'object' ? base.Timetable : {};
    const stickyNotes = Array.isArray(base.StickyNotes)
      ? base.StickyNotes
      : (Array.isArray(base.Notes) ? base.Notes : []);
    return {
      SchemaVersion: Number(base.SchemaVersion || 3),
      Tasks: Array.isArray(base.Tasks) ? base.Tasks : [],
      StickyNotes: stickyNotes,
      Parcels: Array.isArray(base.Parcels) ? base.Parcels : [],
      Timetable: {
        SemesterName: tt.SemesterName || '当前学期',
        SemesterStartMondayIso: tt.SemesterStartMondayIso || formatDateYmd(getMondayOfDate(new Date())),
        TotalWeeks: Number(tt.TotalWeeks || 20),
        SectionsPerDay: Number(tt.SectionsPerDay || 0),
        ShowWeekends: Boolean(tt.ShowWeekends),
        ShowTimeOnCard: tt.ShowTimeOnCard !== false,
        ShowLocationOnCard: tt.ShowLocationOnCard !== false,
        ShowTeacherOnCard: Boolean(tt.ShowTeacherOnCard),
        RowMinHeight: Number(tt.RowMinHeight || 52),
        Courses: Array.isArray(tt.Courses) ? tt.Courses : [],
        SectionTimes: Array.isArray(tt.SectionTimes) && tt.SectionTimes.length > 0
          ? tt.SectionTimes
          : DEFAULT_SECTION_TIMES.map(([Section, StartTime, EndTime]) => ({ Section, StartTime, EndTime })),
        LastSyncIso: tt.LastSyncIso || '',
      },
      LastModifiedIso: base.LastModifiedIso || nowIsoLocal(),
    };
  }

  function getMondayOfDate(d) {
    const dt = new Date(d.getFullYear(), d.getMonth(), d.getDate());
    const day = dt.getDay();
    const diff = day === 0 ? -6 : 1 - day;
    dt.setDate(dt.getDate() + diff);
    return dt;
  }

  function computeCurrentWeek(timetable) {
    if (!timetable || !timetable.SemesterStartMondayIso) return 1;
    const start = new Date(`${timetable.SemesterStartMondayIso}T00:00:00`);
    if (Number.isNaN(start.getTime())) return 1;
    const today = new Date();
    const diffDays = Math.floor((new Date(today.getFullYear(), today.getMonth(), today.getDate()) - start) / 86400000);
    const week = Math.floor(diffDays / 7) + 1;
    return Math.max(1, Math.min(timetable.TotalWeeks || 20, week));
  }

  function courseOccursInWeek(course, week) {
    const sw = Number(course.StartWeek || 1);
    const ew = Number(course.EndWeek || 20);
    if (Array.isArray(course.ExcludedWeeks) && course.ExcludedWeeks.includes(week)) return false;
    if (Array.isArray(course.CustomWeeks) && course.CustomWeeks.length > 0) {
      return course.CustomWeeks.includes(week);
    }
    if (week < sw || week > ew) return false;
    const wt = String(course.WeekType || 'all').toLowerCase();
    if (wt === 'odd') return week % 2 === 1;
    if (wt === 'even') return week % 2 === 0;
    return true;
  }

  /* 主题切换 + 圆形扩散动效（统一委托 theme-fx.js） */
  function initThemeControls() {
    if (window.DesktopMemoTheme && typeof window.DesktopMemoTheme.init === 'function') {
      window.DesktopMemoTheme.init();
    }
  }

  /* 弹窗背景滚动锁（防止手机端打开弹窗后滑动底层页面） */
  let scrollLockY = 0;
  let bodyScrollLocked = false;
  function syncBodyScrollLock() {
    const anyOpen = Boolean(document.querySelector('dialog[open]'));
    if (anyOpen && !bodyScrollLocked) {
      scrollLockY = window.scrollY || window.pageYOffset || 0;
      bodyScrollLocked = true;
      document.documentElement.classList.add('dm-modal-open');
      document.body.classList.add('dm-modal-open');
      document.body.style.top = `${-scrollLockY}px`;
    } else if (!anyOpen && bodyScrollLocked) {
      bodyScrollLocked = false;
      document.documentElement.classList.remove('dm-modal-open');
      document.body.classList.remove('dm-modal-open');
      document.body.style.top = '';
      window.scrollTo({ top: scrollLockY, left: 0, behavior: 'instant' });
    }
  }

  function prefersReducedMotion() {
    return Boolean(window.matchMedia && window.matchMedia('(prefers-reduced-motion: reduce)').matches);
  }

  function clearSourceSelected(dialogEl) {
    if (dialogEl && dialogEl._originEl) {
      dialogEl._originEl.classList.remove('is-source-selected');
      dialogEl._originEl = null;
    }
  }

  /* FLIP 从被点击的卡片展开弹出详情弹窗 */
  function openDialogFromElement(dialogEl, sourceEl) {
    if (!dialogEl) return;
    document.querySelectorAll('.is-source-selected').forEach((el) => el.classList.remove('is-source-selected'));
    const validSrc = sourceEl && sourceEl.isConnected ? sourceEl : null;
    let srcRect = null;
    if (validSrc) {
      validSrc.classList.add('is-source-selected');
      srcRect = validSrc.getBoundingClientRect();
    }
    dialogEl._originEl = validSrc;
    if (!dialogEl.open) dialogEl.showModal();
    syncBodyScrollLock();

    if (srcRect && !prefersReducedMotion() && typeof dialogEl.animate === 'function' && !dialogEl.classList.contains('ws-drawer-dialog')) {
      const dlgRect = dialogEl.getBoundingClientRect();
      if (dlgRect.width > 0 && dlgRect.height > 0) {
        const dx = (srcRect.left + srcRect.width * 0.5) - (dlgRect.left + dlgRect.width * 0.5);
        const dy = (srcRect.top + srcRect.height * 0.5) - (dlgRect.top + dlgRect.height * 0.5);
        const sx = Math.max(0.3, Math.min(1, srcRect.width / dlgRect.width));
        const sy = Math.max(0.16, Math.min(1, srcRect.height / dlgRect.height));
        dialogEl.getAnimations().forEach((a) => {
          try { a.cancel(); } catch {}
        });
        dialogEl.animate(
          [
            { transform: `translate(${dx.toFixed(1)}px, ${dy.toFixed(1)}px) scale(${sx.toFixed(3)}, ${sy.toFixed(3)})`, opacity: 0.72 },
            { transform: 'translate(0px, 0px) scale(1, 1)', opacity: 1 },
          ],
          { duration: 280, easing: 'cubic-bezier(0.22, 1, 0.36, 1)' }
        );
      }
    }
  }

  /* Top-Layer Dialog 动画 + Light Dismiss Fallback */
  let supportsDisplayTransitionCache;
  function canTransitionDisplay() {
    if (supportsDisplayTransitionCache !== undefined) return supportsDisplayTransitionCache;
    if (!window.CSS?.supports?.('transition-behavior', 'allow-discrete') || !document.body) {
      return false;
    }
    const probe = document.createElement('div');
    probe.style.cssText = 'transition: display 1s allow-discrete !important; display: block;';
    document.body.appendChild(probe);
    getComputedStyle(probe).display;
    probe.style.display = 'none';
    supportsDisplayTransitionCache = getComputedStyle(probe).display === 'block';
    probe.remove();
    return supportsDisplayTransitionCache;
  }

  function supportsTopLayerExit() {
    return Boolean(window.CSS?.supports?.('overlay', 'auto')) && canTransitionDisplay();
  }

  async function closeTopLayer(dialogEl) {
    if (!dialogEl || !dialogEl.open) return;
    const originEl = dialogEl._originEl;
    if (
      originEl &&
      originEl.isConnected &&
      !prefersReducedMotion() &&
      typeof dialogEl.animate === 'function' &&
      !dialogEl.classList.contains('ws-drawer-dialog')
    ) {
      const srcRect = originEl.getBoundingClientRect();
      const dlgRect = dialogEl.getBoundingClientRect();
      if (dlgRect.width > 0 && dlgRect.height > 0 && srcRect.width > 0 && srcRect.height > 0) {
        const dx = (srcRect.left + srcRect.width * 0.5) - (dlgRect.left + dlgRect.width * 0.5);
        const dy = (srcRect.top + srcRect.height * 0.5) - (dlgRect.top + dlgRect.height * 0.5);
        const sx = Math.max(0.3, Math.min(1, srcRect.width / dlgRect.width));
        const sy = Math.max(0.16, Math.min(1, srcRect.height / dlgRect.height));
        const anim = dialogEl.animate(
          [
            { transform: 'translate(0px, 0px) scale(1, 1)', opacity: 1 },
            { transform: `translate(${dx.toFixed(1)}px, ${dy.toFixed(1)}px) scale(${sx.toFixed(3)}, ${sy.toFixed(3)})`, opacity: 0 },
          ],
          { duration: 180, easing: 'cubic-bezier(0.4, 0, 1, 1)' }
        );
        await Promise.race([anim.finished.catch(() => {}), new Promise((r) => setTimeout(r, 200))]);
      }
      dialogEl.close();
      return;
    }

    if (!supportsTopLayerExit()) {
      dialogEl.setAttribute('data-closing', '');
      const animations = dialogEl.getAnimations({ subtree: true });
      if (animations.length > 0) {
        await Promise.race([
          Promise.allSettled(animations.map((a) => a.finished)),
          new Promise((r) => setTimeout(r, 200)),
        ]);
      }
      dialogEl.removeAttribute('data-closing');
    }
    dialogEl.close();
  }

  function setupDialogs() {
    const isOutside = (e, dlg) => {
      const r = dlg.getBoundingClientRect();
      return e.clientX < r.left || e.clientX > r.right || e.clientY < r.top || e.clientY > r.bottom;
    };

    const obs = typeof MutationObserver === 'function'
      ? new MutationObserver(() => syncBodyScrollLock())
      : null;

    document.querySelectorAll('dialog').forEach((dlg) => {
      if (obs) obs.observe(dlg, { attributes: true, attributeFilter: ['open'] });

      dlg.addEventListener('cancel', (ev) => {
        ev.preventDefault();
        closeTopLayer(dlg);
      });

      dlg.addEventListener('close', () => {
        dlg.returnValue = '';
        clearSourceSelected(dlg);
        if (dlg.id === 'wsAuthDialog') stopWsWxPoll();
        syncBodyScrollLock();
      });

      if (!dlg.hasAttribute('data-no-light-dismiss') && !('closedBy' in HTMLDialogElement.prototype)) {
        let pressedOutside = false;
        dlg.addEventListener('pointerdown', (e) => {
          pressedOutside = isOutside(e, dlg);
        });
        dlg.addEventListener('pointerup', (e) => {
          if (pressedOutside && isOutside(e, dlg)) closeTopLayer(dlg);
        });
      }
    });

    document.querySelectorAll('[data-close-dialog]').forEach((btn) => {
      btn.addEventListener('click', () => {
        const target = $(btn.getAttribute('data-close-dialog'));
        if (target) closeTopLayer(target);
      });
    });
  }

  /* Toast & Undo */
  let toastTimer = null;
  function showToast(msg, kind = '') {
    const el = $('wsToast');
    if (!el) return;
    el.textContent = msg;
    el.className = 'ws-toast' + (kind ? ` ${kind}` : '');
    if (toastTimer) clearTimeout(toastTimer);
    toastTimer = setTimeout(() => {
      el.classList.add('hidden');
    }, 3400);
  }

  function pushUndo(label, snapshotData, snapshotDeletedIds, meta = {}) {
    state.undoSnapshot = {
      data: JSON.parse(JSON.stringify(snapshotData)),
      deletedIds: cloneTombstones(snapshotDeletedIds),
      meta: meta || {},
    };
    $('wsUndoText').textContent = label;
    $('wsUndoBanner').classList.remove('hidden');
    if (state.undoTimer) clearTimeout(state.undoTimer);
    state.undoTimer = setTimeout(() => {
      $('wsUndoBanner').classList.add('hidden');
      state.undoSnapshot = null;
    }, 9000);
  }

  function mergeRevivedMap(base, extra) {
    const out = { ...(base || {}) };
    if (!extra || typeof extra !== 'object') return out;
    Object.keys(extra).forEach((kind) => {
      const arr = Array.isArray(extra[kind]) ? extra[kind] : [];
      if (arr.length === 0) return;
      const set = new Set([...(Array.isArray(out[kind]) ? out[kind] : []), ...arr.filter(Boolean)]);
      out[kind] = Array.from(set);
    });
    return out;
  }

  function computeUndoRevivedAndBump(snap) {
    const revived = mergeRevivedMap({}, snap.meta?.revived);
    const curDel = state.deletedIds || {};
    const snapDel = snap.deletedIds || {};
    ['Tasks', 'StickyNotes', 'Courses', 'Parcels'].forEach((kind) => {
      const extra = Object.keys(curDel[kind] || {}).filter((id) => !(snapDel[kind] && snapDel[kind][id]));
      if (extra.length > 0) {
        revived[kind] = Array.from(new Set([...(revived[kind] || []), ...extra]));
      }
    });

    const bumpIso = new Date().toISOString();
    const touchedMap = new Map();
    if (Array.isArray(snap.meta?.touched)) {
      snap.meta.touched.forEach(({ kind, ids }) => {
        if (!kind || !Array.isArray(ids)) return;
        const set = touchedMap.get(kind) || new Set();
        ids.forEach((id) => { if (id) set.add(id); });
        touchedMap.set(kind, set);
      });
    }

    const bumpList = (kind, snapList, curList) => {
      if (!Array.isArray(snapList)) return;
      const curById = new Map((Array.isArray(curList) ? curList : []).filter((x) => x && x.Id).map((x) => [x.Id, x]));
      const touched = touchedMap.get(kind) || new Set();
      const revivedSet = new Set(revived[kind] || []);
      snapList.forEach((item) => {
        if (!item || !item.Id) return;
        const curItem = curById.get(item.Id);
        const changed = !curItem || JSON.stringify(curItem) !== JSON.stringify(item);
        if (changed || touched.has(item.Id) || revivedSet.has(item.Id)) {
          item.UpdatedAtIso = bumpIso;
        }
      });
    };

    bumpList('Tasks', snap.data?.Tasks, state.data?.Tasks);
    bumpList('StickyNotes', snap.data?.StickyNotes, state.data?.StickyNotes);
    bumpList('Parcels', snap.data?.Parcels, state.data?.Parcels);
    bumpList('Courses', snap.data?.Timetable?.Courses, state.data?.Timetable?.Courses);
    return revived;
  }

  /* API 请求 */
  async function apiJson(url, options = {}) {
    const res = await fetch(url, {
      credentials: 'same-origin',
      headers: {
        'Content-Type': 'application/json',
        ...(options.headers || {}),
      },
      ...options,
    });
    const text = await res.text();
    let json = {};
    try {
      json = JSON.parse(text);
    } catch {
      json = { ok: false, error: `服务端响应异常 (${res.status})` };
    }
    if (!res.ok || json.ok === false) {
      const err = new Error(json.error || `请求失败 (${res.status})`);
      err.status = res.status;
      throw err;
    }
    return json;
  }

  function setSyncBadge(text) {
    const el = $('wsSyncBadge');
    if (el) el.textContent = text;
  }

  async function pullAllCloudState(showSuccessToast = false) {
    if (state.syncing) return;
    state.syncing = true;
    setSyncBadge('同步中…');
    try {
      const [syncResp, cfgResp, meResp] = await Promise.all([
        apiJson('/api/sync/state', { method: 'GET' }),
        apiJson('/api/sync/config?masked=1', { method: 'GET' }),
        apiJson('/api/auth/me', { method: 'GET' }).catch(() => null),
      ]);
      state.syncVersion = Number(syncResp.syncVersion || 0);
      state.data = normalizeData(syncResp.data);
      state.deletedIds = normalizeTombstones(syncResp.deletedIds);
      state.selectedWeek = computeCurrentWeek(state.data.Timetable);
      state.configVersion = Number(cfgResp.configVersion || 0);
      state.aiConfig = cfgResp.config || {};
      state.hasApiKey = Boolean(cfgResp.hasApiKey);
      state.maskedApiKey = cfgResp.maskedApiKey || '';
      if (meResp && meResp.user) {
        state.user = meResp.user;
        state.wechatBinding = meResp.wechatBinding || null;
      }
      setSyncBadge('云端已同步');
      renderAll();
      if (showSuccessToast) showToast('已与云端保持最新同步', 'ok');
    } catch (e) {
      setSyncBadge('同步异常');
      showToast(e.message, 'err');
    } finally {
      state.syncing = false;
    }
  }

  async function pushMergeToCloud(notice, revivedIds = null) {
    if (!state.data) return;
    state.data.LastModifiedIso = nowIsoLocal();
    renderAll();
    setSyncBadge('保存中…');
    if (notice) state.mergePendingNotice = notice;
    if (revivedIds) {
      state.mergePendingRevived = mergeRevivedMap(state.mergePendingRevived, revivedIds);
    }
    if (state.mergeInFlight) {
      state.mergeQueued = true;
      return;
    }
    state.mergeInFlight = true;
    try {
      while (true) {
        state.mergeQueued = false;
        const currentNotice = state.mergePendingNotice;
        const currentRevived = state.mergePendingRevived;
        state.mergePendingNotice = '';
        state.mergePendingRevived = {};
        const resp = await apiJson('/api/sync/merge', {
          method: 'POST',
          body: JSON.stringify({
            baseSyncVersion: state.syncVersion,
            data: state.data,
            deletedIds: state.deletedIds,
            revivedIds: currentRevived,
          }),
        });
        state.syncVersion = Number(resp.syncVersion || state.syncVersion + 1);
        if (!state.mergeQueued) {
          state.data = normalizeData(resp.data);
          state.deletedIds = normalizeTombstones(resp.deletedIds);
          setSyncBadge('云端已同步');
          renderAll();
          if (currentNotice) showToast(currentNotice, 'ok');
          break;
        }
      }
    } catch (e) {
      setSyncBadge('待同步');
      showToast(e.message, 'err');
    } finally {
      state.mergeInFlight = false;
    }
  }

  function sortTasksByPriority(list) {
    return list.slice().sort((a, b) => {
      const sa = Number(a.AiScore || 0);
      const sb = Number(b.AiScore || 0);
      if (sa !== sb) return sb - sa;
      const da = parseDeadline(a.DeadlineIso)?.getTime() || Number.MAX_SAFE_INTEGER;
      const db = parseDeadline(b.DeadlineIso)?.getTime() || Number.MAX_SAFE_INTEGER;
      if (da !== db) return da - db;
      const ca = Date.parse(String(a.CreatedAtIso || '').replace(' ', 'T')) || 0;
      const cb = Date.parse(String(b.CreatedAtIso || '').replace(' ', 'T')) || 0;
      return cb - ca;
    });
  }

  async function completeTaskWithSlash(task, slot, card, localSlash) {
    if (!state.data || card.dataset.completing === '1') return;
    if (window.DesktopMemoSlashFx && typeof window.DesktopMemoSlashFx.runSlashDissolve === 'function') {
      await window.DesktopMemoSlashFx.runSlashDissolve(slot, card, localSlash, {
        cardClass: 'ws-task-card',
        compact: true,
      });
    }
    const snapshotData = JSON.parse(JSON.stringify(state.data));
    const snapshotDeleted = cloneTombstones(state.deletedIds);
    const hit = state.data.Tasks.find((t) => t.Id === task.Id);
    if (!hit) {
      renderAll();
      return;
    }
    const ts = new Date().toISOString();
    hit.Completed = true;
    hit.CompletedAtIso = nowIsoLocal();
    hit.UpdatedAtIso = ts;
    pushUndo(`已完成「${hit.Title}」`, snapshotData, snapshotDeleted, {
      touched: [{ kind: 'Tasks', ids: [hit.Id] }],
    });
    await pushMergeToCloud('');
  }

  /* 紧凑质感任务卡（默认标题 + DDL + 轻量图标，点击编辑详情，勾选/划开化雾完成） */
  function createTaskCard(task, options = {}) {
    const slot = document.createElement('div');
    slot.className = 'ws-task-slot';

    const card = document.createElement('div');
    const qNum = task.Quadrant >= 1 && task.Quadrant <= 4 ? Number(task.Quadrant) : 2;
    card.className = 'ws-task-card' + (task.Completed ? ' is-done' : '');
    card.dataset.q = String(qNum);

    const checkBtn = document.createElement('button');
    checkBtn.type = 'button';
    checkBtn.className = 'ws-task-check-btn' + (task.Completed ? ' is-checked' : '');
    checkBtn.setAttribute('aria-label', task.Completed ? `恢复待办 ${task.Title}` : `完成待办 ${task.Title}`);
    checkBtn.innerHTML = '<svg width="12" height="12" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="3" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="M20 6 9 17l-5-5"/></svg>';
    checkBtn.addEventListener('click', async (ev) => {
      ev.stopPropagation();
      if (task.Completed) {
        task.Completed = false;
        task.CompletedAtIso = '';
        task.UpdatedAtIso = new Date().toISOString();
        await pushMergeToCloud('已恢复为待办');
      } else {
        await completeTaskWithSlash(task, slot, card, null);
      }
    });

    const body = document.createElement('div');
    body.className = 'ws-task-body';
    body.title = '点击查看或编辑详情';
    body.addEventListener('click', () => openTaskDialog(task, card));

    const titleEl = document.createElement('div');
    titleEl.className = 'ws-task-title';
    titleEl.textContent = task.Title || '(无标题)';
    body.appendChild(titleEl);

    const meta = document.createElement('div');
    meta.className = 'ws-task-meta';

    if (options.showQuadrantTag) {
      const qTag = document.createElement('span');
      qTag.className = 'ws-tag';
      qTag.textContent = `Q${qNum}`;
      meta.appendChild(qTag);
    }

    const badge = shortDeadlineBadge(task.DeadlineIso, task.Completed);
    if (badge) {
      const dlEl = document.createElement('span');
      dlEl.className = 'ws-tag' + (badge.cls ? ` ${badge.cls}` : '');
      dlEl.textContent = badge.text;
      meta.appendChild(dlEl);
    }

    if (Number(task.AiScore || 0) >= 80 && !task.Completed) {
      const pri = document.createElement('span');
      pri.className = 'ws-tag ai';
      pri.title = task.AiReason || 'AI 高优先级推荐';
      pri.innerHTML = '<svg width="11" height="11" viewBox="0 0 24 24" fill="currentColor" aria-hidden="true"><path d="M12 2l2.9 6.1L22 9.2l-5 4.9 1.2 6.9L12 17.7 5.8 21l1.2-6.9-5-4.9 7.1-1.1L12 2z"/></svg><span>优先</span>';
      meta.appendChild(pri);
    }

    if (task.Notes && String(task.Notes).trim()) {
      const noteIco = document.createElement('span');
      noteIco.className = 'ws-task-meta-ico';
      noteIco.title = '含备注';
      noteIco.innerHTML = '<svg width="12" height="12" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" aria-hidden="true"><path d="M4 6h16M4 12h16M4 18h10"/></svg>';
      meta.appendChild(noteIco);
    }

    if (Array.isArray(task.AttachmentFiles) && task.AttachmentFiles.length > 0) {
      const attIco = document.createElement('span');
      attIco.className = 'ws-task-meta-ico';
      attIco.title = `${task.AttachmentFiles.length} 个附件`;
      attIco.innerHTML = '<svg width="12" height="12" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><rect x="3" y="3" width="18" height="18" rx="2"/><circle cx="8.5" cy="8.5" r="1.5"/><path d="m21 15-5-5L5 21"/></svg>';
      meta.appendChild(attIco);
    }

    if (meta.childNodes.length > 0) body.appendChild(meta);

    const actions = document.createElement('div');
    actions.className = 'ws-task-actions';

    const delBtn = document.createElement('button');
    delBtn.type = 'button';
    delBtn.className = 'btn btn-ghost btn-xs ws-icon-btn';
    delBtn.setAttribute('aria-label', `删除 ${task.Title}`);
    delBtn.title = '删除';
    delBtn.innerHTML = '<svg class="dm-ico dm-ico-sm" width="14" height="14" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.9" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="M3 6h18"/><path d="M8 6V4h8v2"/><path d="M19 6l-1 14H6L5 6"/></svg>';
    delBtn.addEventListener('click', async (ev) => {
      ev.stopPropagation();
      const snapshotData = JSON.parse(JSON.stringify(state.data));
      const snapshotDeleted = cloneTombstones(state.deletedIds);
      state.data.Tasks = state.data.Tasks.filter((t) => t.Id !== task.Id);
      markDeleted('Tasks', task.Id);
      pushUndo(`已删除「${task.Title}」`, snapshotData, snapshotDeleted, {
        revived: { Tasks: [task.Id] },
      });
      await pushMergeToCloud('');
    });

    actions.appendChild(delBtn);

    card.appendChild(checkBtn);
    card.appendChild(body);
    card.appendChild(actions);
    slot.appendChild(card);

    if (!task.Completed && window.DesktopMemoSlashFx && typeof window.DesktopMemoSlashFx.attachTouchSlash === 'function') {
      window.DesktopMemoSlashFx.attachTouchSlash(slot, card, (localSlash) => {
        completeTaskWithSlash(task, slot, card, localSlash);
      });
    }

    return slot;
  }

  function updateQuadrantOverflowHint(q) {
    const listEl = $(`qList${q}`);
    const hintEl = $(`qMore${q}`);
    if (!listEl || !hintEl) return;
    const isDesktop = window.innerWidth > 900;
    const remaining = listEl.scrollHeight - listEl.clientHeight - listEl.scrollTop;
    if (!isDesktop || remaining <= 12) {
      hintEl.classList.add('hidden');
      return;
    }
    const approxHidden = Math.max(1, Math.ceil(remaining / 56));
    hintEl.textContent = `下方还有 ${approxHidden} 项`;
    hintEl.classList.remove('hidden');
  }

  function setTasksViewMode(mode) {
    const next = mode === 'list' ? 'list' : 'quadrants';
    state.tasksViewMode = next;
    const quadGrid = $('wsQuadGrid');
    const schedPanel = $('wsSchedulePanel');
    if (quadGrid) quadGrid.classList.toggle('hidden', next !== 'quadrants');
    if (schedPanel) schedPanel.classList.toggle('hidden', next !== 'list');
    document.querySelectorAll('[data-tasks-view]').forEach((btn) => {
      const active = btn.dataset.tasksView === next;
      btn.classList.toggle('active', active);
      btn.setAttribute('aria-selected', String(active));
    });
    if (next === 'quadrants') {
      requestAnimationFrame(() => {
        for (let q = 1; q <= 4; q++) updateQuadrantOverflowHint(q);
      });
    }
  }

  /* 渲染各视图 */
  function renderQuadrants() {
    const tasks = state.data ? state.data.Tasks : [];
    const active = tasks.filter((t) => !t.Completed);
    const done = tasks.filter((t) => t.Completed);
    const overdue = active.filter((t) => {
      const d = parseDeadline(t.DeadlineIso);
      return d && d.getTime() < Date.now();
    });
    const todayCourses = (state.data?.Timetable?.Courses || []).filter((c) => {
      const jsDay = new Date().getDay();
      const dow = jsDay === 0 ? 7 : jsDay;
      return Number(c.DayOfWeek) === dow && courseOccursInWeek(c, computeCurrentWeek(state.data.Timetable));
    });

    const strip = $('wsStatsStrip');
    strip.textContent = '';
    [
      ['待办', String(active.length), false, () => setTasksViewMode('quadrants')],
      ['超时', String(overdue.length), overdue.length > 0, () => {
        state.scheduleFilter = 'overdue';
        setTasksViewMode('list');
        $('scheduleFilterPills')?.querySelectorAll('[data-filter]').forEach((p) => {
          p.classList.toggle('active', p.dataset.filter === 'overdue');
        });
        renderSchedule();
      }],
      ['今日课', String(todayCourses.length), false, () => switchTab('timetable')],
      ['已完成', String(done.length), false, () => {
        state.scheduleFilter = 'done';
        setTasksViewMode('list');
        $('scheduleFilterPills')?.querySelectorAll('[data-filter]').forEach((p) => {
          p.classList.toggle('active', p.dataset.filter === 'done');
        });
        renderSchedule();
      }],
    ].forEach(([label, val, isAlert, onClick]) => {
      const box = document.createElement('button');
      box.type = 'button';
      box.className = 'ws-stat-pill' + (isAlert ? ' is-alert' : '');
      const s = document.createElement('small');
      s.textContent = label;
      const b = document.createElement('strong');
      b.textContent = val;
      box.appendChild(s);
      box.appendChild(b);
      box.addEventListener('click', onClick);
      strip.appendChild(box);
    });

    for (let q = 1; q <= 4; q++) {
      const listEl = $(`qList${q}`);
      listEl.textContent = '';
      const qTasks = sortTasksByPriority(
        active.filter((t) => (q === 2 && (!t.Quadrant || t.Quadrant === 0) ? true : Number(t.Quadrant) === q))
      );
      $(`qCount${q}`).textContent = String(qTasks.length);
      if (qTasks.length === 0) {
        const empty = document.createElement('div');
        empty.className = 'ws-empty';
        empty.textContent = '暂无待办';
        listEl.appendChild(empty);
      } else {
        qTasks.forEach((t) => listEl.appendChild(createTaskCard(t)));
      }
    }
    requestAnimationFrame(() => {
      for (let q = 1; q <= 4; q++) updateQuadrantOverflowHint(q);
    });
  }

  function renderSchedule() {
    const listEl = $('wsScheduleList');
    listEl.textContent = '';
    const allTasks = state.data ? state.data.Tasks : [];
    const query = state.searchQuery.trim().toLowerCase();

    const filtered = allTasks.filter((t) => {
      if (state.scheduleFilter === 'active' && t.Completed) return false;
      if (state.scheduleFilter === 'done' && !t.Completed) return false;
      if (state.scheduleFilter === 'overdue') {
        if (t.Completed) return false;
        const d = parseDeadline(t.DeadlineIso);
        if (!d || d.getTime() >= Date.now()) return false;
      }
      if (query) {
        const hay = `${t.Title || ''} ${t.Notes || ''} ${t.AiReason || ''}`.toLowerCase();
        if (!hay.includes(query)) return false;
      }
      return true;
    });

    const activePart = sortTasksByPriority(filtered.filter((t) => !t.Completed));
    const donePart = filtered.filter((t) => t.Completed);
    const ordered = [...activePart, ...donePart];

    if (ordered.length === 0) {
      const empty = document.createElement('div');
      empty.className = 'ws-empty';
      empty.textContent = '当前筛选条件下没有日程。';
      listEl.appendChild(empty);
      return;
    }
    ordered.forEach((t) => listEl.appendChild(createTaskCard(t, { showQuadrantTag: true })));
  }

  function renderTimetable() {
    const tt = state.data.Timetable;
    const totalWeeks = Math.max(1, Number(tt.TotalWeeks || 20));
    if (state.selectedWeek < 1) state.selectedWeek = 1;
    if (state.selectedWeek > totalWeeks) state.selectedWeek = totalWeeks;

    const currentWeek = computeCurrentWeek(tt);
    $('ttWeekLabel').textContent = `第 ${state.selectedWeek} 周` + (state.selectedWeek === currentWeek ? '（本周）' : '');
    $('ttSemesterMeta').textContent = `${tt.SemesterName || '当前学期'} · 开学周一 ${tt.SemesterStartMondayIso || ''}`;

    const showWeekends = Boolean(tt.ShowWeekends) ||
      (tt.Courses || []).some((c) => Number(c.DayOfWeek) >= 6);
    const days = showWeekends ? 7 : 5;
    const maxSec = Math.max(
      tt.SectionsPerDay > 0 ? tt.SectionsPerDay : 12,
      ...(tt.Courses || []).map((c) => Number(c.EndSection || 0))
    );

    const grid = $('wsTimetableGrid');
    grid.textContent = '';
    grid.style.gridTemplateColumns = `72px repeat(${days}, minmax(110px, 1fr))`;

    const corner = document.createElement('div');
    corner.className = 'ws-tt-head';
    corner.textContent = '节次';
    grid.appendChild(corner);

    const dayNames = ['周一', '周二', '周三', '周四', '周五', '周六', '周日'];
    const jsDay = new Date().getDay();
    const todayDow = jsDay === 0 ? 7 : jsDay;

    for (let d = 1; d <= days; d++) {
      const h = document.createElement('div');
      h.className = 'ws-tt-head' + (state.selectedWeek === currentWeek && d === todayDow ? ' is-today' : '');
      h.textContent = dayNames[d - 1];
      grid.appendChild(h);
    }

    const secMap = new Map();
    (tt.SectionTimes || []).forEach((s) => secMap.set(Number(s.Section), s));

    for (let s = 1; s <= maxSec; s++) {
      const slot = secMap.get(s);
      const secCell = document.createElement('div');
      secCell.className = 'ws-tt-sec';
      secCell.style.gridColumn = '1';
      secCell.style.gridRow = String(s + 1);
      const numEl = document.createElement('strong');
      numEl.textContent = String(s);
      secCell.appendChild(numEl);
      if (slot && slot.StartTime) {
        const tm = document.createElement('span');
        tm.textContent = slot.StartTime;
        secCell.appendChild(tm);
      }
      grid.appendChild(secCell);

      for (let d = 1; d <= days; d++) {
        const emptyCell = document.createElement('div');
        emptyCell.className = 'ws-tt-cell-empty';
        emptyCell.style.gridColumn = String(d + 1);
        emptyCell.style.gridRow = String(s + 1);
        grid.appendChild(emptyCell);
      }
    }

    (tt.Courses || []).forEach((course) => {
      const dow = Number(course.DayOfWeek || 1);
      if (dow < 1 || dow > days) return;
      if (!courseOccursInWeek(course, state.selectedWeek)) return;
      const startSec = Math.max(1, Number(course.StartSection || 1));
      const endSec = Math.max(startSec, Math.min(maxSec, Number(course.EndSection || startSec)));

      const block = document.createElement('div');
      block.className = 'ws-tt-course';
      block.style.gridColumn = String(dow + 1);
      block.style.gridRow = `${startSec + 1} / ${endSec + 2}`;
      block.style.backgroundColor = course.ColorHex || '#C96442';

      const nameEl = document.createElement('strong');
      nameEl.textContent = course.Name || '未命名课程';
      block.appendChild(nameEl);

      if (course.Location) {
        const loc = document.createElement('span');
        loc.textContent = `@ ${course.Location}`;
        block.appendChild(loc);
      }
      if (course.Teacher) {
        const tea = document.createElement('span');
        tea.textContent = course.Teacher;
        block.appendChild(tea);
      }

      block.addEventListener('click', () => openCourseDialog(course, block));
      grid.appendChild(block);
    });
  }

  function computeWeekForDate(timetable, targetDate) {
    if (!timetable || !timetable.SemesterStartMondayIso) return 1;
    const start = new Date(`${timetable.SemesterStartMondayIso}T00:00:00`);
    if (Number.isNaN(start.getTime())) return 1;
    const dayStart = new Date(targetDate.getFullYear(), targetDate.getMonth(), targetDate.getDate());
    const diffDays = Math.floor((dayStart - start) / 86400000);
    const week = Math.floor(diffDays / 7) + 1;
    return Math.max(1, Math.min(timetable.TotalWeeks || 20, week));
  }

  function renderNotes() {
    const grid = $('wsNotesGrid');
    grid.textContent = '';
    const notes = state.data ? state.data.StickyNotes : [];
    if (notes.length === 0) {
      const empty = document.createElement('div');
      empty.className = 'ws-empty';
      empty.textContent = '暂无云端便签';
      grid.appendChild(empty);
      return;
    }

    const filterLabels = {
      all: '全部未完成',
      timetable: '今日课表',
      q1: 'Q1 重要且紧急',
      q2: 'Q2 重要不紧急',
      q3: 'Q3 紧急不重要',
      q4: 'Q4 不重要不紧急',
      custom: '独立便签',
    };

    const editSvgMarkup = '<svg class="dm-ico dm-ico-sm" width="14" height="14" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="M12 20h9"/><path d="M16.5 3.5a2.12 2.12 0 1 1 3 3L7 19l-4 1 1-4 12.5-12.5z"/></svg>';

    notes.forEach((note) => {
      const card = document.createElement('article');
      card.className = 'ws-note-card';

      const head = document.createElement('div');
      head.className = 'ws-note-card-head';

      const titleRow = document.createElement('div');
      titleRow.className = 'ws-note-title-row';
      const title = document.createElement('strong');
      title.textContent = note.Title || '桌面便签';
      const modeTag = document.createElement('span');
      modeTag.className = 'ws-tag';
      modeTag.textContent = filterLabels[note.FilterMode] || '独立便签';
      titleRow.appendChild(title);
      titleRow.appendChild(modeTag);

      const editBtn = document.createElement('button');
      editBtn.type = 'button';
      editBtn.className = 'btn btn-ghost btn-xs ws-icon-btn';
      editBtn.setAttribute('aria-label', `编辑便签 ${note.Title || ''}`);
      editBtn.innerHTML = editSvgMarkup;
      editBtn.addEventListener('click', () => openNoteDialog(note, card));
      head.appendChild(titleRow);
      head.appendChild(editBtn);
      card.appendChild(head);

      const cleanContent = String(note.Content || '').trim();
      if (cleanContent) {
        const body = document.createElement('div');
        body.className = 'ws-note-content';
        body.textContent = note.Content;
        card.appendChild(body);
      }

      if (note.FilterMode === 'timetable') {
        const dayOffset = state.noteDayOffsets[note.Id] === 1 ? 1 : 0;
        const targetDate = new Date();
        targetDate.setDate(targetDate.getDate() + dayOffset);
        const tt = state.data?.Timetable || {};
        const weekNum = computeWeekForDate(tt, targetDate);
        const jsDow = targetDate.getDay();
        const isoDow = jsDow === 0 ? 7 : jsDow;
        const dayNames = ['周一', '周二', '周三', '周四', '周五', '周六', '周日'];
        const mmdd = `${String(targetDate.getMonth() + 1).padStart(2, '0')}/${String(targetDate.getDate()).padStart(2, '0')}`;

        const ttBar = document.createElement('div');
        ttBar.className = 'ws-note-tt-bar';
        const ttLabel = document.createElement('span');
        ttLabel.textContent = `第${weekNum}周 · ${dayNames[isoDow - 1]} (${mmdd})`;
        const sw = document.createElement('div');
        sw.className = 'ws-note-tt-switch';

        ['今', '明'].forEach((lbl, offsetVal) => {
          const b = document.createElement('button');
          b.type = 'button';
          b.className = 'btn btn-xs ' + (dayOffset === offsetVal ? 'btn-primary' : 'btn-secondary');
          b.textContent = lbl;
          b.addEventListener('click', () => {
            state.noteDayOffsets[note.Id] = offsetVal;
            renderNotes();
          });
          sw.appendChild(b);
        });
        ttBar.appendChild(ttLabel);
        ttBar.appendChild(sw);
        card.appendChild(ttBar);

        const secMap = new Map();
        (tt.SectionTimes || []).forEach((s) => secMap.set(Number(s.Section), s));
        const courses = (tt.Courses || [])
          .filter((c) => Number(c.DayOfWeek) === isoDow && courseOccursInWeek(c, weekNum))
          .sort((a, b) => Number(a.StartSection || 0) - Number(b.StartSection || 0));

        const list = document.createElement('div');
        list.className = 'ws-note-list';
        if ((tt.Courses || []).length === 0) {
          const empty = document.createElement('div');
          empty.className = 'ws-muted-sm';
          empty.textContent = '暂无排课';
          list.appendChild(empty);
        } else if (courses.length === 0) {
          const empty = document.createElement('div');
          empty.className = 'ws-muted-sm';
          empty.textContent = dayOffset === 0 ? '今日无课' : '明日无课';
          list.appendChild(empty);
        } else {
          courses.forEach((c) => {
            const row = document.createElement('div');
            row.className = 'ws-note-course-row';
            const stripe = document.createElement('span');
            stripe.className = 'ws-note-course-stripe';
            stripe.style.backgroundColor = c.ColorHex || '#C96442';
            const cBody = document.createElement('div');
            cBody.className = 'ws-note-course-body';
            const cName = document.createElement('strong');
            cName.textContent = c.Name || '未命名课程';
            const sSlot = secMap.get(Number(c.StartSection || 1));
            const eSlot = secMap.get(Number(c.EndSection || c.StartSection || 1));
            const timeText = sSlot && eSlot && sSlot.StartTime && eSlot.EndTime
              ? `${sSlot.StartTime}-${eSlot.EndTime}`
              : `第${c.StartSection}-${c.EndSection}节`;
            const cMeta = document.createElement('small');
            cMeta.textContent = c.Location ? `${timeText} · ${c.Location}` : timeText;
            cBody.appendChild(cName);
            cBody.appendChild(cMeta);
            row.appendChild(stripe);
            row.appendChild(cBody);
            list.appendChild(row);
          });
        }
        card.appendChild(list);
      } else {
        const allTasks = state.data?.Tasks || [];
        let filtered = [];
        if (note.FilterMode === 'all') {
          filtered = allTasks.filter((t) => !t.Completed);
        } else if (/^q[1-4]$/.test(note.FilterMode || '')) {
          const qn = Number(note.FilterMode.slice(1));
          filtered = allTasks.filter((t) => !t.Completed && Number(t.Quadrant) === qn);
        } else {
          filtered = allTasks.filter((t) => t.NoteId === note.Id);
        }

        const list = document.createElement('div');
        list.className = 'ws-note-list';
        if (filtered.length === 0 && !cleanContent) {
          const empty = document.createElement('div');
          empty.className = 'ws-muted-sm';
          empty.textContent = '暂无事项';
          list.appendChild(empty);
        } else {
          filtered.slice(0, 12).forEach((task) => {
            const row = document.createElement('div');
            row.className = 'ws-note-task-row' + (task.Completed ? ' is-done' : '');
            const cb = document.createElement('input');
            cb.type = 'checkbox';
            cb.className = 'ws-task-check';
            cb.checked = Boolean(task.Completed);
            cb.setAttribute('aria-label', `标记完成 ${task.Title}`);
            cb.addEventListener('change', async () => {
              task.Completed = cb.checked;
              task.CompletedAtIso = cb.checked ? nowIsoLocal() : '';
              await pushMergeToCloud(cb.checked ? '已标记完成' : '已恢复待办');
            });
            const lbl = document.createElement('span');
            lbl.textContent = task.Title || '(无标题)';
            row.appendChild(cb);
            row.appendChild(lbl);
            list.appendChild(row);
          });
        }
        card.appendChild(list);

        const qaForm = document.createElement('form');
        qaForm.className = 'ws-note-quick-add';
        const qaInput = document.createElement('input');
        qaInput.type = 'text';
        qaInput.maxLength = 120;
        qaInput.placeholder = '快速添加待办…';
        qaInput.setAttribute('aria-label', '便签内快速添加待办');
        const qaBtn = document.createElement('button');
        qaBtn.type = 'submit';
        qaBtn.className = 'btn btn-secondary btn-xs';
        qaBtn.textContent = '添加';
        qaForm.appendChild(qaInput);
        qaForm.appendChild(qaBtn);
        qaForm.addEventListener('submit', async (ev) => {
          ev.preventDefault();
          const titleText = qaInput.value.trim();
          if (!titleText || !state.data) return;
          const qVal = /^q[1-4]$/.test(note.FilterMode || '') ? Number(note.FilterMode.slice(1)) : 0;
          state.data.Tasks.unshift({
            Id: uuid(),
            Title: titleText,
            Notes: '',
            DeadlineIso: '',
            RemindAtIso: '',
            Reminded: false,
            Quadrant: qVal,
            AiScore: 0,
            AiReason: '',
            Completed: false,
            CompletedAtIso: '',
            CreatedAtIso: nowIsoLocal(),
            NoteId: note.FilterMode === 'custom' ? note.Id : '',
            AttachmentFiles: [],
          });
          qaInput.value = '';
          await pushMergeToCloud('已添加待办');
        });
        card.appendChild(qaForm);
      }

      grid.appendChild(card);
    });
  }

  function renderAccountView() {
    if (!$('tab-account')) return;
    const u = state.user || {};
    const displayName = u.nickname || u.email || 'DesktopMemo 用户';
    if ($('wsAccAvatar')) {
      $('wsAccAvatar').textContent = (displayName.trim().charAt(0) || 'D').toUpperCase();
    }
    if ($('wsAccDisplayName')) $('wsAccDisplayName').textContent = displayName;
    if ($('wsAccEmail')) $('wsAccEmail').textContent = u.email || '';

    const tasks = state.data?.Tasks || [];
    const activeTasks = tasks.filter((t) => !t.Completed).length;
    const notesCount = (state.data?.StickyNotes || []).length;
    const coursesCount = (state.data?.Timetable?.Courses || []).length;
    if ($('wsAccTaskCount')) $('wsAccTaskCount').textContent = `${activeTasks} / ${tasks.length}`;
    if ($('wsAccNoteCount')) $('wsAccNoteCount').textContent = String(notesCount);
    if ($('wsAccCourseCount')) $('wsAccCourseCount').textContent = String(coursesCount);

    const cfg = state.aiConfig || {};
    const presetSel = $('wsAccAiPreset');
    if (presetSel) {
      const rawPreset = cfg.AiProviderPreset || 'deepseek_flash';
      const normalized = rawPreset === 'deepseek_flash' ? 'deepseek' : rawPreset;
      presetSel.value = presetSel.querySelector(`option[value="${normalized}"]`) ? normalized : 'custom';
    }
    if ($('wsAccAiModel')) $('wsAccAiModel').value = cfg.AiModel || 'deepseek-chat';
    if ($('wsAccAiBaseUrl')) $('wsAccAiBaseUrl').value = cfg.AiBaseUrl || 'https://api.deepseek.com';
    if ($('wsAccAiKeyHint')) {
      $('wsAccAiKeyHint').textContent = state.hasApiKey
        ? `云端已安全加密保存 API Key（${state.maskedApiKey || '已配置'}），留空表示保持原 Key 不变。`
        : '尚未设置云端 AI API Key，保存后多端可共用 AI 排序与截图提取。';
    }
    if ($('wsAccMisUrl')) $('wsAccMisUrl').value = cfg.MisUrl || '';
    if ($('wsAccMisEnabled')) $('wsAccMisEnabled').checked = cfg.MisEnabled !== false;

    const wx = state.wechatBinding;
    if ($('wsAccWxBox')) {
      $('wsAccWxBox').classList.toggle('hidden', !(state.wechatEnabled || (wx && wx.bound)));
    }
    if ($('wsAccWxStatus') && $('wsAccWxUnbindBtn')) {
      if (wx && wx.bound) {
        $('wsAccWxStatus').textContent = `已绑定微信账号：${wx.nickname || '已授权微信用户'}`;
        $('wsAccWxUnbindBtn').classList.remove('hidden');
      } else {
        $('wsAccWxStatus').textContent = '当前尚未绑定微信账号（支持在登录弹窗或桌面端扫码绑定）。';
        $('wsAccWxUnbindBtn').classList.add('hidden');
      }
    }
  }

  function renderAll() {
    if (!state.data) return;
    renderQuadrants();
    renderSchedule();
    renderTimetable();
    renderNotes();
    window.DesktopMemoParcels?.render();
    renderAccountView();
  }

  /* 弹窗打开与提交 */
  function renderPendingAttachChips() {
    const list = $('taskAttachList');
    list.textContent = '';
    state.pendingAttachments.forEach((fname, idx) => {
      const chip = document.createElement('div');
      chip.className = 'ws-attach-chip';
      const link = document.createElement('span');
      link.textContent = fname;
      const rm = document.createElement('button');
      rm.type = 'button';
      rm.className = 'btn btn-ghost btn-xs';
      rm.textContent = '×';
      rm.addEventListener('click', () => {
        state.pendingAttachments.splice(idx, 1);
        renderPendingAttachChips();
      });
      chip.appendChild(link);
      chip.appendChild(rm);
      list.appendChild(chip);
    });
  }

  function openTaskDialog(task = null, sourceEl = null) {
    $('taskDialogTitle').textContent = task ? '编辑日程' : '新建日程';
    $('taskEditId').value = task ? task.Id : '';
    $('taskTitleInput').value = task ? task.Title || '' : '';
    $('taskQuadrantInput').value = String(task && task.Quadrant >= 1 && task.Quadrant <= 4 ? task.Quadrant : 2);
    $('taskDeadlineInput').value = task ? deadlineInputValue(task.DeadlineIso) : '';
    $('taskNotesInput').value = task ? task.Notes || '' : '';
    state.pendingAttachments = task && Array.isArray(task.AttachmentFiles) ? [...task.AttachmentFiles] : [];
    renderPendingAttachChips();
    openDialogFromElement($('taskDialog'), sourceEl);
  }

  const COURSE_COLOR_PRESETS = [
    '#C96442',
    '#D95F59',
    '#D48A29',
    '#3D8B5E',
    '#2B8A88',
    '#3B73B9',
    '#5E60B8',
    '#8E5596',
    '#B85A84',
    '#647082',
  ];

  function normalizeHexColor(raw, fallback = '#C96442') {
    const val = String(raw || '').trim();
    if (/^#[0-9a-fA-F]{6}$/.test(val)) return val.toUpperCase();
    return fallback;
  }

  function syncCourseColorConfirmed(hex) {
    const c = normalizeHexColor(hex);
    if ($('courseColorInput')) $('courseColorInput').value = c;
    if ($('courseColorSwatch')) $('courseColorSwatch').style.backgroundColor = c;
    if ($('courseColorHexLbl')) $('courseColorHexLbl').textContent = c;
  }

  function syncCourseColorDraft(hex) {
    const c = normalizeHexColor(hex);
    if ($('courseColorDraftInput')) $('courseColorDraftInput').value = c.toLowerCase();
    if ($('courseColorHexInput')) $('courseColorHexInput').value = c;
    const grid = $('courseColorPresets');
    if (grid) {
      grid.querySelectorAll('.ws-color-chip').forEach((chip) => {
        const active = chip.dataset.color === c;
        chip.classList.toggle('active', active);
        chip.setAttribute('aria-checked', String(active));
      });
    }
  }

  function openCourseDialog(course = null, sourceEl = null) {
    const color = normalizeHexColor(course?.ColorHex);
    $('courseDialogTitle').textContent = course ? '编辑课程' : '添加课程';
    $('courseEditId').value = course ? course.Id : '';
    $('courseNameInput').value = course ? course.Name || '' : '';
    $('courseTeacherInput').value = course ? course.Teacher || '' : '';
    $('courseLocationInput').value = course ? course.Location || '' : '';
    $('courseDayInput').value = String(course?.DayOfWeek || 1);
    $('courseWeekTypeInput').value = course?.WeekType || 'all';
    $('courseStartSecInput').value = String(course?.StartSection || 1);
    $('courseEndSecInput').value = String(course?.EndSection || 2);
    $('courseStartWeekInput').value = String(course?.StartWeek || 1);
    $('courseEndWeekInput').value = String(course?.EndWeek || 16);
    syncCourseColorConfirmed(color);
    syncCourseColorDraft(color);
    if ($('courseColorPanel')) $('courseColorPanel').classList.add('hidden');
    $('courseDeleteBtn').classList.toggle('hidden', !course);
    openDialogFromElement($('courseDialog'), sourceEl);
  }

  function openNoteDialog(note = null, sourceEl = null) {
    $('noteDialogTitle').textContent = note ? '编辑便签' : '新建便签';
    $('noteEditId').value = note ? note.Id : '';
    $('noteTitleInput').value = note ? note.Title || '' : '桌面便签';
    $('noteFilterInput').value = note?.FilterMode || 'all';
    if ($('noteShowScratchInput')) {
      $('noteShowScratchInput').checked = note ? note.ShowScratchpad !== false : true;
    }
    $('noteContentInput').value = note ? note.Content || '' : '';
    $('noteDeleteBtn').classList.toggle('hidden', !note);
    openDialogFromElement($('noteDialog'), sourceEl);
  }

  function openAiConfigDialog() {
    const cfg = state.aiConfig || {};
    const presetVal = cfg.AiProviderPreset || 'deepseek_flash';
    $('aiPresetSelect').value = $('aiPresetSelect').querySelector(`option[value="${presetVal}"]`)
      ? presetVal
      : 'deepseek';
    $('aiBaseUrlInput').value = cfg.AiBaseUrl || 'https://api.deepseek.com';
    $('aiModelInput').value = cfg.AiModel || 'deepseek-chat';
    $('aiApiKeyInput').value = '';
    $('aiKeyStateHint').textContent = state.hasApiKey
      ? `云端已安全加密保存 API Key（${state.maskedApiKey || '已配置'}），留空表示继续使用原 Key。`
      : '尚未保存 API Key，请输入后保存即可开启云端 AI 功能。';
    $('aiConfigTestResult').classList.add('hidden');
    $('aiConfigDialog').showModal();
  }

  /* 图片压缩（<=1600px JPEG 0.85） */
  function compressImageToDataUrl(file) {
    return new Promise((resolve, reject) => {
      const url = URL.createObjectURL(file);
      const img = new Image();
      img.onload = () => {
        try {
          const maxDim = 1600;
          let { width, height } = img;
          if (width > maxDim || height > maxDim) {
            const ratio = Math.min(maxDim / width, maxDim / height);
            width = Math.max(1, Math.round(width * ratio));
            height = Math.max(1, Math.round(height * ratio));
          }
          const canvas = document.createElement('canvas');
          canvas.width = width;
          canvas.height = height;
          const ctx = canvas.getContext('2d');
          ctx.drawImage(img, 0, 0, width, height);
          const dataUrl = canvas.toDataURL('image/jpeg', 0.85);
          URL.revokeObjectURL(url);
          resolve(dataUrl);
        } catch (err) {
          URL.revokeObjectURL(url);
          reject(err);
        }
      };
      img.onerror = () => {
        URL.revokeObjectURL(url);
        reject(new Error('图片读取失败'));
      };
      img.src = url;
    });
  }

  async function uploadCompressedAttachment(file) {
    const dataUrl = await compressImageToDataUrl(file);
    const base64 = dataUrl.split(',')[1] || '';
    const safeName = `${Date.now()}_${(file.name || 'image.jpg').replace(/[^a-zA-Z0-9._-]/g, '_')}.jpg`;
    const resp = await apiJson('/api/sync/attachments', {
      method: 'POST',
      body: JSON.stringify({
        fileName: safeName,
        mimeType: 'image/jpeg',
        dataBase64: base64,
      }),
    });
    return resp.fileName;
  }

  /* Tab 切换 */
  function switchTab(tab) {
    if (!TAB_TITLES[tab]) return;
    if (tab === 'schedule') {
      tab = 'quadrants';
      setTasksViewMode('list');
    }
    state.activeTab = tab;
    $('wsPageTitle').textContent = TAB_TITLES[tab];
    document.querySelectorAll('.ws-view').forEach((v) => {
      v.classList.toggle('hidden', v.id !== `tab-${tab}`);
      v.classList.toggle('active', v.id === `tab-${tab}`);
    });
    document.querySelectorAll('.ws-nav-item, .ws-mob-tab, [data-drawer-tab]').forEach((btn) => {
      const t = btn.dataset.tab || btn.dataset.drawerTab;
      const isCur = t === tab;
      btn.classList.toggle('active', isCur);
      if (btn.hasAttribute('aria-selected')) {
        btn.setAttribute('aria-selected', isCur ? 'true' : 'false');
      }
    });
    if (tab === 'quadrants') {
      requestAnimationFrame(() => {
        for (let q = 1; q <= 4; q++) updateQuadrantOverflowHint(q);
      });
    }
  }

  function stopWsWxPoll() {
    if (state.wxPollTimer) {
      clearTimeout(state.wxPollTimer);
      state.wxPollTimer = 0;
    }
  }

  function switchWsAuthTab(tab) {
    state.authTab = tab === 'wechat' ? 'wechat' : 'email';
    document.querySelectorAll('[data-ws-auth-tab]').forEach((btn) => {
      const active = btn.dataset.wsAuthTab === state.authTab;
      btn.setAttribute('aria-selected', String(active));
      btn.classList.toggle('active', active);
    });
    const loginForm = $('wsLoginForm');
    const wxPanel = $('wsWechatPanel');
    if (loginForm) {
      if (state.authTab === 'email') loginForm.removeAttribute('hidden');
      else loginForm.setAttribute('hidden', '');
    }
    if (wxPanel) {
      if (state.authTab === 'wechat') wxPanel.removeAttribute('hidden');
      else wxPanel.setAttribute('hidden', '');
    }
    if (state.authTab === 'wechat') {
      startWsWeChatQr();
    } else {
      stopWsWxPoll();
    }
  }

  async function startWsWeChatQr() {
    stopWsWxPoll();
    state.wxTicket = '';
    state.wxStatus = '';
    const img = $('wsWxQrImg');
    const ph = $('wsWxQrPlaceholder');
    const bindBox = $('wsWxBindBox');
    const statusEl = $('wsWxQrStatus');
    if (bindBox) bindBox.classList.add('hidden');
    if (img) img.classList.add('hidden');
    if (ph) {
      ph.textContent = '正在生成小程序码...';
      ph.classList.remove('hidden');
    }
    if (statusEl) statusEl.textContent = '正在加载微信小程序登录码...';

    try {
      const resp = await apiJson('/api/auth/wechat/qr/create', {
        method: 'POST',
        body: JSON.stringify({ purpose: 'login', clientType: 'workspace' }),
      });
      if (state.authTab !== 'wechat') return;
      state.wxTicket = resp.ticket || '';
      if (img && resp.qrImageDataUrl) {
        img.src = resp.qrImageDataUrl;
        img.classList.remove('hidden');
      }
      if (ph) ph.classList.add('hidden');
      if (statusEl) statusEl.textContent = '请使用微信扫描上方小程序码登录';
      scheduleWsWxPoll();
    } catch (e) {
      if (ph) {
        ph.textContent = '暂不可用';
        ph.classList.remove('hidden');
      }
      if (statusEl) statusEl.textContent = e.message || '获取二维码失败';
    }
  }

  function scheduleWsWxPoll(delayMs = 2000) {
    stopWsWxPoll();
    if (!state.wxTicket || state.authTab !== 'wechat' || state.user) return;
    if (document.visibilityState === 'hidden') return;
    state.wxPollTimer = setTimeout(pollWsWxOnce, delayMs);
  }

  async function pollWsWxOnce() {
    state.wxPollTimer = 0;
    if (!state.wxTicket || state.authTab !== 'wechat' || state.user) return;
    const statusEl = $('wsWxQrStatus');
    try {
      const resp = await apiJson(`/api/auth/wechat/qr/poll?ticket=${encodeURIComponent(state.wxTicket)}`, {
        method: 'GET',
      });
      state.wxStatus = resp.status || '';
      if (resp.status === 'pending') {
        scheduleWsWxPoll(2000);
        return;
      }
      if (resp.status === 'scanned') {
        if (statusEl) statusEl.textContent = '已扫码，请在手机微信上点击确认';
        scheduleWsWxPoll(1500);
        return;
      }
      if (resp.status === 'needs_bind') {
        if (statusEl) statusEl.textContent = '扫码成功，请绑定已有邮箱账号或直接新建账号';
        if ($('wsWxBindBox')) $('wsWxBindBox').classList.remove('hidden');
        return;
      }
      if (resp.status === 'confirmed' && resp.user) {
        stopWsWxPoll();
        showAuthenticatedUi(resp.user);
        await pullAllCloudState(false);
        return;
      }
      if (resp.status === 'expired' || resp.status === 'consumed') {
        stopWsWxPoll();
        if (statusEl) statusEl.textContent = '二维码已失效，请点击刷新重试';
        return;
      }
      scheduleWsWxPoll(2200);
    } catch {
      scheduleWsWxPoll(3000);
    }
  }

  function dismissBootMask() {
    const mask = $('wsBootMask');
    if (!mask || mask.classList.contains('hidden')) return;
    if (window.matchMedia && window.matchMedia('(prefers-reduced-motion: reduce)').matches) {
      mask.classList.add('hidden');
      return;
    }
    mask.classList.add('is-leaving');
    const finish = () => mask.classList.add('hidden');
    if (mask.getAnimations && mask.getAnimations().length > 0) {
      mask.addEventListener('transitionend', finish, { once: true });
      setTimeout(finish, 420);
    } else {
      finish();
    }
  }

  function showAuthenticatedUi(user) {
    stopWsWxPoll();
    state.user = user;
    dismissBootMask();
    if ($('wsGuestView')) $('wsGuestView').classList.add('hidden');
    closeTopLayer($('wsAuthDialog'));
    closeTopLayer($('wsMobileMenuDialog'));
    $('wsApp').classList.remove('hidden');
    $('wsUserName').textContent = user.nickname || user.email;
    $('wsUserEmail').textContent = user.email;
    $('wsAdminLink').classList.toggle('hidden', !user.isAdmin);
    if ($('wsMobAvatar')) {
      $('wsMobAvatar').textContent = String(user.nickname || user.email || 'U').trim().charAt(0).toUpperCase() || 'U';
    }
    if ($('wsMobUserName')) $('wsMobUserName').textContent = user.nickname || user.email;
    if ($('wsMobUserEmail')) $('wsMobUserEmail').textContent = user.email;
    if ($('wsMobAdminLink')) $('wsMobAdminLink').classList.toggle('hidden', !user.isAdmin);
    startAutoBackgroundSync();
  }

  function showUnauthenticatedUi() {
    state.user = null;
    dismissBootMask();
    $('wsApp').classList.add('hidden');
    closeTopLayer($('wsMobileMenuDialog'));
    closeTopLayer($('wsAuthDialog'));
    if ($('wsGuestView')) $('wsGuestView').classList.remove('hidden');
    switchWsAuthTab('email');
  }

  function renderExtractCandidates() {
    const wrap = $('aiExtractCandidates');
    wrap.textContent = '';
    const items = state.extractCandidates || [];
    $('aiImportAllBtn').classList.toggle('hidden', items.length === 0);

    items.forEach((item, idx) => {
      const card = document.createElement('div');
      card.className = 'ws-task-card';
      const body = document.createElement('div');
      body.className = 'ws-task-body';
      const t = document.createElement('div');
      t.className = 'ws-task-title';
      t.textContent = item.title;
      body.appendChild(t);
      if (item.notes) {
        const n = document.createElement('div');
        n.className = 'ws-task-notes';
        n.textContent = item.notes;
        body.appendChild(n);
      }
      const meta = document.createElement('div');
      meta.className = 'ws-task-meta';
      const qEl = document.createElement('span');
      qEl.className = 'ws-tag';
      qEl.textContent = `Q${item.quadrant || 2}`;
      meta.appendChild(qEl);
      if (item.deadlineIso) {
        const dEl = document.createElement('span');
        dEl.className = 'ws-tag soon';
        dEl.textContent = item.deadlineIso;
        meta.appendChild(dEl);
      }
      if (item.aiReason) {
        const rEl = document.createElement('span');
        rEl.className = 'ws-tag ai';
        rEl.textContent = item.aiReason;
        meta.appendChild(rEl);
      }
      body.appendChild(meta);

      const addBtn = document.createElement('button');
      addBtn.type = 'button';
      addBtn.className = 'btn btn-secondary btn-xs';
      addBtn.textContent = '加入日程';
      addBtn.addEventListener('click', async () => {
        state.data.Tasks.unshift({
          Id: uuid(),
          Title: item.title,
          Notes: item.notes || '',
          DeadlineIso: item.deadlineIso || '',
          RemindAtIso: '',
          Reminded: false,
          Quadrant: item.quadrant || 2,
          AiScore: 75,
          AiReason: item.aiReason || 'AI 提取',
          Completed: false,
          CompletedAtIso: '',
          CreatedAtIso: nowIsoLocal(),
          NoteId: '',
          AttachmentFiles: [],
        });
        state.extractCandidates.splice(idx, 1);
        renderExtractCandidates();
        await pushMergeToCloud('已加入日程并同步云端');
      });

      card.appendChild(body);
      card.appendChild(addBtn);
      wrap.appendChild(card);
    });
  }

  function bindEvents() {
    document.querySelectorAll('[data-tab]').forEach((btn) => {
      btn.addEventListener('click', () => switchTab(btn.dataset.tab));
    });

    document.querySelectorAll('[data-drawer-tab]').forEach((btn) => {
      btn.addEventListener('click', async () => {
        await closeTopLayer($('wsMobileMenuDialog'));
        switchTab(btn.dataset.drawerTab);
      });
    });

    document.querySelectorAll('[data-tasks-view]').forEach((btn) => {
      btn.addEventListener('click', () => setTasksViewMode(btn.dataset.tasksView));
    });

    for (let q = 1; q <= 4; q++) {
      const listEl = $(`qList${q}`);
      const hintEl = $(`qMore${q}`);
      if (listEl) {
        listEl.addEventListener('scroll', () => updateQuadrantOverflowHint(q), { passive: true });
      }
      if (hintEl && listEl) {
        hintEl.addEventListener('click', () => {
          listEl.scrollBy({ top: Math.max(160, listEl.clientHeight * 0.72), behavior: 'smooth' });
        });
      }
    }
    window.addEventListener('resize', () => {
      for (let q = 1; q <= 4; q++) updateQuadrantOverflowHint(q);
    }, { passive: true });

    if ($('wsQuickAddAiBtn')) {
      $('wsQuickAddAiBtn').addEventListener('click', () => {
        const txt = $('wsQuickAddInput')?.value.trim() || '';
        const dlg = $('wsQuickAiDialog');
        if (!dlg) return;
        if ($('wsQuickAiText') && txt) {
          $('wsQuickAiText').value = txt;
        }
        if (!dlg.open) dlg.showModal();
        if (txt && state.hasApiKey && $('wsQuickAiRunBtn')) {
          $('wsQuickAiRunBtn').click();
        } else if (txt && !state.hasApiKey) {
          showToast('请先配置云端 AI API Key，或直接点「+ 速记」添加', 'err');
        }
      });
    }

    document.querySelectorAll('[data-ws-auth-tab]').forEach((btn) => {
      btn.addEventListener('click', () => switchWsAuthTab(btn.dataset.wsAuthTab));
    });
    document.addEventListener('visibilitychange', () => {
      const authDlg = $('wsAuthDialog');
      if (document.visibilityState === 'hidden') {
        stopWsWxPoll();
      } else if (!state.user && authDlg && authDlg.open && state.authTab === 'wechat' && state.wxTicket && (state.wxStatus === 'pending' || state.wxStatus === 'scanned' || !state.wxStatus)) {
        scheduleWsWxPoll(400);
      }
    });
    if ($('wsOpenLoginModalBtn')) {
      $('wsOpenLoginModalBtn').addEventListener('click', () => {
        const authDlg = $('wsAuthDialog');
        if (authDlg && !authDlg.open) {
          switchWsAuthTab('email');
          authDlg.showModal();
        }
      });
    }
    if ($('wsMobileMenuBtn')) {
      $('wsMobileMenuBtn').addEventListener('click', () => {
        const mobDlg = $('wsMobileMenuDialog');
        if (mobDlg && !mobDlg.open) mobDlg.showModal();
      });
    }
    if ($('wsMobAiSortBtn')) {
      $('wsMobAiSortBtn').addEventListener('click', async () => {
        await closeTopLayer($('wsMobileMenuDialog'));
        $('wsAiSortBtn').click();
      });
    }
    if ($('wsMobAiConfigBtn')) {
      $('wsMobAiConfigBtn').addEventListener('click', async () => {
        await closeTopLayer($('wsMobileMenuDialog'));
        openAiConfigDialog();
      });
    }
    if ($('wsSidebarUserBtn')) {
      $('wsSidebarUserBtn').addEventListener('click', () => switchTab('account'));
    }
    if ($('wsMobParcelsBtn')) {
      $('wsMobParcelsBtn').addEventListener('click', async () => {
        await closeTopLayer($('wsMobileMenuDialog'));
        switchTab('parcels');
      });
    }
    if ($('wsMobAccountBtn')) {
      $('wsMobAccountBtn').addEventListener('click', async () => {
        await closeTopLayer($('wsMobileMenuDialog'));
        switchTab('account');
      });
    }
    if ($('wsQuickAddForm')) {
      $('wsQuickAddForm').addEventListener('submit', async (ev) => {
        ev.preventDefault();
        if (!state.data) return;
        const input = $('wsQuickAddInput');
        const quadSel = $('wsQuickAddQuad');
        const title = (input?.value || '').trim();
        if (!title) return;
        const quadrant = Math.min(4, Math.max(1, Number(quadSel?.value || 2)));
        state.data.Tasks.unshift({
          Id: uuid(),
          Title: title,
          Notes: '',
          DeadlineIso: '',
          RemindAtIso: '',
          Reminded: false,
          Quadrant: quadrant,
          AiScore: 0,
          AiReason: '',
          Completed: false,
          CompletedAtIso: '',
          CreatedAtIso: nowIsoLocal(),
          NoteId: '',
          AttachmentFiles: [],
        });
        if (input) input.value = '';
        pushMergeToCloud(`已快速添加到 Q${quadrant}`);
      });
    }
    if ($('wsMobLogoutBtn')) {
      $('wsMobLogoutBtn').addEventListener('click', () => $('wsLogoutBtn').click());
    }
    if ($('wsWxRefreshBtn')) {
      $('wsWxRefreshBtn').addEventListener('click', () => startWsWeChatQr());
    }
    if ($('wsWxBindForm')) {
      $('wsWxBindForm').addEventListener('submit', async (ev) => {
        ev.preventDefault();
        try {
          const resp = await apiJson('/api/auth/wechat/complete-bind', {
            method: 'POST',
            body: JSON.stringify({
              ticket: state.wxTicket,
              mode: 'existing',
              email: $('wsWxBindEmail').value.trim(),
              password: $('wsWxBindPassword').value,
            }),
          });
          if (resp.user) {
            showAuthenticatedUi(resp.user);
            await pullAllCloudState(false);
          }
        } catch (e) {
          if ($('wsWxQrStatus')) $('wsWxQrStatus').textContent = e.message;
        }
      });
    }
    if ($('wsWxCreateBtn')) {
      $('wsWxCreateBtn').addEventListener('click', async () => {
        try {
          const resp = await apiJson('/api/auth/wechat/complete-bind', {
            method: 'POST',
            body: JSON.stringify({
              ticket: state.wxTicket,
              mode: 'create',
            }),
          });
          if (resp.user) {
            showAuthenticatedUi(resp.user);
            await pullAllCloudState(false);
          }
        } catch (e) {
          if ($('wsWxQrStatus')) $('wsWxQrStatus').textContent = e.message;
        }
      });
    }

    $('wsLoginForm').addEventListener('submit', async (ev) => {
      ev.preventDefault();
      const email = $('wsLoginEmail').value.trim();
      const password = $('wsLoginPassword').value;
      const msg = $('wsLoginMsg');
      msg.className = 'ws-status hidden';
      $('wsLoginSubmitBtn').disabled = true;
      try {
        const resp = await apiJson('/api/auth/login', {
          method: 'POST',
          body: JSON.stringify({ email, password }),
        });
        showAuthenticatedUi(resp.user);
        await pullAllCloudState(false);
      } catch (e) {
        msg.textContent = e.message;
        msg.className = 'ws-status err';
      } finally {
        $('wsLoginSubmitBtn').disabled = false;
      }
    });

    $('wsLogoutBtn').addEventListener('click', async () => {
      try {
        await apiJson('/api/auth/logout', { method: 'POST', body: '{}' });
      } catch {}
      showUnauthenticatedUi();
    });

    $('wsSyncBtn').addEventListener('click', () => pullAllCloudState(true));
    $('wsNewTaskBtn').addEventListener('click', () => {
      if (state.activeTab === 'parcels') {
        window.DesktopMemoParcels?.openCreateDialog();
      } else {
        openTaskDialog(null);
      }
    });
    $('wsNewNoteBtn').addEventListener('click', () => openNoteDialog(null));
    $('wsAiConfigBtn').addEventListener('click', () => openAiConfigDialog());

    $('wsUndoBtn').addEventListener('click', async () => {
      if (!state.undoSnapshot) return;
      const snap = state.undoSnapshot;
      state.undoSnapshot = null;
      if (state.undoTimer) {
        clearTimeout(state.undoTimer);
        state.undoTimer = null;
      }
      $('wsUndoBanner').classList.add('hidden');
      const revivedIds = computeUndoRevivedAndBump(snap);
      state.data = snap.data;
      state.deletedIds = snap.deletedIds;
      await pushMergeToCloud('已撤销刚才的操作', revivedIds);
    });

    /* AI 智能排序 */
    $('wsAiSortBtn').addEventListener('click', async () => {
      if (!state.hasApiKey) {
        showToast('请先配置云端 AI API Key', 'err');
        openAiConfigDialog();
        return;
      }
      const btn = $('wsAiSortBtn');
      const lbl = btn.querySelector('.ws-btn-lbl');
      btn.disabled = true;
      if (lbl) lbl.textContent = '排序中…';
      try {
        const active = state.data.Tasks.filter((t) => !t.Completed);
        const resp = await apiJson('/api/ai/sort', {
          method: 'POST',
          body: JSON.stringify({ tasks: active, nowIso: new Date().toISOString() }),
        });
        const map = new Map((resp.assignments || []).map((a) => [a.id, a]));
        state.data.Tasks.forEach((t) => {
          const hit = map.get(t.Id);
          if (hit) {
            t.Quadrant = hit.quadrant;
            t.AiScore = hit.aiScore;
            t.AiReason = hit.aiReason;
          }
        });
        await pushMergeToCloud(`已完成 ${map.size} 条待办的四象限排序`);
      } catch (e) {
        showToast(e.message, 'err');
      } finally {
        btn.disabled = false;
        if (lbl) lbl.textContent = 'AI 排序';
      }
    });

    /* 日程过滤与搜索 */
    $('scheduleFilterPills').addEventListener('click', (ev) => {
      const btn = ev.target.closest('[data-filter]');
      if (!btn) return;
      state.scheduleFilter = btn.dataset.filter;
      $('scheduleFilterPills').querySelectorAll('[data-filter]').forEach((p) => {
        p.classList.toggle('active', p === btn);
      });
      renderSchedule();
    });

    $('scheduleSearchInput').addEventListener('input', (ev) => {
      state.searchQuery = ev.target.value;
      renderSchedule();
    });

    /* 课表控制 */
    $('ttPrevWeekBtn').addEventListener('click', () => {
      state.selectedWeek = Math.max(1, state.selectedWeek - 1);
      renderTimetable();
    });
    $('ttNextWeekBtn').addEventListener('click', () => {
      const maxW = Number(state.data?.Timetable?.TotalWeeks || 20);
      state.selectedWeek = Math.min(maxW, state.selectedWeek + 1);
      renderTimetable();
    });
    $('ttCurrentWeekBtn').addEventListener('click', () => {
      state.selectedWeek = computeCurrentWeek(state.data?.Timetable);
      renderTimetable();
    });
    $('ttNewCourseBtn').addEventListener('click', () => openCourseDialog(null));
    $('ttSemesterBtn').addEventListener('click', () => {
      const tt = state.data.Timetable;
      $('semNameInput').value = tt.SemesterName || '';
      $('semStartMondayInput').value = tt.SemesterStartMondayIso || '';
      $('semTotalWeeksInput').value = String(tt.TotalWeeks || 20);
      $('semShowWeekendsInput').checked = Boolean(tt.ShowWeekends);
      $('semesterDialog').showModal();
    });

    /* 任务表单 */
    $('taskAttachFileInput').addEventListener('change', async (ev) => {
      const file = ev.target.files?.[0];
      ev.target.value = '';
      if (!file) return;
      try {
        showToast('正在上传图片附件…');
        const fname = await uploadCompressedAttachment(file);
        state.pendingAttachments.push(fname);
        renderPendingAttachChips();
        showToast('图片附件已上传', 'ok');
      } catch (e) {
        showToast(e.message, 'err');
      }
    });

    $('taskForm').addEventListener('submit', async (ev) => {
      ev.preventDefault();
      const id = $('taskEditId').value;
      const title = $('taskTitleInput').value.trim();
      if (!title) return;
      const payload = {
        Title: title,
        Notes: $('taskNotesInput').value.trim(),
        Quadrant: Number($('taskQuadrantInput').value || 2),
        DeadlineIso: fromDatetimeLocal($('taskDeadlineInput').value),
        AttachmentFiles: [...state.pendingAttachments],
        UpdatedAtIso: new Date().toISOString(),
      };
      if (id) {
        const hit = state.data.Tasks.find((t) => t.Id === id);
        if (hit) Object.assign(hit, payload);
      } else {
        state.data.Tasks.unshift({
          Id: uuid(),
          ...payload,
          RemindAtIso: '',
          Reminded: false,
          AiScore: 0,
          AiReason: '',
          Completed: false,
          CompletedAtIso: '',
          CreatedAtIso: nowIsoLocal(),
          NoteId: '',
        });
      }
      await closeTopLayer($('taskDialog'));
      await pushMergeToCloud(id ? '日程已更新' : '新日程已保存并同步');
    });

    /* 课程颜色选择（带确认按钮） */
    if ($('courseColorPresets')) {
      const presetGrid = $('courseColorPresets');
      presetGrid.textContent = '';
      COURSE_COLOR_PRESETS.forEach((hex) => {
        const chip = document.createElement('button');
        chip.type = 'button';
        chip.className = 'ws-color-chip';
        chip.dataset.color = hex;
        chip.style.backgroundColor = hex;
        chip.setAttribute('role', 'radio');
        chip.setAttribute('aria-checked', 'false');
        chip.setAttribute('aria-label', `选择颜色 ${hex}`);
        chip.addEventListener('click', () => syncCourseColorDraft(hex));
        presetGrid.appendChild(chip);
      });
    }
    if ($('courseColorEditBtn')) {
      $('courseColorEditBtn').addEventListener('click', () => {
        const panel = $('courseColorPanel');
        if (!panel) return;
        const opening = panel.classList.contains('hidden');
        panel.classList.toggle('hidden', !opening);
        if (opening) syncCourseColorDraft($('courseColorInput')?.value);
      });
    }
    if ($('courseColorDraftInput')) {
      const onDraft = (ev) => syncCourseColorDraft(ev.target.value);
      $('courseColorDraftInput').addEventListener('input', onDraft);
      $('courseColorDraftInput').addEventListener('change', onDraft);
    }
    if ($('courseColorHexInput')) {
      $('courseColorHexInput').addEventListener('input', (ev) => {
        const v = String(ev.target.value || '').trim();
        if (/^#[0-9a-fA-F]{6}$/.test(v)) syncCourseColorDraft(v);
      });
    }
    if ($('courseColorCancelBtn')) {
      $('courseColorCancelBtn').addEventListener('click', () => {
        if ($('courseColorPanel')) $('courseColorPanel').classList.add('hidden');
      });
    }
    if ($('courseColorConfirmBtn')) {
      $('courseColorConfirmBtn').addEventListener('click', () => {
        const hex = normalizeHexColor($('courseColorHexInput')?.value, normalizeHexColor($('courseColorDraftInput')?.value));
        syncCourseColorConfirmed(hex);
        if ($('courseColorPanel')) $('courseColorPanel').classList.add('hidden');
      });
    }

    /* 课程表单 */
    $('courseForm').addEventListener('submit', async (ev) => {
      ev.preventDefault();
      const id = $('courseEditId').value;
      const hit = id ? state.data.Timetable.Courses.find((c) => c.Id === id) : null;
      const startSec = Number($('courseStartSecInput').value || 1);
      const endSec = Math.max(startSec, Number($('courseEndSecInput').value || startSec));
      const payload = {
        Name: $('courseNameInput').value.trim(),
        Teacher: $('courseTeacherInput').value.trim(),
        Location: $('courseLocationInput').value.trim(),
        DayOfWeek: Number($('courseDayInput').value || 1),
        WeekType: $('courseWeekTypeInput').value || 'all',
        StartSection: startSec,
        EndSection: endSec,
        StartWeek: Number($('courseStartWeekInput').value || 1),
        EndWeek: Math.max(Number($('courseStartWeekInput').value || 1), Number($('courseEndWeekInput').value || 16)),
        ColorHex: normalizeHexColor($('courseColorInput')?.value),
        CustomWeeks: Array.isArray(hit?.CustomWeeks) ? hit.CustomWeeks : [],
        ExcludedWeeks: Array.isArray(hit?.ExcludedWeeks) ? hit.ExcludedWeeks : [],
      };
      if (hit) {
        Object.assign(hit, payload);
      } else {
        state.data.Timetable.Courses.push({ Id: uuid(), ...payload });
      }
      await closeTopLayer($('courseDialog'));
      await pushMergeToCloud(hit ? '课程已更新' : '课程已添加');
    });

    $('courseDeleteBtn').addEventListener('click', async () => {
      const id = $('courseEditId').value;
      if (!id) return;
      state.data.Timetable.Courses = state.data.Timetable.Courses.filter((c) => c.Id !== id);
      markDeleted('Courses', id);
      await closeTopLayer($('courseDialog'));
      await pushMergeToCloud('课程已删除');
    });

    $('semesterForm').addEventListener('submit', async (ev) => {
      ev.preventDefault();
      state.data.Timetable.SemesterName = $('semNameInput').value.trim() || '当前学期';
      state.data.Timetable.SemesterStartMondayIso = $('semStartMondayInput').value || state.data.Timetable.SemesterStartMondayIso;
      state.data.Timetable.TotalWeeks = Math.max(1, Number($('semTotalWeeksInput').value || 20));
      state.data.Timetable.ShowWeekends = $('semShowWeekendsInput').checked;
      state.selectedWeek = computeCurrentWeek(state.data.Timetable);
      await closeTopLayer($('semesterDialog'));
      await pushMergeToCloud('学期设置已保存');
    });

    /* 便签表单 */
    $('noteForm').addEventListener('submit', async (ev) => {
      ev.preventDefault();
      const id = $('noteEditId').value;
      const payload = {
        Title: $('noteTitleInput').value.trim() || '桌面便签',
        FilterMode: $('noteFilterInput').value || 'all',
        ShowScratchpad: $('noteShowScratchInput') ? $('noteShowScratchInput').checked : true,
        Content: $('noteContentInput').value,
      };
      if (id) {
        const hit = state.data.StickyNotes.find((n) => n.Id === id);
        if (hit) Object.assign(hit, payload);
      } else {
        state.data.StickyNotes.push({
          Id: uuid(),
          ...payload,
          Theme: 'claude_warm',
          Opacity: 0.96,
          GlassTransparency: 0.12,
          FontSize: 14,
          Left: 120,
          Top: 120,
          Width: 320,
          Height: 420,
          PinMode: 'Normal',
          Locked: false,
          Collapsed: false,
          Visible: true,
        });
      }
      await closeTopLayer($('noteDialog'));
      await pushMergeToCloud(id ? '便签已更新' : '新便签已保存');
    });

    $('noteDeleteBtn').addEventListener('click', async () => {
      const id = $('noteEditId').value;
      if (!id) return;
      state.data.StickyNotes = state.data.StickyNotes.filter((n) => n.Id !== id);
      markDeleted('StickyNotes', id);
      await closeTopLayer($('noteDialog'));
      await pushMergeToCloud('便签已删除');
    });

    /* AI 配置弹窗 */
    $('aiPresetSelect').addEventListener('change', () => {
      const preset = AI_PRESETS[$('aiPresetSelect').value];
      if (preset && preset.baseUrl) $('aiBaseUrlInput').value = preset.baseUrl;
      if (preset && preset.model) $('aiModelInput').value = preset.model;
    });

    $('aiTestConnBtn').addEventListener('click', async () => {
      const box = $('aiConfigTestResult');
      box.textContent = '正在测试 AI 连通性…';
      box.className = 'ws-status';
      try {
        const resp = await apiJson('/api/ai/test', {
          method: 'POST',
          body: JSON.stringify({
            baseUrl: $('aiBaseUrlInput').value.trim(),
            model: $('aiModelInput').value.trim(),
            apiKey: $('aiApiKeyInput').value.trim() || undefined,
          }),
        });
        box.textContent = `连接成功 (${resp.model}, ${resp.latencyMs}ms): ${resp.reply}`;
        box.className = 'ws-status ok';
      } catch (e) {
        box.textContent = e.message;
        box.className = 'ws-status err';
      }
    });

    $('aiConfigForm').addEventListener('submit', async (ev) => {
      ev.preventDefault();
      const nextCfg = {
        ...(state.aiConfig || {}),
        AiProviderPreset: $('aiPresetSelect').value,
        AiBaseUrl: $('aiBaseUrlInput').value.trim(),
        AiModel: $('aiModelInput').value.trim(),
        AiApiKey: $('aiApiKeyInput').value.trim() ? $('aiApiKeyInput').value.trim() : '__KEEP_EXISTING__',
      };
      try {
        const resp = await apiJson('/api/sync/config', {
          method: 'PUT',
          body: JSON.stringify({ config: nextCfg }),
        });
        state.configVersion = Number(resp.configVersion || state.configVersion + 1);
        state.hasApiKey = Boolean(resp.hasApiKey);
        state.maskedApiKey = resp.maskedApiKey || '';
        state.aiConfig = { ...nextCfg, AiApiKey: '' };
        await closeTopLayer($('aiConfigDialog'));
        showToast('云端 AI 配置已加密保存', 'ok');
      } catch (e) {
        showToast(e.message, 'err');
      }
    });

    /* AI 对话提取 + Ctrl+V 粘贴截图 */
    $('aiExtractFileInput').addEventListener('change', async (ev) => {
      const file = ev.target.files?.[0];
      ev.target.value = '';
      if (!file) return;
      try {
        const dataUrl = await compressImageToDataUrl(file);
        state.extractImageBase64 = dataUrl;
        state.extractMimeType = 'image/jpeg';
        $('aiImagePreview').src = dataUrl;
        $('aiImagePreviewWrap').classList.remove('hidden');
        $('aiClearImageBtn').classList.remove('hidden');
        $('aiImageMeta').textContent = `已选择图片：${file.name}`;
      } catch (e) {
        showToast(e.message, 'err');
      }
    });

    $('aiClearImageBtn').addEventListener('click', () => {
      state.extractImageBase64 = '';
      $('aiImagePreview').removeAttribute('src');
      $('aiImagePreviewWrap').classList.add('hidden');
      $('aiClearImageBtn').classList.add('hidden');
      $('aiImageMeta').textContent = '未附加图片（可用纯文本或视觉模型截图识别）';
    });

    document.addEventListener('paste', async (ev) => {
      const items = ev.clipboardData?.items;
      if (!items) return;
      for (const item of items) {
        if (item.type && item.type.startsWith('image/')) {
          const file = item.getAsFile();
          if (!file) continue;
          if ($('taskDialog').open) {
            try {
              const fname = await uploadCompressedAttachment(file);
              state.pendingAttachments.push(fname);
              renderPendingAttachChips();
              showToast('已粘贴截图作为任务附件', 'ok');
            } catch (e) {
              showToast(e.message, 'err');
            }
          } else if ($('wsQuickAiDialog') && $('wsQuickAiDialog').open) {
            try {
              const dataUrl = await compressImageToDataUrl(file);
              state.quickAiImageBase64 = dataUrl;
              $('wsQuickAiPreview').src = dataUrl;
              $('wsQuickAiPreviewWrap').classList.remove('hidden');
              $('wsQuickAiClearImg').classList.remove('hidden');
              $('wsQuickAiImgMeta').textContent = '已粘贴剪贴板截图';
            } catch (e) {
              showToast(e.message, 'err');
            }
          } else if (state.activeTab === 'extract') {
            try {
              const dataUrl = await compressImageToDataUrl(file);
              state.extractImageBase64 = dataUrl;
              $('aiImagePreview').src = dataUrl;
              $('aiImagePreviewWrap').classList.remove('hidden');
              $('aiClearImageBtn').classList.remove('hidden');
              $('aiImageMeta').textContent = '已粘贴剪贴板截图';
            } catch (e) {
              showToast(e.message, 'err');
            }
          }
          break;
        }
      }
    });

    $('aiRunExtractBtn').addEventListener('click', async () => {
      if (!state.hasApiKey) {
        showToast('请先配置云端 AI API Key', 'err');
        openAiConfigDialog();
        return;
      }
      const text = $('aiExtractText').value.trim();
      if (!text && !state.extractImageBase64) {
        showToast('请输入文字描述或粘贴截图', 'err');
        return;
      }
      const btn = $('aiRunExtractBtn');
      const lbl = btn.querySelector('.ws-btn-lbl');
      btn.disabled = true;
      if (lbl) lbl.textContent = '正在分析识别…';
      try {
        const resp = await apiJson('/api/ai/extract', {
          method: 'POST',
          body: JSON.stringify({
            text,
            imageBase64: state.extractImageBase64 || undefined,
            mimeType: state.extractMimeType,
            nowIso: new Date().toISOString(),
          }),
        });
        $('aiExtractReply').textContent = resp.reply || '解析完成';
        state.extractCandidates = Array.isArray(resp.tasks) ? resp.tasks : [];
        renderExtractCandidates();
      } catch (e) {
        showToast(e.message, 'err');
      } finally {
        btn.disabled = false;
        if (lbl) lbl.textContent = '开始识别与提取';
      }
    });

    /* 实时浮空 AI 按钮与快捷识图弹窗 */
    const syncAiFabVisibility = (visible) => {
      try {
        localStorage.setItem(AI_FAB_STORAGE_KEY, visible ? '1' : '0');
      } catch {}
      if ($('wsAiFabWrap')) $('wsAiFabWrap').classList.toggle('hidden', !visible);
      if ($('wsAccAiFabToggle')) $('wsAccAiFabToggle').checked = Boolean(visible);
    };

    let initFabVisible = true;
    try {
      initFabVisible = localStorage.getItem(AI_FAB_STORAGE_KEY) !== '0';
    } catch {}
    syncAiFabVisibility(initFabVisible);

    if ($('wsAccAiFabToggle')) {
      $('wsAccAiFabToggle').addEventListener('change', () => {
        syncAiFabVisibility($('wsAccAiFabToggle').checked);
      });
    }
    if ($('wsAiFabHideBtn')) {
      $('wsAiFabHideBtn').addEventListener('click', () => {
        syncAiFabVisibility(false);
        showToast('已隐藏浮空 AI 按钮，可在「个人中心」重新开启', 'ok');
      });
    }
    if ($('wsAiFabBtn')) {
      $('wsAiFabBtn').addEventListener('click', () => {
        $('wsQuickAiDialog')?.showModal();
      });
    }
    if ($('wsQuickAiFile')) {
      $('wsQuickAiFile').addEventListener('change', async (ev) => {
        const file = ev.target.files?.[0];
        ev.target.value = '';
        if (!file) return;
        try {
          const dataUrl = await compressImageToDataUrl(file);
          state.quickAiImageBase64 = dataUrl;
          $('wsQuickAiPreview').src = dataUrl;
          $('wsQuickAiPreviewWrap').classList.remove('hidden');
          $('wsQuickAiClearImg').classList.remove('hidden');
          $('wsQuickAiImgMeta').textContent = file.name;
        } catch (e) {
          showToast(e.message, 'err');
        }
      });
    }
    if ($('wsQuickAiClearImg')) {
      $('wsQuickAiClearImg').addEventListener('click', () => {
        state.quickAiImageBase64 = '';
        $('wsQuickAiPreview').removeAttribute('src');
        $('wsQuickAiPreviewWrap').classList.add('hidden');
        $('wsQuickAiClearImg').classList.add('hidden');
        $('wsQuickAiImgMeta').textContent = '';
      });
    }
    const renderQuickAiCandidates = () => {
      const wrap = $('wsQuickAiCandidates');
      if (!wrap) return;
      wrap.textContent = '';
      const items = state.quickAiCandidates || [];
      if ($('wsQuickAiImportAll')) $('wsQuickAiImportAll').classList.toggle('hidden', items.length === 0);
      items.forEach((item, idx) => {
        const card = document.createElement('div');
        card.className = 'ws-task-card';
        const body = document.createElement('div');
        body.className = 'ws-task-body';
        const t = document.createElement('div');
        t.className = 'ws-task-title';
        t.textContent = item.title;
        body.appendChild(t);
        if (item.deadlineIso) {
          const meta = document.createElement('div');
          meta.className = 'ws-task-meta';
          const dEl = document.createElement('span');
          dEl.className = 'ws-tag soon';
          dEl.textContent = `Q${item.quadrant || 2} · ${item.deadlineIso}`;
          meta.appendChild(dEl);
          body.appendChild(meta);
        }
        const addBtn = document.createElement('button');
        addBtn.type = 'button';
        addBtn.className = 'btn btn-secondary btn-xs';
        addBtn.textContent = '加入';
        addBtn.addEventListener('click', async () => {
          state.data.Tasks.unshift({
            Id: uuid(),
            Title: item.title,
            Notes: item.notes || '',
            DeadlineIso: item.deadlineIso || '',
            RemindAtIso: '',
            Reminded: false,
            Quadrant: item.quadrant || 2,
            AiScore: 75,
            AiReason: item.aiReason || 'AI 提取',
            Completed: false,
            CompletedAtIso: '',
            CreatedAtIso: nowIsoLocal(),
            NoteId: '',
            AttachmentFiles: [],
          });
          state.quickAiCandidates.splice(idx, 1);
          renderQuickAiCandidates();
          await pushMergeToCloud('已加入日程');
        });
        card.appendChild(body);
        card.appendChild(addBtn);
        wrap.appendChild(card);
      });
    };
    if ($('wsQuickAiRunBtn')) {
      $('wsQuickAiRunBtn').addEventListener('click', async () => {
        if (!state.hasApiKey) {
          showToast('请先配置云端 AI API Key', 'err');
          await closeTopLayer($('wsQuickAiDialog'));
          openAiConfigDialog();
          return;
        }
        const text = $('wsQuickAiText').value.trim();
        if (!text && !state.quickAiImageBase64) {
          showToast('请输入文字或粘贴截图', 'err');
          return;
        }
        const btn = $('wsQuickAiRunBtn');
        const lbl = btn.querySelector('.ws-btn-lbl');
        btn.disabled = true;
        if (lbl) lbl.textContent = '识别中…';
        try {
          const resp = await apiJson('/api/ai/extract', {
            method: 'POST',
            body: JSON.stringify({
              text,
              imageBase64: state.quickAiImageBase64 || undefined,
              mimeType: state.quickAiMimeType,
              nowIso: new Date().toISOString(),
            }),
          });
          const replyEl = $('wsQuickAiReply');
          if (replyEl) {
            replyEl.textContent = resp.reply || '解析完成';
            replyEl.classList.remove('hidden');
          }
          state.quickAiCandidates = Array.isArray(resp.tasks) ? resp.tasks : [];
          renderQuickAiCandidates();
        } catch (e) {
          showToast(e.message, 'err');
        } finally {
          btn.disabled = false;
          if (lbl) lbl.textContent = '开始识别';
        }
      });
    }
    if ($('wsQuickAiImportAll')) {
      $('wsQuickAiImportAll').addEventListener('click', async () => {
        if (!state.quickAiCandidates.length) return;
        state.quickAiCandidates.forEach((item) => {
          state.data.Tasks.unshift({
            Id: uuid(),
            Title: item.title,
            Notes: item.notes || '',
            DeadlineIso: item.deadlineIso || '',
            RemindAtIso: '',
            Reminded: false,
            Quadrant: item.quadrant || 2,
            AiScore: 75,
            AiReason: item.aiReason || 'AI 提取',
            Completed: false,
            CompletedAtIso: '',
            CreatedAtIso: nowIsoLocal(),
            NoteId: '',
            AttachmentFiles: [],
          });
        });
        const count = state.quickAiCandidates.length;
        state.quickAiCandidates = [];
        renderQuickAiCandidates();
        await closeTopLayer($('wsQuickAiDialog'));
        await pushMergeToCloud(`已导入 ${count} 条识别日程`);
      });
    }

    $('aiImportAllBtn').addEventListener('click', async () => {
      if (!state.extractCandidates.length) return;
      state.extractCandidates.forEach((item) => {
        state.data.Tasks.unshift({
          Id: uuid(),
          Title: item.title,
          Notes: item.notes || '',
          DeadlineIso: item.deadlineIso || '',
          RemindAtIso: '',
          Reminded: false,
          Quadrant: item.quadrant || 2,
          AiScore: 75,
          AiReason: item.aiReason || 'AI 提取',
          Completed: false,
          CompletedAtIso: '',
          CreatedAtIso: nowIsoLocal(),
          NoteId: '',
          AttachmentFiles: [],
        });
      });
      const count = state.extractCandidates.length;
      state.extractCandidates = [];
      renderExtractCandidates();
      await pushMergeToCloud(`已批量导入 ${count} 条 AI 识别日程`);
    });

    /* 个人中心与账户设置 */
    if ($('wsAccSyncNowBtn')) {
      $('wsAccSyncNowBtn').addEventListener('click', () => pullAllCloudState(true));
    }
    if ($('wsAccExportBtn')) {
      $('wsAccExportBtn').addEventListener('click', () => {
        window.location.href = '/api/sync/export';
      });
    }
    if ($('wsAccAiPreset')) {
      $('wsAccAiPreset').addEventListener('change', () => {
        const preset = AI_PRESETS[$('wsAccAiPreset').value];
        if (preset && preset.baseUrl && $('wsAccAiBaseUrl')) $('wsAccAiBaseUrl').value = preset.baseUrl;
        if (preset && preset.model && $('wsAccAiModel')) $('wsAccAiModel').value = preset.model;
      });
    }
    if ($('wsAccAiTestBtn')) {
      $('wsAccAiTestBtn').addEventListener('click', async () => {
        const statusEl = $('wsAccAiStatus');
        if (statusEl) {
          statusEl.textContent = '正在测试云端 AI 连接…';
          statusEl.className = 'ws-status';
        }
        try {
          const resp = await apiJson('/api/ai/test', {
            method: 'POST',
            body: JSON.stringify({
              baseUrl: $('wsAccAiBaseUrl')?.value.trim() || '',
              model: $('wsAccAiModel')?.value.trim() || '',
              apiKey: $('wsAccAiKey')?.value.trim() || undefined,
            }),
          });
          if (statusEl) {
            statusEl.textContent = `连接成功 (${resp.model}, ${resp.latencyMs}ms): ${resp.reply}`;
            statusEl.className = 'ws-status ok';
          }
        } catch (e) {
          if (statusEl) {
            statusEl.textContent = e.message;
            statusEl.className = 'ws-status err';
          }
        }
      });
    }
    if ($('wsAccAiForm')) {
      $('wsAccAiForm').addEventListener('submit', async (ev) => {
        ev.preventDefault();
        const statusEl = $('wsAccAiStatus');
        const nextCfg = {
          ...(state.aiConfig || {}),
          AiProviderPreset: $('wsAccAiPreset')?.value || 'deepseek_flash',
          AiBaseUrl: $('wsAccAiBaseUrl')?.value.trim() || '',
          AiModel: $('wsAccAiModel')?.value.trim() || '',
          AiApiKey: $('wsAccAiKey')?.value.trim() ? $('wsAccAiKey').value.trim() : '__KEEP_EXISTING__',
          MisUrl: $('wsAccMisUrl')?.value.trim() || '',
          MisEnabled: Boolean($('wsAccMisEnabled')?.checked),
        };
        try {
          const resp = await apiJson('/api/sync/config', {
            method: 'PUT',
            body: JSON.stringify({ config: nextCfg }),
          });
          state.configVersion = Number(resp.configVersion || state.configVersion + 1);
          state.hasApiKey = Boolean(resp.hasApiKey);
          state.maskedApiKey = resp.maskedApiKey || '';
          state.aiConfig = { ...nextCfg, AiApiKey: '' };
          if ($('wsAccAiKey')) $('wsAccAiKey').value = '';
          renderAccountView();
          if (statusEl) {
            statusEl.textContent = '云端 AI 与教务配置已保存';
            statusEl.className = 'ws-status ok';
          }
          showToast('云端 AI 与教务配置已加密保存', 'ok');
        } catch (e) {
          if (statusEl) {
            statusEl.textContent = e.message;
            statusEl.className = 'ws-status err';
          }
        }
      });
    }
    if ($('wsAccWxUnbindBtn')) {
      $('wsAccWxUnbindBtn').addEventListener('click', async () => {
        try {
          await apiJson('/api/auth/wechat/unbind', { method: 'POST', body: '{}' });
          state.wechatBinding = { bound: false };
          renderAccountView();
          showToast('已解绑微信账号', 'ok');
        } catch (e) {
          showToast(e.message, 'err');
        }
      });
    }
    if ($('wsAccPwForm')) {
      $('wsAccPwForm').addEventListener('submit', async (ev) => {
        ev.preventDefault();
        const statusEl = $('wsAccPwStatus');
        if (statusEl) statusEl.className = 'ws-status hidden';
        try {
          await apiJson('/api/auth/change-password', {
            method: 'POST',
            body: JSON.stringify({
              currentPassword: $('wsAccCurPw')?.value || '',
              newPassword: $('wsAccNewPw')?.value || '',
            }),
          });
          if ($('wsAccCurPw')) $('wsAccCurPw').value = '';
          if ($('wsAccNewPw')) $('wsAccNewPw').value = '';
          if (statusEl) {
            statusEl.textContent = '登录密码已更新';
            statusEl.className = 'ws-status ok';
          }
          showToast('登录密码已更新', 'ok');
        } catch (e) {
          if (statusEl) {
            statusEl.textContent = e.message;
            statusEl.className = 'ws-status err';
          }
        }
      });
    }
    if ($('wsAccDeleteOpenBtn')) {
      $('wsAccDeleteOpenBtn').addEventListener('click', () => {
        if ($('wsDeleteAccPw')) $('wsDeleteAccPw').value = '';
        if ($('wsDeleteAccErr')) $('wsDeleteAccErr').className = 'ws-status hidden';
        $('wsDeleteAccountDialog')?.showModal();
      });
    }
    if ($('wsDeleteAccountForm')) {
      $('wsDeleteAccountForm').addEventListener('submit', async (ev) => {
        ev.preventDefault();
        const errEl = $('wsDeleteAccErr');
        if (errEl) errEl.className = 'ws-status hidden';
        try {
          await apiJson('/api/auth/account', {
            method: 'DELETE',
            body: JSON.stringify({ password: $('wsDeleteAccPw')?.value || '' }),
          });
          await closeTopLayer($('wsDeleteAccountDialog'));
          window.location.href = '/?home=1';
        } catch (e) {
          if (errEl) {
            errEl.textContent = e.message;
            errEl.className = 'ws-status err';
          }
        }
      });
    }
  }

  let autoSyncTimer = 0;
  function startAutoBackgroundSync() {
    if (autoSyncTimer) clearInterval(autoSyncTimer);
    autoSyncTimer = setInterval(() => {
      if (!state.user || state.syncing) return;
      if (document.visibilityState !== 'visible') return;
      if (document.querySelector('dialog[open]')) return;
      pullAllCloudState(false);
    }, 45000);
  }

  async function init() {
    initThemeControls();
    setupDialogs();
    bindEvents();
    window.DesktopMemoParcels?.init({
      getState: () => state,
      apiJson,
      pushMergeToCloud,
      pushUndo,
      showToast,
      openAiConfigDialog,
      compressImageToDataUrl,
      closeTopLayer,
      uuid,
      nowIsoLocal,
      markDeleted,
      cloneTombstones,
    });

    const params = new URLSearchParams(window.location.search);
    const reqTab = params.get('tab') || (window.location.hash ? window.location.hash.slice(1) : '');
    if (reqTab && TAB_TITLES[reqTab]) {
      switchTab(reqTab);
    }

    try {
      const meta = await apiJson('/api/site-meta', { method: 'GET' });
      const wxOn = Boolean(meta && meta.wechatLogin && meta.wechatLogin.enabled);
      state.wechatEnabled = wxOn;
      if ($('wsAuthTabsBar')) {
        $('wsAuthTabsBar').classList.toggle('hidden', !wxOn);
      }
    } catch {
      // ignore site-meta check failures
    }

    try {
      const me = await apiJson('/api/auth/me', { method: 'GET' });
      if (me && me.user) {
        state.wechatBinding = me.wechatBinding || null;
        showAuthenticatedUi(me.user);
        renderAccountView();
        await pullAllCloudState(false);
        startAutoBackgroundSync();
        return;
      }
    } catch {
      // unauthenticated
    }
    showUnauthenticatedUi();
  }

  init();
})();
