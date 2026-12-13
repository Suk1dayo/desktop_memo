const fs = require('node:fs');
const path = require('node:path');
const crypto = require('node:crypto');

const ROOT_DIR = path.resolve(__dirname, '..');
const EXAMPLE_PROFILE_PATH = path.join(ROOT_DIR, 'site_profile.example.json');
const LEGACY_CONFIG_EXAMPLE_PATH = path.join(ROOT_DIR, 'config.example.json');

function isPlainObject(val) {
  return Boolean(val) && typeof val === 'object' && !Array.isArray(val);
}

function deepMerge(base, extra) {
  const out = isPlainObject(base) ? { ...base } : {};
  if (!isPlainObject(extra)) return out;
  for (const [k, v] of Object.entries(extra)) {
    if (isPlainObject(v) && isPlainObject(out[k])) {
      out[k] = deepMerge(out[k], v);
    } else if (v !== undefined) {
      out[k] = Array.isArray(v) ? [...v] : isPlainObject(v) ? deepMerge({}, v) : v;
    }
  }
  return out;
}

function atomicWriteJson(filePath, obj) {
  const dir = path.dirname(filePath);
  fs.mkdirSync(dir, { recursive: true });
  const tmpPath = `${filePath}.${process.pid}.${Date.now()}.tmp`;
  fs.writeFileSync(tmpPath, JSON.stringify(obj, null, 2) + '\n', 'utf8');
  fs.renameSync(tmpPath, filePath);
}

function parseBoolEnv(raw) {
  if (raw === undefined || raw === null || raw === '') return undefined;
  const s = String(raw).trim().toLowerCase();
  if (s === '1' || s === 'true' || s === 'yes' || s === 'on') return true;
  if (s === '0' || s === 'false' || s === 'no' || s === 'off') return false;
  return undefined;
}

function normalizeProfileShape(rawProfile) {
  const src = isPlainObject(rawProfile) ? rawProfile : {};
  const server = isPlainObject(src.server) ? src.server : {};
  return {
    host: server.host !== undefined ? server.host : (src.host || '0.0.0.0'),
    port: server.port !== undefined ? Number(server.port) : (src.port !== undefined ? Number(src.port) : 8780),
    publicBaseUrl: server.publicBaseUrl !== undefined ? server.publicBaseUrl : (src.publicBaseUrl || ''),
    trustProxy: server.trustProxy !== undefined ? Boolean(server.trustProxy) : (src.trustProxy !== undefined ? Boolean(src.trustProxy) : true),
    admin: deepMerge({
      emails: [],
      requirePasswordReauth: true,
      requireEmailOtp: false,
      adminSessionMinutes: 120,
    }, src.admin),
    filing: deepMerge({}, src.filing),
    smtp: deepMerge({}, src.smtp),
    wechatMini: deepMerge({
      enabled: false,
      appId: '',
      appSecret: '',
      loginPage: 'pages/qr-login/index',
      envVersion: 'release',
      checkPath: false,
    }, src.wechatMini),
    releases: deepMerge({}, src.releases),
    security: deepMerge({}, src.security),
  };
}

function serializeEditableProfile(cfg) {
  return {
    _说明: '只需修改此文件中的字段即可调整官网、备案、发信与管理员权限；密钥(JWT/AES)自动存放在 data/runtime_secrets.json。',
    server: {
      host: cfg.host || '0.0.0.0',
      port: Number(cfg.port || 8780),
      publicBaseUrl: cfg.publicBaseUrl || '',
      trustProxy: Boolean(cfg.trustProxy),
    },
    admin: {
      emails: Array.isArray(cfg.admin && cfg.admin.emails) ? cfg.admin.emails : [],
      requirePasswordReauth: cfg.admin ? cfg.admin.requirePasswordReauth !== false : true,
      requireEmailOtp: Boolean(cfg.admin && cfg.admin.requireEmailOtp),
      adminSessionMinutes: Number((cfg.admin && cfg.admin.adminSessionMinutes) || 120),
    },
    filing: cfg.filing || {},
    smtp: cfg.smtp || {},
    wechatMini: cfg.wechatMini || {
      enabled: false,
      appId: '',
      appSecret: '',
      loginPage: 'pages/qr-login/index',
      envVersion: 'release',
      checkPath: false,
    },
    releases: cfg.releases || {},
  };
}

