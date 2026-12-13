const fs = require('node:fs');
const path = require('node:path');
const crypto = require('node:crypto');
const { sha256File } = require('./crypto');
const { saveProfile } = require('./config');
const { isAdminRequestAuthorized, logAdminAudit } = require('./auth');

const SAFE_FILE_RE = /^[A-Za-z0-9._-]+$/;
const MAX_UPLOAD_BYTES = 100 * 1024 * 1024;

const LOCAL_FILE_MAP = [
  { fileName: 'DesktopMemoSetup.exe', platform: 'windows_setup', label: 'Windows 安装包 (推荐)' },
  { fileName: 'DesktopMemo.exe', platform: 'windows_portable', label: 'Windows 绿色便携版' },
  { fileName: 'DesktopMemoServer.exe', platform: 'windows_server', label: 'Windows 局域网同步端' },
];

function parseVersionTokens(v) {
  const cleaned = String(v || '0').trim().replace(/^[vV]/, '');
  const m = cleaned.match(/^(\d+(?:\.\d+)*)(?:[._-]?(alpha|beta|rc)[._-]?(\d*))?(?:[\s._-]+([A-Za-z0-9._-]+))?(.*)$/i);
  if (!m) {
    return { nums: [0, 0, 0], preType: '', preNum: 0, extra: cleaned.toLowerCase() };
  }
  const nums = m[1].split('.').map((n) => parseInt(n, 10) || 0);
  while (nums.length < 3) nums.push(0);
  const preType = m[2] ? m[2].toLowerCase() : '';
  const preNum = m[3] ? (parseInt(m[3], 10) || 0) : 0;
  const extra = (m[4] || m[5] || '').trim().toLowerCase();
  return { nums, preType, preNum, extra };
}

function normalizeVersion(v) {
  const t = parseVersionTokens(v);
  const base = t.nums.join('.');
  const pre = t.preType ? `-${t.preType}.${t.preNum}` : '';
  return t.extra ? `${base}${pre}+${t.extra}` : `${base}${pre}`;
}

function preRank(preType) {
  if (!preType) return 3;
  if (preType === 'rc') return 2;
  if (preType === 'beta') return 1;
  return 0; // alpha
}

function extraRank(extra) {
  if (!extra) return 0;
  if (extra === 'fix' || extra === 'fixed' || extra === 'hotfix' || extra === 'patch') return 1;
  return 2;
}

function compareVersions(a, b) {
  const pa = parseVersionTokens(a);
  const pb = parseVersionTokens(b);
  const len = Math.max(pa.nums.length, pb.nums.length);
  for (let i = 0; i < len; i++) {
    const va = pa.nums[i] || 0;
    const vb = pb.nums[i] || 0;
    if (va > vb) return 1;
    if (va < vb) return -1;
  }
  const ra = preRank(pa.preType);
  const rb = preRank(pb.preType);
  if (ra > rb) return 1;
  if (ra < rb) return -1;
  if (pa.preNum > pb.preNum) return 1;
  if (pa.preNum < pb.preNum) return -1;
  const ea = extraRank(pa.extra);
  const eb = extraRank(pb.extra);
  if (ea > eb) return 1;
  if (ea < eb) return -1;
  if (pa.extra !== pb.extra) return pa.extra > pb.extra ? 1 : -1;
  return 0;
}

function inferPublicBaseUrl(req, ctx) {
  if (ctx.config.publicBaseUrl) {
    return ctx.config.publicBaseUrl.replace(/\/+$/, '');
  }
  const host = (ctx.config.trustProxy && req.headers['x-forwarded-host'])
    ? String(req.headers['x-forwarded-host']).split(',')[0].trim()
    : String(req.headers.host || '127.0.0.1');
  const proto = (ctx.config.trustProxy && req.headers['x-forwarded-proto'])
    ? String(req.headers['x-forwarded-proto']).split(',')[0].trim()
    : ((req.socket && req.socket.encrypted) ? 'https' : 'http');
  return `${proto}://${host}`;
}

function decodeBase64Header(val) {
  if (!val) return '';
  try {
    return Buffer.from(String(val).trim(), 'base64').toString('utf8');
  } catch {
    return '';
  }
}

