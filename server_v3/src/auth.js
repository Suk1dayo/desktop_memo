const fs = require('node:fs');
const path = require('node:path');
const crypto = require('node:crypto');
const {
  hashPassword,
  verifyPassword,
  signJwt,
  verifyJwt,
  sha256Hex,
  safeEqualStr,
  generateEmailCode,
  generateUserId,
} = require('./crypto');
const { sendVerificationCodeEmail } = require('./smtp');
const { createEmptyAppData, encodeSyncPayload, decodeSyncRow } = require('./sync');

const EMAIL_RE = /^[^\s@]+@[^\s@]+\.[^\s@]{2,}$/;
const CODE_TTL_MS = 10 * 60 * 1000;
const CODE_COOLDOWN_MS = 60 * 1000;

function normalizeEmail(raw) {
  return String(raw || '').trim().toLowerCase();
}

function isAdminEmail(email, ctx) {
  const target = normalizeEmail(email);
  if (!target) return false;
  const rawList = ctx.config.admin ? ctx.config.admin.emails : null;
  let arr = [];
  if (Array.isArray(rawList)) {
    arr = rawList;
  } else if (typeof rawList === 'string') {
    arr = rawList.split(/[,;\s]+/);
  }
  return arr.some((e) => normalizeEmail(e) === target);
}

function parseCookies(req) {
  const header = req.headers.cookie;
  const out = {};
  if (!header) return out;
  for (const part of header.split(';')) {
    const idx = part.indexOf('=');
    if (idx <= 0) continue;
    const k = part.slice(0, idx).trim();
    const v = part.slice(idx + 1).trim();
    try {
      out[k] = decodeURIComponent(v);
    } catch {
      out[k] = v;
    }
  }
  return out;
}

function isHttpsRequest(req, ctx) {
  if (req.socket && req.socket.encrypted) return true;
  if (ctx.config.trustProxy) {
    const proto = String(req.headers['x-forwarded-proto'] || '').split(',')[0].trim().toLowerCase();
    if (proto === 'https') return true;
  }
  return false;
}

function appendSetCookie(res, cookieStr) {
  const prev = res.getHeader('Set-Cookie');
  if (!prev) {
    res.setHeader('Set-Cookie', cookieStr);
  } else if (Array.isArray(prev)) {
    res.setHeader('Set-Cookie', [...prev, cookieStr]);
  } else {
    res.setHeader('Set-Cookie', [prev, cookieStr]);
  }
}

function setSessionCookie(req, res, ctx, token) {
  const maxAge = Math.max(3600, (Number(ctx.config.security.tokenTtlDays) || 30) * 86400);
  const attrs = [
    `dm_session=${encodeURIComponent(token)}`,
    'Path=/',
    `Max-Age=${maxAge}`,
    'HttpOnly',
    'SameSite=Lax',
  ];
  if (isHttpsRequest(req, ctx)) {
    attrs.push('Secure');
  }
  appendSetCookie(res, attrs.join('; '));
}

function clearSessionCookie(req, res, ctx) {
  const attrs = ['dm_session=', 'Path=/', 'Max-Age=0', 'HttpOnly', 'SameSite=Lax'];
  if (isHttpsRequest(req, ctx)) {
    attrs.push('Secure');
  }
  appendSetCookie(res, attrs.join('; '));
}

function deriveAdminSigningKey(ctx) {
  return sha256Hex('desktopmemo-admin-session-v3:' + String(ctx.config.security.jwtSecret || ''));
}

function setAdminElevationCookie(req, res, ctx, token, maxAgeSeconds) {
  const maxAge = Math.max(300, Math.floor(maxAgeSeconds || 7200));
  const attrs = [
    `dm_admin_session=${encodeURIComponent(token)}`,
    'Path=/',
    `Max-Age=${maxAge}`,
    'HttpOnly',
    'SameSite=Strict',
  ];
  if (isHttpsRequest(req, ctx)) {
    attrs.push('Secure');
  }
  appendSetCookie(res, attrs.join('; '));
}

