'use strict';

const crypto = require('node:crypto');
const { hashPassword, verifyPassword, generateUserId } = require('./crypto');
const {
  normalizeEmail,
  setSessionCookie,
  sanitizeUser,
  issueUserToken,
  getAuthUser,
} = require('./auth');
const { createEmptyAppData, encodeSyncPayload } = require('./sync');

const QR_TTL_MS = 300 * 1000;
const BIND_TTL_MS = 600 * 1000;
const PROVIDER_MINI = 'wechat_mini';
const SYNTHETIC_WX_DOMAIN = '@wechat.desktopmemo.local';

function getWeChatConfig(ctx) {
  const wx = (ctx && ctx.config && ctx.config.wechatMini) || {};
  const appId = String(wx.appId || '').trim();
  const appSecret = String(wx.appSecret || '').trim();
  const enabled = Boolean(wx.enabled);
  const configured = Boolean(appId && appSecret);
  return {
    enabled: enabled && configured,
    rawEnabled: enabled,
    configured,
    appId,
    appSecret,
    loginPage: String(wx.loginPage || 'pages/qr-login/index').trim().replace(/^\/+/, '') || 'pages/qr-login/index',
    envVersion: ['release', 'trial', 'develop'].includes(wx.envVersion) ? wx.envVersion : 'release',
    checkPath: Boolean(wx.checkPath),
  };
}

function formatBinding(row) {
  if (!row) {
    return { bound: false, nickname: '', boundAt: '' };
  }
  return {
    bound: true,
    nickname: row.nickname || '微信用户',
    boundAt: row.bound_at || '',
  };
}

function getBindingForUser(ctx, userId) {
  const row = ctx.db.sqlite.prepare(
    'SELECT nickname, bound_at FROM user_oauth_bindings WHERE user_id = ? AND provider = ?'
  ).get(userId, PROVIDER_MINI);
  return formatBinding(row);
}

async function fetchJsonWithTimeout(url, options = {}, timeoutMs = 15000) {
  const controller = new AbortController();
  const timer = setTimeout(() => controller.abort(), timeoutMs);
  try {
    const resp = await fetch(url, { ...options, signal: controller.signal });
    const raw = await resp.text();
    let json = {};
    try {
      json = raw ? JSON.parse(raw) : {};
    } catch {
      const err = new Error(`微信接口返回格式异常 (${resp.status})`);
      err.statusCode = 502;
      throw err;
    }
    return { resp, json };
  } catch (err) {
    if (err && err.name === 'AbortError') {
      const timeoutErr = new Error('连接微信服务器超时，请稍后重试');
      timeoutErr.statusCode = 504;
      throw timeoutErr;
    }
    throw err;
  } finally {
    clearTimeout(timer);
  }
}

async function getMiniAccessToken(ctx) {
  const custom = ctx.hooks && ctx.hooks.wechatClient;
  if (custom && typeof custom.getAccessToken === 'function') {
    return custom.getAccessToken(ctx);
  }
  const wx = getWeChatConfig(ctx);
  const now = Date.now();
  const cache = ctx._wxAccessTokenCache;
  if (cache && cache.appId === wx.appId && cache.expiresAt > now + 30 * 1000) {
    return cache.token;
  }
  const url = `https://api.weixin.qq.com/cgi-bin/token?grant_type=client_credential&appid=${encodeURIComponent(wx.appId)}&secret=${encodeURIComponent(wx.appSecret)}`;
  const { json } = await fetchJsonWithTimeout(url, { method: 'GET' });
  if (!json.access_token || json.errcode) {
    const err = new Error(`获取微信小程序 access_token 失败 (${json.errcode || 'unknown'}): ${json.errmsg || '请检查 AppID 与 AppSecret'}`);
    err.statusCode = 502;
    throw err;
  }
  const ttlSec = Math.max(240, Number(json.expires_in) || 7200);
  ctx._wxAccessTokenCache = {
    appId: wx.appId,
    token: json.access_token,
    expiresAt: now + (ttlSec - 180) * 1000,
  };
  return json.access_token;
}