async function streamUploadToFile(req, destTmpPath, maxBytes) {
  return new Promise((resolve, reject) => {
    const out = fs.createWriteStream(destTmpPath);
    const hash = crypto.createHash('sha256');
    let total = 0;
    let settled = false;

    function fail(err) {
      if (settled) return;
      settled = true;
      out.destroy();
      try { fs.rmSync(destTmpPath, { force: true }); } catch {}
      reject(err);
    }

    req.on('data', (chunk) => {
      if (settled) return;
      total += chunk.length;
      if (total > maxBytes) {
        const err = new Error('上传文件超过 100MB 限制');
        err.statusCode = 413;
        fail(err);
        req.destroy();
        return;
      }
      hash.update(chunk);
      if (!out.write(chunk)) {
        req.pause();
        out.once('drain', () => req.resume());
      }
    });

    req.on('end', () => {
      if (settled) return;
      out.end(() => {
        if (settled) return;
        if (total === 0) {
          const err = new Error('上传文件内容不能为空');
          err.statusCode = 400;
          fail(err);
          return;
        }
        settled = true;
        resolve({ fileSize: total, sha256: hash.digest('hex') });
      });
    });

    req.on('error', fail);
    out.on('error', fail);
  });
}

function createReleaseManager() {
  const hashCache = new Map();

  function getLocalFileMeta(releasesDir, fileName) {
    const fullPath = path.join(releasesDir, fileName);
    if (!fs.existsSync(fullPath)) return null;
    const stat = fs.statSync(fullPath);
    if (!stat.isFile()) return null;
    const cached = hashCache.get(fullPath);
    if (cached && cached.mtimeMs === stat.mtimeMs && cached.size === stat.size) {
      return cached;
    }
    const sha256 = sha256File(fullPath);
    const meta = {
      fileName,
      fileSize: stat.size,
      mtimeMs: stat.mtimeMs,
      mtimeIso: stat.mtime.toISOString(),
      sha256,
    };
    hashCache.set(fullPath, meta);
    return meta;
  }

  function buildLatestPayload(req, ctx) {
    const baseUrl = inferPublicBaseUrl(req, ctx);
    const relCfg = ctx.config.releases || {};
    const byPlatform = new Map();

    const fallbacks = Array.isArray(relCfg.fallbackDownloads) ? relCfg.fallbackDownloads : [];
    for (const item of fallbacks) {
      if (!item || !item.platform) continue;
      byPlatform.set(item.platform, {
        platform: item.platform,
        label: item.label || item.platform,
        version: item.version || relCfg.latestVersion || '2.11',
        changelog: item.changelog || relCfg.releaseNotes || '',
        fileName: item.fileName || '',
        downloadUrl: item.downloadUrl || '',
        sha256: item.sha256 || '',
        fileSize: Number(item.fileSize) || 0,
        available: Boolean(item.available && (item.downloadUrl || item.fileName)),
        isMandatory: Boolean(item.isMandatory),
        publishedAt: item.publishedAt || relCfg.publishedAt || '',
        note: item.note || '',
        source: 'config',
      });
    }

    for (const entry of LOCAL_FILE_MAP) {
      const local = getLocalFileMeta(ctx.paths.releasesDir, entry.fileName);
      if (local) {
        const prev = byPlatform.get(entry.platform) || {};
        byPlatform.set(entry.platform, {
          ...prev,
          platform: entry.platform,
          label: prev.label || entry.label,
          version: relCfg.latestVersion || prev.version || '2.11',
          changelog: prev.changelog || relCfg.releaseNotes || '',
          fileName: local.fileName,
          downloadUrl: `${baseUrl}/downloads/${encodeURIComponent(local.fileName)}`,
          sha256: local.sha256,
          fileSize: local.fileSize,
          available: true,
          publishedAt: local.mtimeIso,
          source: 'local_file',
        });
      }
    }

    const dbRows = ctx.db.sqlite.prepare(
      'SELECT * FROM releases WHERE is_latest = 1 ORDER BY id DESC'
    ).all();
    const seenDbPlatforms = new Set();
    for (const row of dbRows) {
      if (seenDbPlatforms.has(row.platform)) continue;
      seenDbPlatforms.add(row.platform);

      let url = row.download_url || '';
      let sha = row.sha256 || '';
      let size = Number(row.file_size) || 0;
      if (row.file_name) {
        const local = getLocalFileMeta(ctx.paths.releasesDir, row.file_name);
        if (local) {
          if (!url) url = `${baseUrl}/downloads/${encodeURIComponent(local.fileName)}`;
          if (!sha) sha = local.sha256;
          if (!size) size = local.fileSize;
        }
      }
      const prev = byPlatform.get(row.platform) || {};
      byPlatform.set(row.platform, {
        ...prev,
        platform: row.platform,
        label: row.label || prev.label || row.platform,
        version: row.version,
        changelog: row.changelog || prev.changelog || '',
        fileName: row.file_name || prev.fileName || '',
        downloadUrl: url || prev.downloadUrl || '',
        sha256: sha,
        fileSize: size,
        available: Boolean(url),
        isMandatory: Boolean(row.is_mandatory),
        publishedAt: row.published_at,
        note: prev.note || row.changelog || '',
        source: 'database',
      });
    }

    const platforms = Array.from(byPlatform.values());
    let overallLatest = relCfg.latestVersion || '2.11';
    for (const p of platforms) {
      if (p.available && compareVersions(p.version, overallLatest) > 0) {
        overallLatest = p.version;
      }
    }

    return {
      latestVersion: overallLatest,
      githubReleasesUrl: relCfg.githubReleasesUrl || 'https://github.com/Suk1dayo/desktop_memo/releases',
      releaseNotes: relCfg.releaseNotes || '',
      publishedAt: relCfg.publishedAt || new Date().toISOString(),
      platforms,
    };
  }

  return {
    getLocalFileMeta,
    buildLatestPayload,
  };
}