function clearAdminElevationCookie(req, res, ctx) {
  const attrs = ['dm_admin_session=', 'Path=/', 'Max-Age=0', 'HttpOnly', 'SameSite=Strict'];
  if (isHttpsRequest(req, ctx)) {
    attrs.push('Secure');
  }
  appendSetCookie(res, attrs.join('; '));
}

function getAuthTokenFromRequest(req) {
  const authHeader = req.headers.authorization;
  if (typeof authHeader === 'string' && authHeader.startsWith('Bearer ')) {
    const tok = authHeader.slice(7).trim();
    if (tok) return tok;
  }
  const cookies = parseCookies(req);
  return cookies.dm_session || '';
}

function getAuthUser(req, ctx) {
  const token = getAuthTokenFromRequest(req);
  if (!token) return null;
  const payload = verifyJwt(token, ctx.config.security.jwtSecret);
  if (!payload || !payload.sub) return null;
  const row = ctx.db.sqlite.prepare(
    'SELECT id, email, nickname, created_at, updated_at, last_login_at FROM users WHERE id = ?'
  ).get(payload.sub);
  return row || null;
}

function getAdminElevation(req, ctx) {
  const cookies = parseCookies(req);
  const adminTok = String(req.headers['x-admin-session'] || cookies.dm_admin_session || '').trim();
  if (!adminTok) return null;

  const payload = verifyJwt(adminTok, deriveAdminSigningKey(ctx));
  if (!payload || payload.kind !== 'admin_elevated' || !payload.sub || !payload.csrf) return null;

  const user = getAuthUser(req, ctx);
  if (!user || user.id !== payload.sub || !isAdminEmail(user.email, ctx)) return null;

  return {
    user,
    csrfToken: String(payload.csrf),
    exp: payload.exp,
  };
}

function logAdminAudit(ctx, { actorEmail, action, detail = '', ip = '' }) {
  try {
    ctx.db.sqlite.prepare(`
      INSERT INTO admin_audit_logs (actor_email, action, detail, ip, created_at)
      VALUES (?, ?, ?, ?, ?)
    `).run(String(actorEmail || ''), String(action || ''), String(detail || '').slice(0, 500), String(ip || ''), new Date().toISOString());
  } catch {
    // Do not fail request on audit write edge cases
  }
}

function isAdminRequestAuthorized(req, ctx, options = {}) {
  const tokenHeader = String(req.headers['x-admin-token'] || '');
  const expectedToken = String((ctx.config.security && ctx.config.security.adminToken) || '');
  if (expectedToken && tokenHeader && safeEqualStr(tokenHeader, expectedToken)) {
    return { ok: true, mode: 'token', actorEmail: 'admin-token', csrfToken: '' };
  }

  const elevation = getAdminElevation(req, ctx);
  if (!elevation) {
    return { ok: false, status: 403, error: 'ADMIN_AUTH_REQUIRED', message: '需要管理员解锁高级安全会话后操作' };
  }

  if (options.requireCsrf) {
    const reqCsrf = String(req.headers['x-admin-csrf'] || '');
    if (!reqCsrf || !safeEqualStr(reqCsrf, elevation.csrfToken)) {
      return { ok: false, status: 403, error: 'INVALID_ADMIN_CSRF', message: '安全校验令牌无效，请刷新管理页面后重试' };
    }
  }

  return {
    ok: true,
    mode: 'session',
    actorEmail: elevation.user.email,
    user: elevation.user,
    csrfToken: elevation.csrfToken,
  };
}

function sanitizeUser(row, ctx) {
  return {
    id: row.id,
    email: row.email,
    nickname: row.nickname || row.email.split('@')[0],
    isAdmin: isAdminEmail(row.email, ctx),
    createdAt: row.created_at,
    updatedAt: row.updated_at,
    lastLoginAt: row.last_login_at || '',
  };
}

