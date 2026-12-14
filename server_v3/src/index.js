const http = require('node:http');
const fs = require('node:fs');
const path = require('node:path');
const { loadConfig, reloadProfileIfChanged } = require('./config');
const { createDatabase } = require('./db');
const { CaptchaStore, RateLimiter } = require('./captcha');
const { getAuthUser, handleAuthRoute } = require('./auth');
const { handleWeChatRoute, getWeChatConfig } = require('./wechat');
const { handleAdminRoute } = require('./admin');
const { handleSyncRoute, migratePlaintextStorageToEncrypted } = require('./sync');
const { handleAiRoute } = require('./ai');
const { createReleaseManager, handleReleaseAndAdminRoute } = require('./releases');

const MIME_TYPES = {
  '.html': 'text/html; charset=utf-8',
  '.css': 'text/css; charset=utf-8',
  '.js': 'application/javascript; charset=utf-8',
  '.json': 'application/json; charset=utf-8',
  '.svg': 'image/svg+xml; charset=utf-8',
  '.png': 'image/png',
  '.ico': 'image/x-icon',
  '.txt': 'text/plain; charset=utf-8',
};

const STATIC_ROUTE_ALIASES = {
  '/': 'index.html',
  '/index.html': 'index.html',
  '/app': 'workspace.html',
  '/app.html': 'workspace.html',
  '/download': 'download.html',
  '/download.html': 'download.html',
  '/admin': 'admin.html',
  '/admin.html': 'admin.html',
  '/privacy': 'privacy.html',
  '/privacy.html': 'privacy.html',
  '/terms': 'terms.html',
  '/terms.html': 'terms.html',
};

function setSecurityHeaders(res) {
  res.setHeader('X-Content-Type-Options', 'nosniff');
  res.setHeader('X-Frame-Options', 'DENY');
  res.setHeader('Referrer-Policy', 'strict-origin-when-cross-origin');
  res.setHeader(
    'Content-Security-Policy',
    "default-src 'self'; script-src 'self' 'unsafe-inline'; style-src 'self' 'unsafe-inline'; img-src 'self' data: blob:; font-src 'self' data:; connect-src 'self'; frame-ancestors 'none'; base-uri 'self'"
  );
}

function sendJson(res, status, data) {
  const payload = Buffer.from(JSON.stringify(data), 'utf8');
  res.writeHead(status, {
    'Content-Type': 'application/json; charset=utf-8',
    'Content-Length': String(payload.length),
    'Cache-Control': 'no-store',
  });
  res.end(payload);
}

async function readJsonBody(req, maxBytes = 1024 * 1024) {
  return new Promise((resolve, reject) => {
    const chunks = [];
    let total = 0;
    let settled = false;

    req.on('data', (chunk) => {
      if (settled) return;
      total += chunk.length;
      if (total > maxBytes) {
        settled = true;
        const err = new Error('Request payload too large');
        err.statusCode = 413;
        reject(err);
        req.destroy();
        return;
      }
      chunks.push(chunk);
    });

    req.on('end', () => {
      if (settled) return;
      settled = true;
      const raw = Buffer.concat(chunks).toString('utf8').trim();
      if (!raw) {
        resolve({});
        return;
      }
      try {
        resolve(JSON.parse(raw));
      } catch {
        const err = new Error('Malformed JSON request body');
        err.statusCode = 400;
        reject(err);
      }
    });

    req.on('error', (err) => {
      if (settled) return;
      settled = true;
      reject(err);
    });
  });
}

function getClientIpFactory(ctx) {
  return function getClientIp(req) {
    if (ctx.config.trustProxy) {
      const xff = req.headers['x-forwarded-for'];
      if (typeof xff === 'string' && xff.trim()) {
        return xff.split(',')[0].trim();
      }
    }
    return (req.socket && req.socket.remoteAddress) || '127.0.0.1';
  };
}