async function handleReleaseAndAdminRoute(req, res, ctx, pathname, query, readJsonBody, sendJson, getClientIp) {
  if (req.method === 'GET' && pathname === '/api/releases/latest') {
    const payload = ctx.releaseManager.buildLatestPayload(req, ctx);
    const reqPlatform = (query.get('platform') || '').trim();
    const currentVersion = (query.get('currentVersion') || '').trim();

    if (reqPlatform) {
      const target = payload.platforms.find((p) => p.platform === reqPlatform) || null;
      const versionDiffers = Boolean(
        target &&
        target.available &&
        currentVersion &&
        normalizeVersion(target.version) !== normalizeVersion(currentVersion)
      );
      const isNewer = Boolean(target && currentVersion && compareVersions(target.version, currentVersion) > 0);
      sendJson(res, 200, {
        ok: true,
        ...payload,
        platform: reqPlatform,
        currentVersion,
        hasUpdate: versionDiffers,
        isNewer,
        updateInfo: target,
      });
      return true;
    }

    sendJson(res, 200, { ok: true, ...payload });
    return true;
  }

  if (req.method === 'GET' && pathname === '/api/releases') {
    const rows = ctx.db.sqlite.prepare(
      'SELECT id, platform, version, label, changelog, file_name, download_url, sha256, file_size, is_mandatory, is_latest, published_at FROM releases ORDER BY id DESC LIMIT 50'
    ).all();
    sendJson(res, 200, { ok: true, releases: rows });
    return true;
  }

  if (req.method === 'GET' && pathname.startsWith('/downloads/')) {
    let rawName;
    try {
      rawName = decodeURIComponent(pathname.slice('/downloads/'.length));
    } catch {
      sendJson(res, 400, { error: 'BAD_FILENAME', message: '下载文件名编码不合法' });
      return true;
    }
    if (!SAFE_FILE_RE.test(rawName) || rawName.includes('..')) {
      sendJson(res, 400, { error: 'BAD_FILENAME', message: '非法下载路径' });
      return true;
    }

    const baseDir = path.resolve(ctx.paths.releasesDir);
    const fullPath = path.resolve(baseDir, rawName);
    if (!fullPath.startsWith(baseDir + path.sep) || !fs.existsSync(fullPath)) {
      sendJson(res, 404, { error: 'NOT_FOUND', message: '未找到请求的安装包文件' });
      return true;
    }
    const meta = ctx.releaseManager.getLocalFileMeta(baseDir, rawName);
    if (!meta) {
      sendJson(res, 404, { error: 'NOT_FOUND', message: '未找到请求的安装包文件' });
      return true;
    }

    res.writeHead(200, {
      'Content-Type': 'application/octet-stream',
      'Content-Length': String(meta.fileSize),
      'Content-Disposition': `attachment; filename="${rawName}"`,
      'Cache-Control': 'public, max-age=300',
      'X-File-SHA256': meta.sha256,
    });
    fs.createReadStream(fullPath).pipe(res);
    return true;
  }

  if (req.method === 'POST' && pathname === '/api/admin/releases/upload') {
    const authCheck = isAdminRequestAuthorized(req, ctx, { requireCsrf: true });
    if (!authCheck.ok) {
      req.resume();
      sendJson(res, authCheck.status, { error: authCheck.error, message: authCheck.message });
      return true;
    }

    const platform = String(req.headers['x-platform'] || 'windows_setup').trim();
    const version = String(req.headers['x-version'] || '').trim();
    const rawFileName = String(req.headers['x-file-name'] || 'DesktopMemoSetup.exe').trim();
    const label = decodeBase64Header(req.headers['x-label-b64']) || (platform === 'windows_setup' ? 'Windows 安装包 (推荐)' : platform);
    const changelog = decodeBase64Header(req.headers['x-changelog-b64']) || '';
    const isMandatory = String(req.headers['x-mandatory'] || '') === '1' ? 1 : 0;

    if (!version || version.length > 40) {
      sendJson(res, 400, { error: 'INVALID_VERSION', message: '请填写有效的版本号' });
      return true;
    }
    const safeFileName = path.basename(rawFileName).replace(/[^A-Za-z0-9._-]/g, '_');
    if (!safeFileName || !SAFE_FILE_RE.test(safeFileName) || safeFileName.includes('..')) {
      sendJson(res, 400, { error: 'BAD_FILENAME', message: '安装包文件名只能包含字母、数字、点与下划线' });
      return true;
    }

    fs.mkdirSync(ctx.paths.releasesDir, { recursive: true });
    const finalPath = path.join(ctx.paths.releasesDir, safeFileName);
    const tmpPath = `${finalPath}.${process.pid}.${Date.now()}.upload.tmp`;
    const uploaded = await streamUploadToFile(req, tmpPath, MAX_UPLOAD_BYTES);
    fs.renameSync(tmpPath, finalPath);

    const baseUrl = inferPublicBaseUrl(req, ctx);
    const downloadUrl = `${baseUrl}/downloads/${encodeURIComponent(safeFileName)}`;
    const publishedAt = new Date().toISOString();

    const rowId = ctx.db.withTransaction((sqlite) => {
      sqlite.prepare('UPDATE releases SET is_latest = 0 WHERE platform = ?').run(platform);
      const resInsert = sqlite.prepare(`
        INSERT INTO releases (platform, version, label, changelog, file_name, download_url, sha256, file_size, is_mandatory, is_latest, published_at)
        VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, 1, ?)
      `).run(platform, version, label, changelog, safeFileName, downloadUrl, uploaded.sha256, uploaded.fileSize, isMandatory, publishedAt);
      return Number(resInsert.lastInsertRowid);
    });

    if (!ctx.config.releases) ctx.config.releases = {};
    ctx.config.releases.latestVersion = version;
    if (changelog) ctx.config.releases.releaseNotes = changelog;
    ctx.config.releases.publishedAt = publishedAt;
    saveProfile(ctx.paths.profilePath, ctx.config);

    logAdminAudit(ctx, {
      actorEmail: authCheck.actorEmail,
      action: 'UPLOAD_RELEASE',
      detail: `${platform} ${version} (${safeFileName}, ${uploaded.fileSize}B)`,
      ip: getClientIp ? getClientIp(req) : '',
    });

    sendJson(res, 201, {
      ok: true,
      id: rowId,
      platform,
      version,
      fileName: safeFileName,
      downloadUrl,
      sha256: uploaded.sha256,
      fileSize: uploaded.fileSize,
      publishedAt,
    });
    return true;
  }

  if (req.method === 'POST' && pathname === '/api/admin/releases') {
    const authCheck = isAdminRequestAuthorized(req, ctx, { requireCsrf: true });
    if (!authCheck.ok) {
      sendJson(res, authCheck.status, { error: authCheck.error, message: authCheck.message });
      return true;
    }
    const body = await readJsonBody(req);
    const platform = String(body.platform || '').trim();
    const version = String(body.version || '').trim();
    if (!platform || !version) {
      sendJson(res, 400, { error: 'INVALID_RELEASE', message: 'platform 与 version 均为必填项' });
      return true;
    }
    const label = String(body.label || platform).trim();
    const changelog = String(body.changelog || '').trim();
    const fileName = String(body.fileName || '').trim();
    const downloadUrl = String(body.downloadUrl || '').trim();
    let sha256 = String(body.sha256 || '').trim();
    let fileSize = Number(body.fileSize) || 0;
    const isMandatory = body.isMandatory ? 1 : 0;
    const isLatest = body.isLatest === false ? 0 : 1;
    const publishedAt = String(body.publishedAt || new Date().toISOString());

    if (fileName && SAFE_FILE_RE.test(fileName)) {
      const local = ctx.releaseManager.getLocalFileMeta(ctx.paths.releasesDir, fileName);
      if (local) {
        if (!sha256) sha256 = local.sha256;
        if (!fileSize) fileSize = local.fileSize;
      }
    }

    const rowId = ctx.db.withTransaction((sqlite) => {
      if (isLatest) {
        sqlite.prepare('UPDATE releases SET is_latest = 0 WHERE platform = ?').run(platform);
      }
      const resInsert = sqlite.prepare(`
        INSERT INTO releases (platform, version, label, changelog, file_name, download_url, sha256, file_size, is_mandatory, is_latest, published_at)
        VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?)
      `).run(platform, version, label, changelog, fileName, downloadUrl, sha256, fileSize, isMandatory, isLatest, publishedAt);
      return Number(resInsert.lastInsertRowid);
    });

    logAdminAudit(ctx, {
      actorEmail: authCheck.actorEmail,
      action: 'REGISTER_RELEASE',
      detail: `${platform} ${version}`,
      ip: getClientIp ? getClientIp(req) : '',
    });

    sendJson(res, 201, {
      ok: true,
      id: rowId,
      platform,
      version,
      sha256,
      fileSize,
    });
    return true;
  }

  if (req.method === 'DELETE' && pathname.startsWith('/api/admin/releases/')) {
    const authCheck = isAdminRequestAuthorized(req, ctx, { requireCsrf: true });
    if (!authCheck.ok) {
      sendJson(res, authCheck.status, { error: authCheck.error, message: authCheck.message });
      return true;
    }
    const id = parseInt(pathname.slice('/api/admin/releases/'.length), 10);
    if (!Number.isInteger(id) || id < 1) {
      sendJson(res, 400, { error: 'INVALID_ID', message: '发布记录 ID 不合法' });
      return true;
    }
    ctx.db.sqlite.prepare('DELETE FROM releases WHERE id = ?').run(id);
    logAdminAudit(ctx, {
      actorEmail: authCheck.actorEmail,
      action: 'DELETE_RELEASE',
      detail: `id=${id}`,
      ip: getClientIp ? getClientIp(req) : '',
    });
    sendJson(res, 200, { ok: true });
    return true;
  }

  if (req.method === 'PUT' && pathname === '/api/admin/filing') {
    const authCheck = isAdminRequestAuthorized(req, ctx, { requireCsrf: true });
    if (!authCheck.ok) {
      sendJson(res, authCheck.status, { error: authCheck.error, message: authCheck.message });
      return true;
    }
    const body = await readJsonBody(req);
    const allowed = [
      'reviewMode',
      'siteName',
      'siteSubtitle',
      'ownerName',
      'contactEmail',
      'icpNumber',
      'icpUrl',
      'isSampleIcp',
      'psbNumber',
      'psbCode',
      'psbUrl',
      'copyrightYear',
    ];
    if (!ctx.config.filing) ctx.config.filing = {};
    for (const k of allowed) {
      if (body[k] === undefined) continue;
      if (k === 'reviewMode' || k === 'isSampleIcp') {
        ctx.config.filing[k] = Boolean(body[k]);
      } else {
        ctx.config.filing[k] = String(body[k] ?? '').trim();
      }
    }
    saveProfile(ctx.paths.profilePath, ctx.config);
    logAdminAudit(ctx, {
      actorEmail: authCheck.actorEmail,
      action: 'UPDATE_FILING',
      detail: `reviewMode=${Boolean(ctx.config.filing.reviewMode)} icp=${ctx.config.filing.icpNumber || ''}`,
      ip: getClientIp ? getClientIp(req) : '',
    });
    sendJson(res, 200, { ok: true, filing: ctx.config.filing });
    return true;
  }

  return false;
}

module.exports = {
  normalizeVersion,
  compareVersions,
  createReleaseManager,
  handleReleaseAndAdminRoute,
};