function issueUserToken(user, ctx) {
  const ttlSeconds = (Number(ctx.config.security.tokenTtlDays) || 30) * 86400;
  return signJwt({ sub: user.id, email: user.email }, ctx.config.security.jwtSecret, ttlSeconds);
}

function verifyEmailCode(ctx, { email, purpose, code }) {
  const now = Date.now();
  const row = ctx.db.sqlite.prepare(`
    SELECT id, code_hash, expires_at, used, attempts
    FROM email_codes
    WHERE email = ? AND purpose = ? AND used = 0
    ORDER BY created_at DESC, id DESC
    LIMIT 1
  `).get(email, purpose);

  if (!row) {
    return { ok: false, status: 400, error: 'INVALID_CODE', message: '请先获取邮箱验证码' };
  }
  if (row.expires_at < now) {
    return { ok: false, status: 400, error: 'CODE_EXPIRED', message: '邮箱验证码已过期，请重新获取' };
  }
  if (row.attempts >= 5) {
    return { ok: false, status: 429, error: 'TOO_MANY_CODE_ATTEMPTS', message: '验证码错误次数过多，请重新获取' };
  }

  const submittedHash = sha256Hex(`${email}:${purpose}:${String(code || '').trim()}`);
  if (submittedHash !== row.code_hash) {
    ctx.db.sqlite.prepare('UPDATE email_codes SET attempts = attempts + 1 WHERE id = ?').run(row.id);
    return { ok: false, status: 400, error: 'INVALID_CODE', message: '邮箱验证码不正确' };
  }

  return { ok: true, codeRowId: row.id };
}