function tryServeStatic(req, res, ctx, pathname) {
  if (req.method !== 'GET' && req.method !== 'HEAD') return false;
  let relPath = STATIC_ROUTE_ALIASES[pathname];
  if (!relPath) {
    relPath = pathname.replace(/^\/+/, '');
  }
  if (!relPath || relPath.includes('..') || relPath.startsWith('api/') || relPath.startsWith('downloads/')) {
    return false;
  }

  const publicRoot = path.resolve(ctx.paths.publicDir);
  const fullPath = path.resolve(publicRoot, relPath);
  if (fullPath !== publicRoot && !fullPath.startsWith(publicRoot + path.sep)) {
    return false;
  }
  if (!fs.existsSync(fullPath) || !fs.statSync(fullPath).isFile()) {
    return false;
  }

  const ext = path.extname(fullPath).toLowerCase();
  const mime = MIME_TYPES[ext] || 'application/octet-stream';
  const stat = fs.statSync(fullPath);

  res.writeHead(200, {
    'Content-Type': mime,
    'Content-Length': String(stat.size),
    'Cache-Control': (ext === '.html' || ext === '.css' || ext === '.js') ? 'no-cache' : 'public, max-age=300',
  });
  if (req.method === 'HEAD') {
    res.end();
  } else {
    fs.createReadStream(fullPath).pipe(res);
  }
  return true;
}

function createAppContext(options = {}) {
  const { config, paths } = loadConfig(options);
  const db = createDatabase(paths.dbPath);
  const captcha = new CaptchaStore();
  const rateLimiter = new RateLimiter();
  const releaseManager = createReleaseManager();
  let initMtime = 0;
  try {
    if (fs.existsSync(paths.profilePath)) initMtime = fs.statSync(paths.profilePath).mtimeMs;
  } catch {}

  const ctx = {
    config,
    paths,
    db,
    captcha,
    rateLimiter,
    releaseManager,
    _profileMtimeMs: initMtime,
    _lastProfileStatCheck: Date.now(),
    hooks: options.hooks || {},
  };
  migratePlaintextStorageToEncrypted(ctx);
  return ctx;
}