function loadConfig(options = {}) {
  const dataDir = options.dataDir
    ? path.resolve(options.dataDir)
    : path.join(ROOT_DIR, 'data');
  const releasesDir = options.releasesDir
    ? path.resolve(options.releasesDir)
    : path.join(ROOT_DIR, 'releases');
  const publicDir = options.publicDir
    ? path.resolve(options.publicDir)
    : path.join(ROOT_DIR, 'public');

  const profilePath = options.profilePath
    ? path.resolve(options.profilePath)
    : (options.configPath ? path.resolve(options.configPath) : path.join(ROOT_DIR, 'site_profile.json'));
  const secretsPath = options.secretsPath
    ? path.resolve(options.secretsPath)
    : path.join(dataDir, 'runtime_secrets.json');
  const legacyServerConfigPath = path.join(dataDir, 'server_config.json');

  fs.mkdirSync(dataDir, { recursive: true });
  fs.mkdirSync(releasesDir, { recursive: true });

  let defaults = {};
  if (fs.existsSync(EXAMPLE_PROFILE_PATH)) {
    defaults = normalizeProfileShape(JSON.parse(fs.readFileSync(EXAMPLE_PROFILE_PATH, 'utf8')));
  } else if (fs.existsSync(LEGACY_CONFIG_EXAMPLE_PATH)) {
    defaults = normalizeProfileShape(JSON.parse(fs.readFileSync(LEGACY_CONFIG_EXAMPLE_PATH, 'utf8')));
  }

  let profileSaved = {};
  let profileExisted = false;
  if (fs.existsSync(profilePath)) {
    profileExisted = true;
    try {
      profileSaved = normalizeProfileShape(JSON.parse(fs.readFileSync(profilePath, 'utf8')));
    } catch (err) {
      throw new Error(`Invalid JSON in ${profilePath}: ${err.message}`);
    }
  } else if (fs.existsSync(legacyServerConfigPath) && !options.profilePath) {
    try {
      profileSaved = normalizeProfileShape(JSON.parse(fs.readFileSync(legacyServerConfigPath, 'utf8')));
    } catch {
      // Ignore corrupt legacy fallback
    }
  }

  let secretsSaved = {};
  let secretsExisted = false;
  if (fs.existsSync(secretsPath)) {
    secretsExisted = true;
    try {
      secretsSaved = JSON.parse(fs.readFileSync(secretsPath, 'utf8'));
    } catch {
      secretsSaved = {};
    }
  } else if (fs.existsSync(legacyServerConfigPath) && !options.secretsPath) {
    try {
      const legacy = JSON.parse(fs.readFileSync(legacyServerConfigPath, 'utf8'));
      if (legacy && isPlainObject(legacy.security)) {
        secretsSaved = legacy.security;
      }
    } catch {
      // Ignore
    }
  }

  let cfg = deepMerge(defaults, profileSaved);
  cfg.security = deepMerge(cfg.security || {}, secretsSaved);
  if (options.overrides) {
    cfg = deepMerge(cfg, normalizeProfileShape(options.overrides));
    if (options.overrides.security) {
      cfg.security = deepMerge(cfg.security, options.overrides.security);
    }
  }

  if (process.env.DM_HOST) cfg.host = process.env.DM_HOST.trim();
  if (process.env.DM_PORT !== undefined && process.env.DM_PORT !== '') {
    const p = Number(process.env.DM_PORT);
    if (Number.isInteger(p) && p >= 0 && p <= 65535) cfg.port = p;
  }
  if (process.env.DM_PUBLIC_BASE_URL) {
    cfg.publicBaseUrl = process.env.DM_PUBLIC_BASE_URL.trim().replace(/\/+$/, '');
  }
  const envReview = parseBoolEnv(process.env.DM_REVIEW_MODE);
  if (envReview !== undefined) {
    cfg.filing.reviewMode = envReview;
  }
  if (process.env.DM_ICP_NUMBER) {
    cfg.filing.icpNumber = process.env.DM_ICP_NUMBER.trim();
  }
  if (process.env.DM_ADMIN_TOKEN) {
    cfg.security.adminToken = process.env.DM_ADMIN_TOKEN.trim();
  }
  if (process.env.DM_ADMIN_EMAILS) {
    cfg.admin.emails = process.env.DM_ADMIN_EMAILS.split(',').map((s) => s.trim().toLowerCase()).filter(Boolean);
  }
  if (!cfg.wechatMini) cfg.wechatMini = {};
  if (process.env.DM_WECHAT_MINI_APPID) {
    cfg.wechatMini.appId = process.env.DM_WECHAT_MINI_APPID.trim();
  }
  if (process.env.DM_WECHAT_MINI_SECRET) {
    cfg.wechatMini.appSecret = process.env.DM_WECHAT_MINI_SECRET.trim();
  }

  let secretsGenerated = false;
  if (!cfg.security) cfg.security = {};
  if (!cfg.security.jwtSecret || String(cfg.security.jwtSecret).length < 32) {
    cfg.security.jwtSecret = crypto.randomBytes(32).toString('hex');
    secretsGenerated = true;
  }
  if (!cfg.security.masterKeyHex || !/^[0-9a-fA-F]{64}$/.test(String(cfg.security.masterKeyHex))) {
    cfg.security.masterKeyHex = crypto.randomBytes(32).toString('hex');
    secretsGenerated = true;
  }
  if (!cfg.security.adminToken || String(cfg.security.adminToken).length < 16) {
    cfg.security.adminToken = crypto.randomBytes(24).toString('hex');
    secretsGenerated = true;
  }
  if (!Number.isFinite(Number(cfg.security.tokenTtlDays)) || Number(cfg.security.tokenTtlDays) < 1) {
    cfg.security.tokenTtlDays = 30;
  }

  if (options.persistGenerated !== false) {
    if (!profileExisted) {
      atomicWriteJson(profilePath, serializeEditableProfile(cfg));
    }
    if (!secretsExisted || secretsGenerated) {
      atomicWriteJson(secretsPath, cfg.security);
    }
  }

  return {
    config: cfg,
    paths: {
      rootDir: ROOT_DIR,
      dataDir,
      releasesDir,
      publicDir,
      profilePath,
      configPath: profilePath,
      secretsPath,
      dbPath: options.dbPath ? path.resolve(options.dbPath) : path.join(dataDir, 'desktopmemo_cloud.sqlite'),
      attachmentsDir: path.join(dataDir, 'attachments'),
    },
  };
}