async function handleAuthRoute(req, res, ctx, pathname, readJsonBody, sendJson, getClientIp) {
  if (req.method === 'GET' && pathname === '/api/captcha') {
    const ip = getClientIp(req);
    if (!ctx.rateLimiter.allow(`captcha:${ip}`, 40, 60 * 1000)) {
      sendJson(res, 429, { error: 'RATE_LIMITED', message: '请求过于频繁，请稍后再试' });
      return true;
    }
    const created = ctx.captcha.create();
    if (ctx.hooks && typeof ctx.hooks.onCaptchaCreated === 'function') {
      ctx.hooks.onCaptchaCreated({ captchaId: created.captchaId, code: created._code });
    }
    sendJson(res, 200, {
      captchaId: created.captchaId,
      svg: created.svg,
      expiresInSeconds: created.expiresInSeconds,
    });
    return true;
  }

  if (req.method === 'POST' && pathname === '/api/auth/send-code') {
    const ip = getClientIp(req);
    if (!ctx.rateLimiter.allow(`send-code-ip:${ip}`, 15, 60 * 1000)) {
      sendJson(res, 429, { error: 'RATE_LIMITED', message: '发送过于频繁，请稍后再试' });
      return true;
    }
    const body = await readJsonBody(req);
    const email = normalizeEmail(body.email);
    const purpose = String(body.purpose || 'register').trim();

    if (!['register', 'reset', 'admin_otp'].includes(purpose)) {
      sendJson(res, 400, { error: 'INVALID_PURPOSE', message: '不支持的验证用途' });
      return true;
    }
    if (purpose === 'register' && ctx.config.filing && ctx.config.filing.reviewMode) {
      sendJson(res, 403, { error: 'REVIEW_MODE_LOCKED', message: '站点备案核验模式期间暂未开放注册' });
      return true;
    }

    let targetEmail = email;
    if (purpose === 'admin_otp') {
      const authed = getAuthUser(req, ctx);
      if (!authed || !isAdminEmail(authed.email, ctx)) {
        sendJson(res, 403, { error: 'FORBIDDEN', message: '仅已登录管理员可申请管理二次验证码' });
        return true;
      }
      targetEmail = authed.email;
    } else {
      const captchaId = String(body.captchaId || '');
      const captchaText = String(body.captchaText || '');
      if (!EMAIL_RE.test(targetEmail) || targetEmail.length > 160) {
        sendJson(res, 400, { error: 'INVALID_EMAIL', message: '请输入有效的邮箱地址' });
        return true;
      }
      if (!ctx.captcha.verifyAndConsume(captchaId, captchaText)) {
        sendJson(res, 400, { error: 'INVALID_CAPTCHA', message: '图形验证码错误或已失效，请点击刷新后重试' });
        return true;
      }
    }

    const existingUser = ctx.db.sqlite.prepare('SELECT id FROM users WHERE email = ?').get(targetEmail);
    if (purpose === 'register' && existingUser) {
      sendJson(res, 409, { error: 'EMAIL_EXISTS', message: '该邮箱已注册，请直接登录或找回密码' });
      return true;
    }
    if ((purpose === 'reset' || purpose === 'admin_otp') && !existingUser) {
      sendJson(res, 404, { error: 'EMAIL_NOT_FOUND', message: '未找到该邮箱对应的账号' });
      return true;
    }

    const now = Date.now();
    const recent = ctx.db.sqlite.prepare(
      'SELECT created_at FROM email_codes WHERE email = ? AND purpose = ? ORDER BY created_at DESC LIMIT 1'
    ).get(targetEmail, purpose);
    if (recent && now - recent.created_at < CODE_COOLDOWN_MS) {
      const waitSec = Math.ceil((CODE_COOLDOWN_MS - (now - recent.created_at)) / 1000);
      sendJson(res, 429, { error: 'CODE_COOLDOWN', message: `请在 ${waitSec} 秒后再重新发送验证码` });
      return true;
    }

    const code = generateEmailCode();
    const codeHash = sha256Hex(`${targetEmail}:${purpose}:${code}`);
    ctx.db.sqlite.prepare(`
      INSERT INTO email_codes (email, purpose, code_hash, expires_at, used, attempts, created_at)
      VALUES (?, ?, ?, ?, 0, 0, ?)
    `).run(targetEmail, purpose, codeHash, now + CODE_TTL_MS, now);

    let delivery;
    try {
      delivery = await sendVerificationCodeEmail(ctx, { email: targetEmail, purpose, code });
    } catch (err) {
      sendJson(res, 502, {
        error: 'SMTP_SEND_FAILED',
        message: '验证邮件发送失败，请检查服务器 SMTP 配置：' + err.message,
      });
      return true;
    }

    sendJson(res, 200, {
      ok: true,
      expiresInSeconds: Math.floor(CODE_TTL_MS / 1000),
      cooldownSeconds: Math.floor(CODE_COOLDOWN_MS / 1000),
      deliveryMode: delivery.mode,
      message: delivery.delivered
        ? '验证码已发送至你的邮箱，请查收（10 分钟内有效）'
        : '当前服务器尚未配置 SMTP 发信，验证码已在服务端控制台输出（演示模式）',
    });
    return true;
  }

  if (req.method === 'POST' && pathname === '/api/auth/register') {
    if (ctx.config.filing && ctx.config.filing.reviewMode) {
      sendJson(res, 403, { error: 'REVIEW_MODE_LOCKED', message: '站点备案核验模式期间暂未开放注册' });
      return true;
    }
    const body = await readJsonBody(req);
    const email = normalizeEmail(body.email);
    const password = String(body.password || '');
    const emailCode = String(body.emailCode || body.code || '').trim();
    const nickname = String(body.nickname || '').trim().slice(0, 40);

    if (!EMAIL_RE.test(email) || email.length > 160) {
      sendJson(res, 400, { error: 'INVALID_EMAIL', message: '请输入有效的邮箱地址' });
      return true;
    }
    if (password.length < 8 || password.length > 128) {
      sendJson(res, 400, { error: 'WEAK_PASSWORD', message: '密码长度需在 8 到 128 个字符之间' });
      return true;
    }

    const exists = ctx.db.sqlite.prepare('SELECT id FROM users WHERE email = ?').get(email);
    if (exists) {
      sendJson(res, 409, { error: 'EMAIL_EXISTS', message: '该邮箱已注册，请直接登录' });
      return true;
    }

    const codeCheck = verifyEmailCode(ctx, { email, purpose: 'register', code: emailCode });
    if (!codeCheck.ok) {
      sendJson(res, codeCheck.status, { error: codeCheck.error, message: codeCheck.message });
      return true;
    }

    const nowIso = new Date().toISOString();
    const userId = generateUserId();
    const passwordHash = hashPassword(password);
    const displayNick = nickname || email.split('@')[0].slice(0, 24);
    const emptyData = createEmptyAppData();
    const encodedEmpty = encodeSyncPayload(ctx, userId, emptyData, {});

    ctx.db.withTransaction((sqlite) => {
      sqlite.prepare('UPDATE email_codes SET used = 1 WHERE id = ?').run(codeCheck.codeRowId);
      sqlite.prepare(`
        INSERT INTO users (id, email, password_hash, nickname, created_at, updated_at, last_login_at)
        VALUES (?, ?, ?, ?, ?, ?, ?)
      `).run(userId, email, passwordHash, displayNick, nowIso, nowIso, nowIso);
      sqlite.prepare(`
        INSERT INTO user_sync_state (user_id, schema_version, sync_version, data_json, tombstones_json, updated_at)
        VALUES (?, 3, 1, ?, ?, ?)
      `).run(userId, encodedEmpty.dataJson, encodedEmpty.tombstonesJson, nowIso);
    });

    const userRow = ctx.db.sqlite.prepare('SELECT * FROM users WHERE id = ?').get(userId);
    const token = issueUserToken(userRow, ctx);
    setSessionCookie(req, res, ctx, token);
    sendJson(res, 201, {
      ok: true,
      token,
      user: sanitizeUser(userRow, ctx),
    });
    return true;
  }

  if (req.method === 'POST' && pathname === '/api/auth/login') {
    const ip = getClientIp(req);
    const body = await readJsonBody(req);
    const email = normalizeEmail(body.email);
    const password = String(body.password || '');

    if (!ctx.rateLimiter.allow(`login:${ip}:${email}`, 10, 5 * 60 * 1000)) {
      sendJson(res, 429, { error: 'RATE_LIMITED', message: '登录尝试次数过多，请 5 分钟后再试' });
      return true;
    }
    if (!EMAIL_RE.test(email) || !password) {
      sendJson(res, 400, { error: 'INVALID_CREDENTIALS', message: '请输入邮箱和密码' });
      return true;
    }

    const userRow = ctx.db.sqlite.prepare('SELECT * FROM users WHERE email = ?').get(email);
    if (!userRow || !verifyPassword(password, userRow.password_hash)) {
      sendJson(res, 401, { error: 'INVALID_CREDENTIALS', message: '邮箱或密码错误' });
      return true;
    }

    const nowIso = new Date().toISOString();
    ctx.db.sqlite.prepare('UPDATE users SET last_login_at = ? WHERE id = ?').run(nowIso, userRow.id);
    userRow.last_login_at = nowIso;

    const token = issueUserToken(userRow, ctx);
    setSessionCookie(req, res, ctx, token);
    sendJson(res, 200, {
      ok: true,
      token,
      user: sanitizeUser(userRow, ctx),
    });
    return true;
  }

  if (req.method === 'POST' && pathname === '/api/auth/logout') {
    clearSessionCookie(req, res, ctx);
    clearAdminElevationCookie(req, res, ctx);
    sendJson(res, 200, { ok: true });
    return true;
  }

  if (req.method === 'POST' && pathname === '/api/auth/reset-password') {
    const body = await readJsonBody(req);
    const email = normalizeEmail(body.email);
    const newPassword = String(body.newPassword || body.password || '');
    const emailCode = String(body.emailCode || body.code || '').trim();

    if (!EMAIL_RE.test(email)) {
      sendJson(res, 400, { error: 'INVALID_EMAIL', message: '请输入有效的邮箱地址' });
      return true;
    }
    if (newPassword.length < 8 || newPassword.length > 128) {
      sendJson(res, 400, { error: 'WEAK_PASSWORD', message: '新密码长度需在 8 到 128 个字符之间' });
      return true;
    }

    const userRow = ctx.db.sqlite.prepare('SELECT * FROM users WHERE email = ?').get(email);
    if (!userRow) {
      sendJson(res, 404, { error: 'EMAIL_NOT_FOUND', message: '未找到该邮箱对应的账号' });
      return true;
    }

    const codeCheck = verifyEmailCode(ctx, { email, purpose: 'reset', code: emailCode });
    if (!codeCheck.ok) {
      sendJson(res, codeCheck.status, { error: codeCheck.error, message: codeCheck.message });
      return true;
    }

    const nowIso = new Date().toISOString();
    const newHash = hashPassword(newPassword);
    ctx.db.withTransaction((sqlite) => {
      sqlite.prepare('UPDATE email_codes SET used = 1 WHERE id = ?').run(codeCheck.codeRowId);
      sqlite.prepare('UPDATE users SET password_hash = ?, updated_at = ? WHERE id = ?').run(newHash, nowIso, userRow.id);
    });

    sendJson(res, 200, { ok: true, message: '密码已重置，请使用新密码登录' });
    return true;
  }

  if (req.method === 'POST' && pathname === '/api/auth/change-password') {
    const user = getAuthUser(req, ctx);
    if (!user) {
      sendJson(res, 401, { error: 'UNAUTHORIZED', message: '请先登录' });
      return true;
    }
    const body = await readJsonBody(req);
    const currentPassword = String(body.currentPassword || '');
    const newPassword = String(body.newPassword || '');
    if (newPassword.length < 8 || newPassword.length > 128) {
      sendJson(res, 400, { error: 'WEAK_PASSWORD', message: '新密码长度需在 8 到 128 个字符之间' });
      return true;
    }
    const fullRow = ctx.db.sqlite.prepare('SELECT password_hash FROM users WHERE id = ?').get(user.id);
    if (!fullRow || !verifyPassword(currentPassword, fullRow.password_hash)) {
      sendJson(res, 400, { error: 'WRONG_PASSWORD', message: '当前密码不正确' });
      return true;
    }
    ctx.db.sqlite.prepare('UPDATE users SET password_hash = ?, updated_at = ? WHERE id = ?')
      .run(hashPassword(newPassword), new Date().toISOString(), user.id);
    sendJson(res, 200, { ok: true, message: '密码修改成功' });
    return true;
  }

  if (req.method === 'GET' && pathname === '/api/auth/me') {
    const user = getAuthUser(req, ctx);
    if (!user) {
      sendJson(res, 401, { error: 'UNAUTHORIZED', message: '未登录或会话已失效' });
      return true;
    }
    const syncRow = ctx.db.sqlite.prepare(
      'SELECT sync_version, data_json, tombstones_json, updated_at FROM user_sync_state WHERE user_id = ?'
    ).get(user.id);
    let syncSummary = {
      syncVersion: 0,
      taskCount: 0,
      stickyCount: 0,
      courseCount: 0,
      updatedAtIso: '',
    };
    if (syncRow) {
      try {
        const parsed = decodeSyncRow(ctx, user.id, syncRow).data || {};
        syncSummary = {
          syncVersion: syncRow.sync_version || 0,
          taskCount: Array.isArray(parsed.Tasks) ? parsed.Tasks.length : 0,
          stickyCount: Array.isArray(parsed.StickyNotes) ? parsed.StickyNotes.length : 0,
          courseCount: parsed.Timetable && Array.isArray(parsed.Timetable.Courses) ? parsed.Timetable.Courses.length : 0,
          updatedAtIso: syncRow.updated_at || '',
        };
      } catch {
        // Keep zeroed summary
      }
    }
    const cfgRow = ctx.db.sqlite.prepare(
      'SELECT config_version, updated_at FROM user_cloud_config WHERE user_id = ?'
    ).get(user.id);
    const elevation = getAdminElevation(req, ctx);
    const adminCfg = ctx.config.admin || {};
    const wxRow = ctx.db.sqlite.prepare(
      'SELECT nickname, bound_at FROM user_oauth_bindings WHERE user_id = ? AND provider = ?'
    ).get(user.id, 'wechat_mini');
    sendJson(res, 200, {
      ok: true,
      user: sanitizeUser(user, ctx),
      wechatBinding: wxRow
        ? { bound: true, nickname: wxRow.nickname || '微信用户', boundAt: wxRow.bound_at || '' }
        : { bound: false, nickname: '', boundAt: '' },
      adminUnlocked: Boolean(elevation),
      adminRequirePasswordReauth: adminCfg.requirePasswordReauth !== false,
      adminRequireEmailOtp: Boolean(adminCfg.requireEmailOtp),
      syncSummary,
      configVersion: cfgRow ? cfgRow.config_version : 0,
    });
    return true;
  }

  if (req.method === 'PATCH' && pathname === '/api/auth/profile') {
    const user = getAuthUser(req, ctx);
    if (!user) {
      sendJson(res, 401, { error: 'UNAUTHORIZED', message: '请先登录' });
      return true;
    }
    const body = await readJsonBody(req);
    const nickname = String(body.nickname || '').trim().slice(0, 40);
    if (!nickname) {
      sendJson(res, 400, { error: 'INVALID_NICKNAME', message: '昵称不能为空' });
      return true;
    }
    const nowIso = new Date().toISOString();
    ctx.db.sqlite.prepare('UPDATE users SET nickname = ?, updated_at = ? WHERE id = ?').run(nickname, nowIso, user.id);
    const updated = ctx.db.sqlite.prepare('SELECT id, email, nickname, created_at, updated_at, last_login_at FROM users WHERE id = ?').get(user.id);
    sendJson(res, 200, { ok: true, user: sanitizeUser(updated, ctx) });
    return true;
  }

  if (req.method === 'DELETE' && pathname === '/api/auth/account') {
    const user = getAuthUser(req, ctx);
    if (!user) {
      sendJson(res, 401, { error: 'UNAUTHORIZED', message: '请先登录' });
      return true;
    }
    const body = await readJsonBody(req);
    const password = String(body.password || '');
    const fullRow = ctx.db.sqlite.prepare('SELECT password_hash FROM users WHERE id = ?').get(user.id);
    if (!fullRow || !verifyPassword(password, fullRow.password_hash)) {
      sendJson(res, 400, { error: 'WRONG_PASSWORD', message: '密码验证失败，无法注销账号' });
      return true;
    }

    const userAttachDir = path.join(ctx.paths.attachmentsDir, user.id);
    fs.rmSync(userAttachDir, { recursive: true, force: true });

    ctx.db.withTransaction((sqlite) => {
      sqlite.prepare('DELETE FROM email_codes WHERE email = ?').run(user.email);
      sqlite.prepare('DELETE FROM users WHERE id = ?').run(user.id);
    });

    clearSessionCookie(req, res, ctx);
    clearAdminElevationCookie(req, res, ctx);
    sendJson(res, 200, { ok: true, message: '账号及所有云端数据已永久删除' });
    return true;
  }

  return false;
}

module.exports = {
  normalizeEmail,
  isAdminEmail,
  setSessionCookie,
  sanitizeUser,
  issueUserToken,
  getAuthUser,
  getAdminElevation,
  deriveAdminSigningKey,
  setAdminElevationCookie,
  clearAdminElevationCookie,
  isAdminRequestAuthorized,
  logAdminAudit,
  verifyEmailCode,
  verifyPassword,
  handleAuthRoute,
};