async function exchangeCode2Session(ctx, jsCode) {
  const custom = ctx.hooks && ctx.hooks.wechatClient;
  if (custom && typeof custom.code2Session === 'function') {
    const mocked = await custom.code2Session(jsCode, ctx);
    if (!mocked || !mocked.openid) {
      const err = new Error('微信登录凭证无效');
      err.statusCode = 400;
      throw err;
    }
    return { openid: String(mocked.openid), unionid: String(mocked.unionid || '') };
  }
  const wx = getWeChatConfig(ctx);
  const url = `https://api.weixin.qq.com/sns/jscode2session?appid=${encodeURIComponent(wx.appId)}&secret=${encodeURIComponent(wx.appSecret)}&js_code=${encodeURIComponent(jsCode)}&grant_type=authorization_code`;
  const { json } = await fetchJsonWithTimeout(url, { method: 'GET' });
  if (!json.openid || json.errcode) {
    const err = new Error(`微信 jscode2session 失败 (${json.errcode || 'unknown'}): ${json.errmsg || 'code 无效或已过期'}`);
    err.statusCode = 400;
    throw err;
  }
  return { openid: String(json.openid), unionid: String(json.unionid || '') };
}

async function fetchUnlimitedMiniQrPng(ctx, scene) {
  const custom = ctx.hooks && ctx.hooks.wechatClient;
  if (custom && typeof custom.getUnlimitedQr === 'function') {
    const buf = await custom.getUnlimitedQr(scene, ctx);
    if (!Buffer.isBuffer(buf) || buf.length === 0) {
      const err = new Error('生成小程序码失败：返回图片为空');
      err.statusCode = 502;
      throw err;
    }
    return buf;
  }
  const wx = getWeChatConfig(ctx);
  const token = await getMiniAccessToken(ctx);
  const url = `https://api.weixin.qq.com/wxa/getwxacodeunlimit?access_token=${encodeURIComponent(token)}`;
  const controller = new AbortController();
  const timer = setTimeout(() => controller.abort(), 15000);
  try {
    const resp = await fetch(url, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({
        scene,
        page: wx.loginPage,
        env_version: wx.envVersion,
        check_path: wx.checkPath,
        width: 280,
      }),
      signal: controller.signal,
    });
    const contentType = String(resp.headers.get('content-type') || '').toLowerCase();
    const buf = Buffer.from(await resp.arrayBuffer());
    if (contentType.includes('application/json') || (buf.length > 0 && buf[0] === 0x7b)) {
      let json = {};
      try {
        json = JSON.parse(buf.toString('utf8'));
      } catch {}
      if (json.errcode === 40001 || json.errcode === 42001) {
        ctx._wxAccessTokenCache = null;
      }
      const err = new Error(`生成小程序码失败 (${json.errcode || resp.status}): ${json.errmsg || '请确认小程序已发布对应页面或调整 envVersion'}`);
      err.statusCode = 502;
      throw err;
    }
    if (!resp.ok || buf.length === 0) {
      const err = new Error(`获取微信小程序码失败 (${resp.status})`);
      err.statusCode = 502;
      throw err;
    }
    return buf;
  } catch (err) {
    if (err && err.name === 'AbortError') {
      const timeoutErr = new Error('生成微信小程序码超时，请重试');
      timeoutErr.statusCode = 504;
      throw timeoutErr;
    }
    throw err;
  } finally {
    clearTimeout(timer);
  }
}

function extractTicket(rawTicketOrScene) {
  const raw = String(rawTicketOrScene || '').trim();
  if (!raw) return '';
  if (raw.startsWith('dm_')) return raw.slice(3);
  return raw;
}

function cleanupExpiredQrSessions(ctx, now) {
  try {
    ctx.db.sqlite.prepare('DELETE FROM wechat_qr_sessions WHERE expires_at < ?').run(now - 3600 * 1000);
  } catch {
    // Non-fatal cleanup
  }
}