async function createServer(options = {}) {
  const ctx = createAppContext(options);
  const getClientIp = getClientIpFactory(ctx);

  const server = http.createServer(async (req, res) => {
    setSecurityHeaders(res);

    let urlObj;
    try {
      urlObj = new URL(req.url || '/', 'http://127.0.0.1');
    } catch {
      sendJson(res, 400, { error: 'BAD_URL', message: '请求路径不合法' });
      return;
    }

    const pathname = urlObj.pathname;
    const query = urlObj.searchParams;

    try {
      if (pathname.startsWith('/api/')) {
        reloadProfileIfChanged(ctx);
      }
      if (req.method === 'GET' && pathname === '/api/health') {
        sendJson(res, 200, {
          ok: true,
          service: 'desktopmemo-cloud',
          version: '3.12.0',
          time: new Date().toISOString(),
        });
        return;
      }

      if (req.method === 'GET' && pathname === '/api/site-meta') {
        const filing = ctx.config.filing || {};
        const smtp = ctx.config.smtp || {};
        const wxCfg = getWeChatConfig(ctx);
        sendJson(res, 200, {
          ok: true,
          version: '3.12.0',
          reviewMode: Boolean(filing.reviewMode),
          smtpConfigured: Boolean(smtp.enabled && smtp.host && smtp.user && smtp.pass),
          wechatLogin: {
            enabled: wxCfg.enabled,
            configured: wxCfg.configured,
            mode: 'wechat_mini_qr',
          },
          filing: {
            siteName: filing.siteName || 'DesktopMemo 桌面便签',
            siteSubtitle: filing.siteSubtitle || '',
            ownerName: filing.ownerName || '',
            contactEmail: filing.contactEmail || '',
            icpNumber: filing.icpNumber || '',
            icpUrl: filing.icpUrl || 'https://beian.miit.gov.cn/',
            isSampleIcp: Boolean(filing.isSampleIcp),
            psbNumber: filing.psbNumber || '',
            psbCode: filing.psbCode || '',
            psbUrl: filing.psbUrl || 'https://beian.mps.gov.cn/#/query/webSearch?code=',
            copyrightYear: filing.copyrightYear || String(new Date().getFullYear()),
          },
        });
        return;
      }

      if (await handleWeChatRoute(req, res, ctx, pathname, query, readJsonBody, sendJson, getClientIp)) return;
      if (await handleAuthRoute(req, res, ctx, pathname, readJsonBody, sendJson, getClientIp)) return;
      if (await handleAdminRoute(req, res, ctx, pathname, readJsonBody, sendJson, getClientIp)) return;
      if (await handleSyncRoute(req, res, ctx, pathname, query, readJsonBody, sendJson, getAuthUser)) return;
      if (await handleAiRoute(req, res, ctx, pathname, readJsonBody, sendJson)) return;
      if (await handleReleaseAndAdminRoute(req, res, ctx, pathname, query, readJsonBody, sendJson, getClientIp)) return;
      if ((req.method === 'GET' || req.method === 'HEAD') && (pathname === '/' || pathname === '/index.html')) {
        if (query.get('home') !== '1' && !query.get('auth')) {
          const authedUser = getAuthUser(req, ctx);
          if (authedUser) {
            res.writeHead(302, { Location: '/app', 'Cache-Control': 'no-store' });
            res.end();
            return;
          }
        }
      }
      if (tryServeStatic(req, res, ctx, pathname)) return;

      if (pathname.startsWith('/api/')) {
        sendJson(res, 404, { error: 'NOT_FOUND', message: '未找到请求的 API 接口' });
        return;
      }

      res.writeHead(404, { 'Content-Type': 'text/plain; charset=utf-8' });
      res.end('404 Not Found');
    } catch (err) {
      const status = err && err.statusCode ? err.statusCode : 500;
      if (status >= 500) {
        console.error('[Server Error]', err);
      }
      if (!res.headersSent) {
        sendJson(res, status, {
          error: status === 413 ? 'PAYLOAD_TOO_LARGE' : status === 400 ? 'BAD_REQUEST' : 'INTERNAL_ERROR',
          message: status >= 500 ? '服务器内部错误' : err.message,
        });
      }
    }
  });

  const listenHost = options.host !== undefined ? options.host : (ctx.config.host || '0.0.0.0');
  const listenPort = options.port !== undefined ? options.port : Number(ctx.config.port || 8780);

  await new Promise((resolve, reject) => {
    server.once('error', reject);
    server.listen(listenPort, listenHost, () => resolve());
  });

  const addr = server.address();
  const actualPort = addr && typeof addr === 'object' ? addr.port : listenPort;

  async function close() {
    await new Promise((resolve) => server.close(() => resolve()));
    ctx.db.close();
  }

  return {
    server,
    ctx,
    port: actualPort,
    baseUrl: `http://127.0.0.1:${actualPort}`,
    close,
  };
}

if (require.main === module) {
  createServer()
    .then((app) => {
      const { config, paths } = app.ctx;
      console.log('=====================================================');
      console.log(`DesktopMemo v3.0 Cloud Service listening on http://${config.host}:${app.port}`);
      console.log(`Config File : ${paths.configPath}`);
      console.log(`Database    : ${paths.dbPath}`);
      console.log(`Releases Dir: ${paths.releasesDir}`);
      console.log(`Review Mode : ${config.filing && config.filing.reviewMode ? 'ON (ICP Review)' : 'OFF (Full Public)'}`);
      console.log(`Admin Token : ${config.security.adminToken}`);
      console.log('=====================================================');
    })
    .catch((err) => {
      console.error('Failed to start DesktopMemo v3.0 server:', err);
      process.exit(1);
    });
}

module.exports = {
  createServer,
};