function saveProfile(profilePath, cfg) {
  atomicWriteJson(profilePath, serializeEditableProfile(cfg));
}

function saveConfig(profilePath, cfg) {
  saveProfile(profilePath, cfg);
}

function reloadProfileIfChanged(ctx) {
  if (!ctx || !ctx.paths || !ctx.paths.profilePath) return false;
  const now = Date.now();
  if (ctx._lastProfileStatCheck && now - ctx._lastProfileStatCheck < 1200) {
    return false;
  }
  ctx._lastProfileStatCheck = now;
  try {
    const profilePath = ctx.paths.profilePath;
    if (!fs.existsSync(profilePath)) return false;
    const stat = fs.statSync(profilePath);
    if (ctx._profileMtimeMs && stat.mtimeMs <= ctx._profileMtimeMs) {
      return false;
    }
    const raw = JSON.parse(fs.readFileSync(profilePath, 'utf8'));
    const shape = normalizeProfileShape(raw);
    ctx.config.host = shape.host || ctx.config.host;
    if (Number.isInteger(shape.port) && shape.port > 0) ctx.config.port = shape.port;
    ctx.config.publicBaseUrl = shape.publicBaseUrl !== undefined ? shape.publicBaseUrl : ctx.config.publicBaseUrl;
    ctx.config.trustProxy = shape.trustProxy !== undefined ? shape.trustProxy : ctx.config.trustProxy;
    ctx.config.admin = deepMerge(ctx.config.admin || {}, shape.admin);
    ctx.config.filing = deepMerge(ctx.config.filing || {}, shape.filing);
    ctx.config.smtp = deepMerge(ctx.config.smtp || {}, shape.smtp);
    ctx.config.wechatMini = deepMerge(ctx.config.wechatMini || {}, shape.wechatMini);
    ctx.config.releases = deepMerge(ctx.config.releases || {}, shape.releases);
    ctx._profileMtimeMs = stat.mtimeMs;
    return true;
  } catch {
    return false;
  }
}

module.exports = {
  ROOT_DIR,
  deepMerge,
  loadConfig,
  saveProfile,
  saveConfig,
  reloadProfileIfChanged,
};
