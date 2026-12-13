const crypto = require('node:crypto');
const { saveProfile } = require('./config');
const { signJwt, sha256Hex, verifyPassword } = require('./crypto');
const {
  normalizeEmail,
  isAdminEmail,
  getAuthUser,
  deriveAdminSigningKey,
  setAdminElevationCookie,
  clearAdminElevationCookie,
  isAdminRequestAuthorized,
  logAdminAudit,
  verifyEmailCode,
} = require('./auth');

const KEEP_EXISTING_SMTP_PASS = '__KEEP_EXISTING__';

async function handleAdminRoute(req, res, ctx, pathname, readJsonBody, sendJson, getClientIp) {
  if (!pathname.startsWith('/api/admin')) return false;

  if (req.method === 'POST' && pathname === '/api/admin/elevate') {
    const user = getAuthUser(req, ctx);
    if (!user) {
      sendJson(res, 401, { error: 'UNAUTHORIZED', message: '请先登录管理员账号' });
      return true;
    }
    if (!isAdminEmail(user.email, ctx)) {
      sendJson(res, 403, { error: 'NOT_ADMIN', message: '当前账号不在管理员白名单中' });
      return true;
    }

    const ip = getClientIp(req);
    const failKey = `admin-elevate-fail:${ip}:${user.email}`;
    if (ctx.rateLimiter.isBlocked(failKey, 6, 15 * 60 * 1000)) {
      sendJson(res, 429, { error: 'RATE_LIMITED', message: '安全验证失败次数过多，请 15 分钟后再试' });
      return true;
    }

    const body = await readJsonBody(req);
    const password = String(body.password || '');
    const emailCode = String(body.emailCode || '').trim();
    const adminCfg = ctx.config.admin || {};

    if (adminCfg.requirePasswordReauth !== false) {
      const fullRow = ctx.db.sqlite.prepare('SELECT password_hash FROM users WHERE id = ?').get(user.id);
      if (!fullRow || !verifyPassword(password, fullRow.password_hash)) {
        ctx.rateLimiter.recordFailure(failKey);
        logAdminAudit(ctx, { actorEmail: user.email, action: 'ADMIN_ELEVATE_FAIL', detail: 'Wrong password', ip });
        sendJson(res, 401, { error: 'WRONG_PASSWORD', message: '管理员密码验证失败，请确认输入的是该账号登录密码' });
        return true;
      }
    }

    if (adminCfg.requireEmailOtp) {
      const otpCheck = verifyEmailCode(ctx, { email: user.email, purpose: 'admin_otp', code: emailCode });
      if (!otpCheck.ok) {
        ctx.rateLimiter.recordFailure(failKey);
        logAdminAudit(ctx, { actorEmail: user.email, action: 'ADMIN_ELEVATE_FAIL', detail: otpCheck.error, ip });
        sendJson(res, otpCheck.status, { error: otpCheck.error, message: otpCheck.message });
        return true;
      }
      ctx.db.sqlite.prepare('UPDATE email_codes SET used = 1 WHERE id = ?').run(otpCheck.codeRowId);
    }

    ctx.rateLimiter.reset(failKey);
    const ttlSeconds = Math.max(300, (Number(adminCfg.adminSessionMinutes) || 120) * 60);
    const csrfToken = crypto.randomBytes(24).toString('hex');
    const uaHash = sha256Hex(String(req.headers['user-agent'] || ''));
    const adminJwt = signJwt(
      {
        sub: user.id,
        email: user.email,
        uaHash,
        csrf: csrfToken,
        kind: 'admin_elevated',
      },
      deriveAdminSigningKey(ctx),
      ttlSeconds
    );

    setAdminElevationCookie(req, res, ctx, adminJwt, ttlSeconds);
    logAdminAudit(ctx, { actorEmail: user.email, action: 'ADMIN_ELEVATE', detail: `TTL=${ttlSeconds}s`, ip });
    sendJson(res, 200, {
      ok: true,
      csrfToken,
      adminSessionToken: adminJwt,
      expiresInSeconds: ttlSeconds,
    });
    return true;
  }

  if (req.method === 'POST' && pathname === '/api/admin/lock') {
    const authCheck = isAdminRequestAuthorized(req, ctx, { requireCsrf: false });
    if (authCheck.ok) {
      logAdminAudit(ctx, { actorEmail: authCheck.actorEmail, action: 'ADMIN_LOCK', detail: '', ip: getClientIp(req) });
    }
    clearAdminElevationCookie(req, res, ctx);
    sendJson(res, 200, { ok: true });
    return true;
  }

  if (req.method === 'GET' && pathname === '/api/admin/overview') {
    const authCheck = isAdminRequestAuthorized(req, ctx, { requireCsrf: false });
    if (!authCheck.ok) {
      sendJson(res, authCheck.status, { error: authCheck.error, message: authCheck.message });
      return true;
    }

    const userCountRow = ctx.db.sqlite.prepare('SELECT COUNT(*) AS cnt FROM users').get();
    const releaseCountRow = ctx.db.sqlite.prepare('SELECT COUNT(*) AS cnt FROM releases').get();
    const releases = ctx.db.sqlite.prepare(
      'SELECT id, platform, version, label, changelog, file_name, download_url, sha256, file_size, is_mandatory, is_latest, published_at FROM releases ORDER BY id DESC LIMIT 30'
    ).all();
    const auditLogs = ctx.db.sqlite.prepare(
      'SELECT id, actor_email, action, detail, ip, created_at FROM admin_audit_logs ORDER BY id DESC LIMIT 25'
    ).all();

    const smtp = ctx.config.smtp || {};
    const admin = ctx.config.admin || {};
    const filing = ctx.config.filing || {};
    const rel = ctx.config.releases || {};
    const wx = ctx.config.wechatMini || {};

    sendJson(res, 200, {
      ok: true,
      csrfToken: authCheck.csrfToken || '',
      profilePath: ctx.paths.profilePath,
      stats: {
        userCount: userCountRow ? userCountRow.cnt : 0,
        releaseCount: releaseCountRow ? releaseCountRow.cnt : 0,
        latestVersion: rel.latestVersion || '2.11',
      },
      profile: {
        server: {
          host: ctx.config.host || '0.0.0.0',
          port: Number(ctx.config.port || 8780),
          publicBaseUrl: ctx.config.publicBaseUrl || '',
          trustProxy: Boolean(ctx.config.trustProxy),
        },
        admin: {
          emails: Array.isArray(admin.emails) ? admin.emails : [],
          requirePasswordReauth: admin.requirePasswordReauth !== false,
          requireEmailOtp: Boolean(admin.requireEmailOtp),
          adminSessionMinutes: Number(admin.adminSessionMinutes || 120),
        },
        filing,
        smtp: {
          enabled: Boolean(smtp.enabled),
          host: smtp.host || '',
          port: Number(smtp.port || 465),
          secure: Boolean(smtp.secure),
          user: smtp.user || '',
          pass: smtp.pass ? KEEP_EXISTING_SMTP_PASS : '',
          hasPass: Boolean(smtp.pass),
          fromName: smtp.fromName || '',
          fromEmail: smtp.fromEmail || '',
        },
        wechatMini: {
          enabled: Boolean(wx.enabled),
          appId: wx.appId || '',
          appSecret: wx.appSecret ? KEEP_EXISTING_SMTP_PASS : '',
          hasAppSecret: Boolean(wx.appSecret),
          loginPage: wx.loginPage || 'pages/qr-login/index',
          envVersion: ['release', 'trial', 'develop'].includes(wx.envVersion) ? wx.envVersion : 'release',
          checkPath: Boolean(wx.checkPath),
        },
        releases: {
          latestVersion: rel.latestVersion || 'v3.10',
          githubReleasesUrl: rel.githubReleasesUrl || 'https://github.com/Suk1dayo/desktop_memo/releases',
          releaseNotes: rel.releaseNotes || '',
        },
      },
      releases,
      auditLogs,
    });
    return true;
  }

  if (req.method === 'PUT' && pathname === '/api/admin/profile') {
    const authCheck = isAdminRequestAuthorized(req, ctx, { requireCsrf: true });
    if (!authCheck.ok) {
      sendJson(res, authCheck.status, { error: authCheck.error, message: authCheck.message });
      return true;
    }

    const body = await readJsonBody(req);
    if (body.server && typeof body.server === 'object') {
      if (body.server.publicBaseUrl !== undefined) {
        ctx.config.publicBaseUrl = String(body.server.publicBaseUrl || '').trim().replace(/\/+$/, '');
      }
      if (body.server.trustProxy !== undefined) {
        ctx.config.trustProxy = Boolean(body.server.trustProxy);
      }
    }

    if (body.admin && typeof body.admin === 'object') {
      if (!ctx.config.admin) ctx.config.admin = {};
      if (Array.isArray(body.admin.emails)) {
        const cleaned = body.admin.emails.map(normalizeEmail).filter(Boolean);
        if (cleaned.length > 0) ctx.config.admin.emails = Array.from(new Set(cleaned));
      }
      if (body.admin.requireEmailOtp !== undefined) {
        ctx.config.admin.requireEmailOtp = Boolean(body.admin.requireEmailOtp);
      }
      if (body.admin.adminSessionMinutes !== undefined) {
        const mins = Number(body.admin.adminSessionMinutes);
        if (Number.isFinite(mins) && mins >= 5 && mins <= 1440) {
          ctx.config.admin.adminSessionMinutes = Math.round(mins);
        }
      }
    }

    if (body.filing && typeof body.filing === 'object') {
      if (!ctx.config.filing) ctx.config.filing = {};
      const strKeys = ['siteName', 'siteSubtitle', 'ownerName', 'contactEmail', 'icpNumber', 'icpUrl', 'psbNumber', 'psbCode', 'psbUrl', 'copyrightYear'];
      for (const k of strKeys) {
        if (body.filing[k] !== undefined) {
          ctx.config.filing[k] = String(body.filing[k] ?? '').trim();
        }
      }
      if (body.filing.reviewMode !== undefined) ctx.config.filing.reviewMode = Boolean(body.filing.reviewMode);
      if (body.filing.isSampleIcp !== undefined) ctx.config.filing.isSampleIcp = Boolean(body.filing.isSampleIcp);
    }

    if (body.smtp && typeof body.smtp === 'object') {
      if (!ctx.config.smtp) ctx.config.smtp = {};
      if (body.smtp.enabled !== undefined) ctx.config.smtp.enabled = Boolean(body.smtp.enabled);
      if (body.smtp.host !== undefined) ctx.config.smtp.host = String(body.smtp.host || '').trim();
      if (body.smtp.port !== undefined) ctx.config.smtp.port = Number(body.smtp.port) || 465;
      if (body.smtp.secure !== undefined) ctx.config.smtp.secure = Boolean(body.smtp.secure);
      if (body.smtp.user !== undefined) ctx.config.smtp.user = String(body.smtp.user || '').trim();
      if (body.smtp.fromName !== undefined) ctx.config.smtp.fromName = String(body.smtp.fromName || '').trim();
      if (body.smtp.fromEmail !== undefined) ctx.config.smtp.fromEmail = String(body.smtp.fromEmail || '').trim();
      if (body.smtp.pass !== undefined && body.smtp.pass !== KEEP_EXISTING_SMTP_PASS && body.smtp.pass !== '') {
        ctx.config.smtp.pass = String(body.smtp.pass);
      }
    }

    if (body.wechatMini && typeof body.wechatMini === 'object') {
      if (!ctx.config.wechatMini) ctx.config.wechatMini = {};
      if (body.wechatMini.enabled !== undefined) ctx.config.wechatMini.enabled = Boolean(body.wechatMini.enabled);
      if (body.wechatMini.appId !== undefined) ctx.config.wechatMini.appId = String(body.wechatMini.appId || '').trim();
      if (body.wechatMini.loginPage !== undefined) {
        const lp = String(body.wechatMini.loginPage || '').trim().replace(/^\/+/, '');
        ctx.config.wechatMini.loginPage = lp || 'pages/qr-login/index';
      }
      if (body.wechatMini.envVersion !== undefined) {
        const ev = String(body.wechatMini.envVersion || '').trim();
        ctx.config.wechatMini.envVersion = ['release', 'trial', 'develop'].includes(ev) ? ev : 'release';
      }
      if (body.wechatMini.checkPath !== undefined) ctx.config.wechatMini.checkPath = Boolean(body.wechatMini.checkPath);
      if (
        body.wechatMini.appSecret !== undefined &&
        body.wechatMini.appSecret !== KEEP_EXISTING_SMTP_PASS &&
        body.wechatMini.appSecret !== ''
      ) {
        ctx.config.wechatMini.appSecret = String(body.wechatMini.appSecret).trim();
      }
    }

    if (body.releases && typeof body.releases === 'object') {
      if (!ctx.config.releases) ctx.config.releases = {};
      if (body.releases.githubReleasesUrl !== undefined) {
        ctx.config.releases.githubReleasesUrl = String(body.releases.githubReleasesUrl || '').trim();
      }
      if (body.releases.releaseNotes !== undefined) {
        ctx.config.releases.releaseNotes = String(body.releases.releaseNotes || '').trim();
      }
    }

    saveProfile(ctx.paths.profilePath, ctx.config);
    logAdminAudit(ctx, {
      actorEmail: authCheck.actorEmail,
      action: 'UPDATE_PROFILE',
      detail: `reviewMode=${Boolean(ctx.config.filing && ctx.config.filing.reviewMode)} icp=${(ctx.config.filing && ctx.config.filing.icpNumber) || ''}`,
      ip: getClientIp(req),
    });

    sendJson(res, 200, { ok: true, message: '站点与备案配置已保存至 site_profile.json' });
    return true;
  }

  return false;
}

module.exports = {
  handleAdminRoute,
};