function upsertOAuthBinding(sqlite, { userId, openid, unionid, nickname, nowIso }) {
  sqlite.prepare(`
    INSERT INTO user_oauth_bindings (user_id, provider, openid, unionid, nickname, avatar_url, bound_at, updated_at)
    VALUES (?, ?, ?, ?, ?, '', ?, ?)
    ON CONFLICT(user_id, provider) DO UPDATE SET
      openid = excluded.openid,
      unionid = excluded.unionid,
      nickname = CASE WHEN excluded.nickname != '' THEN excluded.nickname ELSE user_oauth_bindings.nickname END,
      updated_at = excluded.updated_at
  `).run(userId, PROVIDER_MINI, openid, unionid || '', nickname || '', nowIso, nowIso);
}

async function handleWeChatRoute(req, res, ctx, pathname, query, readJsonBody, sendJson, getClientIp) {
  if (!pathname.startsWith('/api/auth/wechat')) return false;

  const wxCfg = getWeChatConfig(ctx);

  if (req.method === 'GET' && pathname === '/api/auth/wechat/status') {
    sendJson(res, 200, {
      ok: true,
      enabled: wxCfg.enabled,
      configured: wxCfg.configured,
      mode: 'wechat_mini_qr',
    });
    return true;
  }

  if (req.method === 'POST' && pathname === '/api/auth/wechat/qr/create') {
    const ip = getClientIp(req);
    if (!ctx.rateLimiter.allow(`wx-qr-create:${ip}`, 30, 60 * 1000)) {
      sendJson(res, 429, { error: 'RATE_LIMITED', message: '生成二维码过于频繁，请稍后再试' });
      return true;
    }
    if (!wxCfg.enabled) {
      sendJson(res, 503, {
        error: 'WECHAT_NOT_CONFIGURED',
        message: '微信扫码登录尚未在后台启用，请管理员在 /admin 填写小程序 AppID 与 AppSecret 后开启',
      });
      return true;
    }

    const body = await readJsonBody(req);
    const purpose = String(body.purpose || 'login').trim() === 'bind' ? 'bind' : 'login';
    const clientType = String(body.clientType || 'web').trim().slice(0, 24) || 'web';

    if (purpose === 'login' && ctx.config.filing && ctx.config.filing.reviewMode) {
      sendJson(res, 403, { error: 'REVIEW_MODE_LOCKED', message: '站点备案核验模式期间暂未开放登录' });
      return true;
    }

    let requesterUserId = '';
    if (purpose === 'bind') {
      const authed = getAuthUser(req, ctx);
      if (!authed) {
        sendJson(res, 401, { error: 'UNAUTHORIZED', message: '请先登录账号后再扫码绑定微信' });
        return true;
      }
      requesterUserId = authed.id;
    }

    const now = Date.now();
    cleanupExpiredQrSessions(ctx, now);

    const ticket = crypto.randomBytes(10).toString('hex');
    const scene = `dm_${ticket}`;

    const pngBuf = await fetchUnlimitedMiniQrPng(ctx, scene);

    ctx.db.sqlite.prepare(`
      INSERT INTO wechat_qr_sessions (
        ticket, purpose, status, requester_user_id, confirmed_user_id,
        openid, unionid, wx_nickname, client_type, expires_at, created_at, updated_at
      ) VALUES (?, ?, 'pending', ?, '', '', '', '', ?, ?, ?, ?)
    `).run(ticket, purpose, requesterUserId, clientType, now + QR_TTL_MS, now, now);

    sendJson(res, 200, {
      ok: true,
      ticket,
      scene,
      purpose,
      expiresInSeconds: Math.floor(QR_TTL_MS / 1000),
      qrImageDataUrl: `data:image/png;base64,${pngBuf.toString('base64')}`,
    });
    return true;
  }

  if (req.method === 'GET' && pathname === '/api/auth/wechat/qr/poll') {
    const ip = getClientIp(req);
    if (!ctx.rateLimiter.allow(`wx-qr-poll:${ip}`, 120, 60 * 1000)) {
      sendJson(res, 429, { error: 'RATE_LIMITED', message: '轮询过于频繁，请稍候' });
      return true;
    }
    const ticket = extractTicket(query.get('ticket'));
    if (!ticket) {
      sendJson(res, 400, { error: 'BAD_TICKET', message: '缺少二维码票据参数' });
      return true;
    }

    const row = ctx.db.sqlite.prepare('SELECT * FROM wechat_qr_sessions WHERE ticket = ?').get(ticket);
    const now = Date.now();
    if (!row || row.expires_at < now) {
      if (row && row.status !== 'expired' && row.status !== 'consumed') {
        ctx.db.sqlite.prepare('UPDATE wechat_qr_sessions SET status = ?, updated_at = ? WHERE ticket = ?')
          .run('expired', now, ticket);
      }
      sendJson(res, 200, { ok: true, status: 'expired' });
      return true;
    }

    if (row.status === 'pending' || row.status === 'scanned') {
      sendJson(res, 200, {
        ok: true,
        status: row.status,
        expiresInSeconds: Math.max(0, Math.floor((row.expires_at - now) / 1000)),
      });
      return true;
    }

    if (row.status === 'consumed' || row.status === 'expired') {
      sendJson(res, 200, { ok: true, status: row.status });
      return true;
    }

    if (row.status === 'needs_bind') {
      sendJson(res, 200, {
        ok: true,
        status: 'needs_bind',
        ticket: row.ticket,
        wxNickname: row.wx_nickname || '',
        message: '微信扫码成功，请绑定已有 DesktopMemo 邮箱账号或直接创建新账号',
      });
      return true;
    }

    if (row.status === 'confirmed') {
      const outcome = ctx.db.withTransaction((sqlite) => {
        const fresh = sqlite.prepare('SELECT * FROM wechat_qr_sessions WHERE ticket = ?').get(ticket);
        if (!fresh || fresh.status !== 'confirmed' || !fresh.confirmed_user_id) {
          return { consumed: true };
        }
        const userRow = sqlite.prepare('SELECT * FROM users WHERE id = ?').get(fresh.confirmed_user_id);
        if (!userRow) {
          return { missingUser: true };
        }
        const nowIso = new Date().toISOString();
        sqlite.prepare('UPDATE users SET last_login_at = ? WHERE id = ?').run(nowIso, userRow.id);
        userRow.last_login_at = nowIso;
        sqlite.prepare('UPDATE wechat_qr_sessions SET status = ?, updated_at = ? WHERE ticket = ?')
          .run('consumed', Date.now(), ticket);
        const wxRow = sqlite.prepare(
          'SELECT nickname, bound_at FROM user_oauth_bindings WHERE user_id = ? AND provider = ?'
        ).get(userRow.id, PROVIDER_MINI);
        return { userRow, purpose: fresh.purpose, wxRow };
      });

      if (outcome.consumed) {
        sendJson(res, 200, { ok: true, status: 'consumed' });
        return true;
      }
      if (outcome.missingUser) {
        sendJson(res, 404, { error: 'USER_NOT_FOUND', message: '关联的用户账号不存在' });
        return true;
      }

      const token = issueUserToken(outcome.userRow, ctx);
      setSessionCookie(req, res, ctx, token);
      sendJson(res, 200, {
        ok: true,
        status: 'confirmed',
        purpose: outcome.purpose,
        token,
        user: sanitizeUser(outcome.userRow, ctx),
        wechatBinding: formatBinding(outcome.wxRow),
      });
      return true;
    }

    sendJson(res, 200, { ok: true, status: row.status });
    return true;
  }

  if (req.method === 'POST' && pathname === '/api/auth/wechat/mini/login') {
    if (!wxCfg.enabled) {
      sendJson(res, 503, { error: 'WECHAT_NOT_CONFIGURED', message: '微信登录尚未在后台启用' });
      return true;
    }
    const body = await readJsonBody(req);
    const code = String(body.code || '').trim();
    const nickname = String(body.nickname || '').trim().slice(0, 40);
    if (!code) {
      sendJson(res, 400, { error: 'MISSING_CODE', message: '缺少微信登录凭证 code' });
      return true;
    }

    const { openid, unionid } = await exchangeCode2Session(ctx, code);
    const binding = ctx.db.sqlite.prepare(
      'SELECT user_id, nickname, bound_at FROM user_oauth_bindings WHERE provider = ? AND openid = ?'
    ).get(PROVIDER_MINI, openid);

    if (binding) {
      const userRow = ctx.db.sqlite.prepare('SELECT * FROM users WHERE id = ?').get(binding.user_id);
      if (userRow) {
        const nowIso = new Date().toISOString();
        ctx.db.sqlite.prepare('UPDATE users SET last_login_at = ? WHERE id = ?').run(nowIso, userRow.id);
        userRow.last_login_at = nowIso;
        const token = issueUserToken(userRow, ctx);
        setSessionCookie(req, res, ctx, token);
        sendJson(res, 200, {
          ok: true,
          bound: true,
          token,
          user: sanitizeUser(userRow, ctx),
          wechatBinding: formatBinding(binding),
        });
        return true;
      }
    }

    const now = Date.now();
    const ticket = crypto.randomBytes(10).toString('hex');
    ctx.db.sqlite.prepare(`
      INSERT INTO wechat_qr_sessions (
        ticket, purpose, status, requester_user_id, confirmed_user_id,
        openid, unionid, wx_nickname, client_type, expires_at, created_at, updated_at
      ) VALUES (?, 'login', 'needs_bind', '', '', ?, ?, ?, 'mini_program', ?, ?, ?)
    `).run(ticket, openid, unionid || '', nickname, now + BIND_TTL_MS, now, now);

    sendJson(res, 200, {
      ok: true,
      bound: false,
      ticket,
      message: '请绑定已有 DesktopMemo 邮箱账号或直接创建新账号',
    });
    return true;
  }

  if (req.method === 'POST' && pathname === '/api/auth/wechat/mini/confirm-qr') {
    if (!wxCfg.enabled) {
      sendJson(res, 503, { error: 'WECHAT_NOT_CONFIGURED', message: '微信扫码登录尚未在后台启用' });
      return true;
    }
    const body = await readJsonBody(req);
    const ticket = extractTicket(body.ticket || body.scene);
    const code = String(body.code || '').trim();
    const action = String(body.action || 'confirm').trim() === 'scan' ? 'scan' : 'confirm';
    const nickname = String(body.nickname || '').trim().slice(0, 40);

    if (!ticket || !code) {
      sendJson(res, 400, { error: 'INVALID_PARAMS', message: '缺少二维码票据或微信登录 code' });
      return true;
    }

    const row = ctx.db.sqlite.prepare('SELECT * FROM wechat_qr_sessions WHERE ticket = ?').get(ticket);
    const now = Date.now();
    if (!row || row.expires_at < now || row.status === 'consumed' || row.status === 'expired') {
      sendJson(res, 400, { error: 'TICKET_EXPIRED', message: '二维码已失效或已使用，请刷新二维码后重试' });
      return true;
    }

    const { openid, unionid } = await exchangeCode2Session(ctx, code);

    if (action === 'scan') {
      ctx.db.sqlite.prepare('UPDATE wechat_qr_sessions SET status = ?, updated_at = ? WHERE ticket = ?')
        .run('scanned', now, ticket);
      sendJson(res, 200, { ok: true, status: 'scanned', purpose: row.purpose });
      return true;
    }

    if (row.purpose === 'bind') {
      if (!row.requester_user_id) {
        sendJson(res, 400, { error: 'INVALID_BIND_SESSION', message: '绑定会话无效' });
        return true;
      }
      const existingByOpenid = ctx.db.sqlite.prepare(
        'SELECT user_id FROM user_oauth_bindings WHERE provider = ? AND openid = ?'
      ).get(PROVIDER_MINI, openid);
      if (existingByOpenid && existingByOpenid.user_id !== row.requester_user_id) {
        sendJson(res, 409, { error: 'WECHAT_ALREADY_BOUND', message: '该微信号已绑定其他 DesktopMemo 账号，请先在原账号解绑' });
        return true;
      }

      const nowIso = new Date().toISOString();
      ctx.db.withTransaction((sqlite) => {
        upsertOAuthBinding(sqlite, {
          userId: row.requester_user_id,
          openid,
          unionid,
          nickname: nickname || '微信用户',
          nowIso,
        });
        sqlite.prepare(`
          UPDATE wechat_qr_sessions
          SET status = 'confirmed', confirmed_user_id = ?, openid = ?, unionid = ?, wx_nickname = ?, updated_at = ?
          WHERE ticket = ?
        `).run(row.requester_user_id, openid, unionid || '', nickname, now, ticket);
      });

      sendJson(res, 200, { ok: true, status: 'confirmed', purpose: 'bind' });
      return true;
    }

    const existingBinding = ctx.db.sqlite.prepare(
      'SELECT user_id FROM user_oauth_bindings WHERE provider = ? AND openid = ?'
    ).get(PROVIDER_MINI, openid);

    if (existingBinding) {
      ctx.db.sqlite.prepare(`
        UPDATE wechat_qr_sessions
        SET status = 'confirmed', confirmed_user_id = ?, openid = ?, unionid = ?, wx_nickname = ?, updated_at = ?
        WHERE ticket = ?
      `).run(existingBinding.user_id, openid, unionid || '', nickname, now, ticket);
      sendJson(res, 200, { ok: true, status: 'confirmed', purpose: 'login' });
      return true;
    }

    ctx.db.sqlite.prepare(`
      UPDATE wechat_qr_sessions
      SET status = 'needs_bind', openid = ?, unionid = ?, wx_nickname = ?, expires_at = ?, updated_at = ?
      WHERE ticket = ?
    `).run(openid, unionid || '', nickname, Math.max(row.expires_at, now + BIND_TTL_MS), now, ticket);

    sendJson(res, 200, {
      ok: true,
      status: 'needs_bind',
      purpose: 'login',
      message: '扫码成功，请在桌面端或网页端选择绑定已有账号或新建账号',
    });
    return true;
  }

  if (req.method === 'POST' && pathname === '/api/auth/wechat/complete-bind') {
    const body = await readJsonBody(req);
    const ticket = extractTicket(body.ticket);
    const mode = String(body.mode || 'existing').trim() === 'create' ? 'create' : 'existing';
    const nickname = String(body.nickname || '').trim().slice(0, 40);

    if (!ticket) {
      sendJson(res, 400, { error: 'BAD_TICKET', message: '缺少微信授权票据' });
      return true;
    }

    const row = ctx.db.sqlite.prepare('SELECT * FROM wechat_qr_sessions WHERE ticket = ?').get(ticket);
    const now = Date.now();
    if (!row || row.expires_at < now || row.status !== 'needs_bind' || !row.openid) {
      sendJson(res, 400, { error: 'INVALID_BIND_TICKET', message: '微信绑定票据已过期或失效，请重新扫码' });
      return true;
    }

    const openidTaken = ctx.db.sqlite.prepare(
      'SELECT user_id FROM user_oauth_bindings WHERE provider = ? AND openid = ?'
    ).get(PROVIDER_MINI, row.openid);
    if (openidTaken) {
      sendJson(res, 409, { error: 'WECHAT_ALREADY_BOUND', message: '该微信号已完成绑定，请直接重新扫码登录' });
      return true;
    }

    if (mode === 'existing') {
      const email = normalizeEmail(body.email);
      const password = String(body.password || '');
      if (!email || !password) {
        sendJson(res, 400, { error: 'MISSING_CREDENTIALS', message: '请输入要绑定的账号邮箱与密码' });
        return true;
      }
      const userRow = ctx.db.sqlite.prepare('SELECT * FROM users WHERE email = ?').get(email);
      if (!userRow || !verifyPassword(password, userRow.password_hash)) {
        sendJson(res, 401, { error: 'INVALID_CREDENTIALS', message: '邮箱或密码错误，无法绑定微信' });
        return true;
      }
      const existingUserWx = ctx.db.sqlite.prepare(
        'SELECT openid FROM user_oauth_bindings WHERE user_id = ? AND provider = ?'
      ).get(userRow.id, PROVIDER_MINI);
      if (existingUserWx) {
        sendJson(res, 409, { error: 'ACCOUNT_ALREADY_BOUND', message: '该邮箱账号已绑定其他微信号，请先登录后解绑' });
        return true;
      }

      const nowIso = new Date().toISOString();
      ctx.db.withTransaction((sqlite) => {
        upsertOAuthBinding(sqlite, {
          userId: userRow.id,
          openid: row.openid,
          unionid: row.unionid,
          nickname: nickname || row.wx_nickname || '微信用户',
          nowIso,
        });
        sqlite.prepare('UPDATE users SET last_login_at = ? WHERE id = ?').run(nowIso, userRow.id);
        sqlite.prepare('UPDATE wechat_qr_sessions SET status = ?, confirmed_user_id = ?, updated_at = ? WHERE ticket = ?')
          .run('consumed', userRow.id, now, ticket);
      });
      userRow.last_login_at = nowIso;

      const token = issueUserToken(userRow, ctx);
      setSessionCookie(req, res, ctx, token);
      sendJson(res, 200, {
        ok: true,
        token,
        user: sanitizeUser(userRow, ctx),
        wechatBinding: getBindingForUser(ctx, userRow.id),
      });
      return true;
    }

    if (ctx.config.filing && ctx.config.filing.reviewMode) {
      sendJson(res, 403, { error: 'REVIEW_MODE_LOCKED', message: '站点备案核验模式期间暂未开放注册' });
      return true;
    }

    const userId = generateUserId();
    const syntheticEmail = `wx_${crypto.randomBytes(6).toString('hex')}${SYNTHETIC_WX_DOMAIN}`;
    const randomPwHash = hashPassword(crypto.randomBytes(24).toString('hex'));
    const displayNick = nickname || row.wx_nickname || `微信用户_${userId.slice(-4)}`;
    const nowIso = new Date().toISOString();
    const emptyData = createEmptyAppData();
    const encodedEmpty = encodeSyncPayload(ctx, userId, emptyData, {});

    ctx.db.withTransaction((sqlite) => {
      sqlite.prepare(`
        INSERT INTO users (id, email, password_hash, nickname, created_at, updated_at, last_login_at)
        VALUES (?, ?, ?, ?, ?, ?, ?)
      `).run(userId, syntheticEmail, randomPwHash, displayNick, nowIso, nowIso, nowIso);
      sqlite.prepare(`
        INSERT INTO user_sync_state (user_id, schema_version, sync_version, data_json, tombstones_json, updated_at)
        VALUES (?, 3, 1, ?, ?, ?)
      `).run(userId, encodedEmpty.dataJson, encodedEmpty.tombstonesJson, nowIso);
      upsertOAuthBinding(sqlite, {
        userId,
        openid: row.openid,
        unionid: row.unionid,
        nickname: nickname || row.wx_nickname || displayNick,
        nowIso,
      });
      sqlite.prepare('UPDATE wechat_qr_sessions SET status = ?, confirmed_user_id = ?, updated_at = ? WHERE ticket = ?')
        .run('consumed', userId, now, ticket);
    });

    const userRow = ctx.db.sqlite.prepare('SELECT * FROM users WHERE id = ?').get(userId);
    const token = issueUserToken(userRow, ctx);
    setSessionCookie(req, res, ctx, token);
    sendJson(res, 201, {
      ok: true,
      token,
      user: sanitizeUser(userRow, ctx),
      wechatBinding: getBindingForUser(ctx, userId),
    });
    return true;
  }

  if (req.method === 'POST' && pathname === '/api/auth/wechat/unbind') {
    const user = getAuthUser(req, ctx);
    if (!user) {
      sendJson(res, 401, { error: 'UNAUTHORIZED', message: '请先登录' });
      return true;
    }
    if (String(user.email || '').endsWith(SYNTHETIC_WX_DOMAIN)) {
      sendJson(res, 400, {
        error: 'CANNOT_UNBIND_ONLY_AUTH',
        message: '当前为纯微信快捷账号且尚未绑定真实邮箱，解绑将导致无法登录；如需停用请直接注销账号',
      });
      return true;
    }
    ctx.db.sqlite.prepare('DELETE FROM user_oauth_bindings WHERE user_id = ? AND provider = ?')
      .run(user.id, PROVIDER_MINI);
    sendJson(res, 200, { ok: true, wechatBinding: { bound: false, nickname: '', boundAt: '' } });
    return true;
  }

  return false;
}

module.exports = {
  getWeChatConfig,
  handleWeChatRoute,
};
