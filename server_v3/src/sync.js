const fs = require('node:fs');
const path = require('node:path');
const { encryptJson, decryptJson, sha256Hex } = require('./crypto');

const KEEP_EXISTING_SENTINEL = '__KEEP_EXISTING__';
const MAX_ATTACHMENT_BYTES = 15 * 1024 * 1024;

function createEmptyAppData() {
  return {
    SchemaVersion: 3,
    Tasks: [],
    StickyNotes: [],
    Timetable: {
      SemesterName: '',
      SemesterStartMondayIso: '',
      TotalWeeks: 20,
      SectionsPerDay: 0,
      ShowWeekends: true,
      ShowTimeOnCard: true,
      ShowLocationOnCard: true,
      ShowTeacherOnCard: false,
      RowMinHeight: 52,
      Courses: [],
      SectionTimes: [],
      LastSyncIso: '',
    },
  };
}

function createDefaultCloudConfig() {
  return {
    AiProviderPreset: 'deepseek_flash',
    AiBaseUrl: 'https://api.deepseek.com/v1',
    AiApiKey: '',
    AiModel: 'deepseek-flash',
    AiCustomInstruction: '',
    MisEnabled: false,
    MisUrl: '',
    ShowTodayCoursesInQuadrants: true,
    SortBy: 'ai',
    VoiceTriggerMode: 'toggle',
    VoiceAutoCommit: true,
    ReminderSoundEnabled: true,
    PanelTheme: 'claude_warm',
  };
}

function maskApiKey(rawKey) {
  const s = String(rawKey || '');
  if (!s) return '';
  if (s.length <= 8) return '*'.repeat(s.length);
  return `${s.slice(0, 4)}****${s.slice(-4)}`;
}

function itemTimestampMs(item) {
  if (!item || typeof item !== 'object') return 0;
  const candidate = item.UpdatedAtIso || item.CompletedAtIso || item.CreatedAtIso || '';
  if (!candidate) return 0;
  const parsed = Date.parse(String(candidate).replace(' ', 'T'));
  return Number.isFinite(parsed) ? parsed : 0;
}

function mergeTombstones(serverMap, clientMap) {
  const out = { ...(serverMap && typeof serverMap === 'object' ? serverMap : {}) };
  if (clientMap && typeof clientMap === 'object') {
    for (const [id, ts] of Object.entries(clientMap)) {
      if (!id) continue;
      const numericTs = Number(ts) || Date.now();
      if (!out[id] || numericTs > out[id]) {
        out[id] = numericTs;
      }
    }
  }
  return out;
}

function mergeNamedList(serverItems, clientItems, tombstones) {
  const map = new Map();
  const safeServer = Array.isArray(serverItems) ? serverItems : [];
  const safeClient = Array.isArray(clientItems) ? clientItems : [];

  for (const item of safeServer) {
    if (!item || !item.Id || tombstones[item.Id]) continue;
    map.set(item.Id, item);
  }

  for (const item of safeClient) {
    if (!item || !item.Id) continue;
    const deletedAt = tombstones[item.Id] || 0;
    const cTs = itemTimestampMs(item);
    if (deletedAt && deletedAt >= cTs) {
      map.delete(item.Id);
      continue;
    }
    const existing = map.get(item.Id);
    if (!existing) {
      map.set(item.Id, item);
      continue;
    }
    const sTs = itemTimestampMs(existing);
    // When timestamps tie or client supplies an edit after last sync, client wins on conflict
    if (cTs >= sTs) {
      map.set(item.Id, item);
    }
  }

  return Array.from(map.values());
}

function mergeTimetable(serverTt, clientTt, courseTombstones) {
  const base = createEmptyAppData().Timetable;
  const s = serverTt && typeof serverTt === 'object' ? serverTt : {};
  const c = clientTt && typeof clientTt === 'object' ? clientTt : {};

  return {
    ...base,
    ...s,
    ...c,
    TotalWeeks: Number(c.TotalWeeks || s.TotalWeeks || 20),
    SectionsPerDay: Number(c.SectionsPerDay !== undefined ? c.SectionsPerDay : (s.SectionsPerDay || 0)),
    RowMinHeight: Number(c.RowMinHeight || s.RowMinHeight || 52),
    SectionTimes: Array.isArray(c.SectionTimes) && c.SectionTimes.length > 0
      ? c.SectionTimes
      : (Array.isArray(s.SectionTimes) ? s.SectionTimes : []),
    Courses: mergeNamedList(s.Courses, c.Courses, courseTombstones),
    LastSyncIso: new Date().toISOString(),
  };
}

function normalizeSafeFileName(rawName) {
  const base = path.basename(String(rawName || '').trim());
  if (!base || base === '.' || base === '..') return '';
  if (!/^[A-Za-z0-9._\-\u4e00-\u9fa5 ()\[\]]{1,120}$/.test(base)) {
    return base.replace(/[^A-Za-z0-9._\-\u4e00-\u9fa5]/g, '_').slice(0, 120);
  }
  return base;
}

function sanitizeCloudConfigInput(input, existingConfig) {
  const defaults = createDefaultCloudConfig();
  const base = { ...defaults, ...(existingConfig || {}) };
  if (!input || typeof input !== 'object') return base;

  const allowedKeys = Object.keys(defaults);
  for (const key of allowedKeys) {
    if (input[key] === undefined) continue;
    if (key === 'AiApiKey') {
      if (input.AiApiKey === KEEP_EXISTING_SENTINEL) {
        continue;
      }
      base.AiApiKey = String(input.AiApiKey || '').trim().slice(0, 512);
    } else if (typeof defaults[key] === 'boolean') {
      base[key] = Boolean(input[key]);
    } else {
      base[key] = String(input[key] ?? '').trim().slice(0, 2000);
    }
  }
  return base;
}

function getOrInitSyncRow(ctx, userId) {
  let row = ctx.db.sqlite.prepare(
    'SELECT schema_version, sync_version, data_json, tombstones_json, updated_at FROM user_sync_state WHERE user_id = ?'
  ).get(userId);
  if (!row) {
    const empty = createEmptyAppData();
    const nowIso = new Date().toISOString();
    ctx.db.sqlite.prepare(`
      INSERT INTO user_sync_state (user_id, schema_version, sync_version, data_json, tombstones_json, updated_at)
      VALUES (?, 3, 1, ?, '{}', ?)
    `).run(userId, JSON.stringify(empty), nowIso);
    row = {
      schema_version: 3,
      sync_version: 1,
      data_json: JSON.stringify(empty),
      tombstones_json: '{}',
      updated_at: nowIso,
    };
  }
  return row;
}

function loadDecryptedCloudConfig(ctx, userId) {
  const row = ctx.db.sqlite.prepare(
    'SELECT ciphertext, iv, auth_tag, config_version, updated_at FROM user_cloud_config WHERE user_id = ?'
  ).get(userId);
  if (!row) {
    return {
      configVersion: 0,
      updatedAtIso: '',
      config: createDefaultCloudConfig(),
    };
  }
  const decrypted = decryptJson(row, ctx.config.security.masterKeyHex, userId);
  return {
    configVersion: row.config_version || 1,
    updatedAtIso: row.updated_at || '',
    config: { ...createDefaultCloudConfig(), ...decrypted },
  };
}

async function handleSyncRoute(req, res, ctx, pathname, query, readJsonBody, sendJson, getAuthUser) {
  if (!pathname.startsWith('/api/sync')) return false;

  const user = getAuthUser(req, ctx);
  if (!user) {
    sendJson(res, 401, { error: 'UNAUTHORIZED', message: '请先登录账号后再同步云端数据' });
    return true;
  }

  if (req.method === 'GET' && pathname === '/api/sync/state') {
    const row = getOrInitSyncRow(ctx, user.id);
    sendJson(res, 200, {
      ok: true,
      syncVersion: row.sync_version,
      schemaVersion: row.schema_version,
      updatedAtIso: row.updated_at,
      data: JSON.parse(row.data_json || '{}'),
      deletedIds: JSON.parse(row.tombstones_json || '{}'),
    });
    return true;
  }

  if (req.method === 'POST' && pathname === '/api/sync/merge') {
    const body = await readJsonBody(req, 12 * 1024 * 1024);
    const clientData = body.data && typeof body.data === 'object' ? body.data : {};
    const clientDeleted = body.deletedIds && typeof body.deletedIds === 'object' ? body.deletedIds : {};

    const result = ctx.db.withTransaction((sqlite) => {
      const existing = getOrInitSyncRow(ctx, user.id);
      const serverData = JSON.parse(existing.data_json || '{}');
      const serverDeleted = JSON.parse(existing.tombstones_json || '{}');

      const mergedDeleted = {
        Tasks: mergeTombstones(serverDeleted.Tasks, clientDeleted.Tasks),
        StickyNotes: mergeTombstones(serverDeleted.StickyNotes, clientDeleted.StickyNotes),
        Courses: mergeTombstones(serverDeleted.Courses, clientDeleted.Courses),
      };

      const mergedData = {
        SchemaVersion: Math.max(3, Number(clientData.SchemaVersion || serverData.SchemaVersion || 3)),
        Tasks: mergeNamedList(serverData.Tasks, clientData.Tasks, mergedDeleted.Tasks),
        StickyNotes: mergeNamedList(serverData.StickyNotes, clientData.StickyNotes, mergedDeleted.StickyNotes),
        Timetable: mergeTimetable(serverData.Timetable, clientData.Timetable, mergedDeleted.Courses),
      };

      const nextVersion = (Number(existing.sync_version) || 0) + 1;
      const nowIso = new Date().toISOString();

      sqlite.prepare(`
        UPDATE user_sync_state
        SET schema_version = ?, sync_version = ?, data_json = ?, tombstones_json = ?, updated_at = ?
        WHERE user_id = ?
      `).run(
        mergedData.SchemaVersion,
        nextVersion,
        JSON.stringify(mergedData),
        JSON.stringify(mergedDeleted),
        nowIso,
        user.id
      );

      return {
        syncVersion: nextVersion,
        schemaVersion: mergedData.SchemaVersion,
        updatedAtIso: nowIso,
        data: mergedData,
        deletedIds: mergedDeleted,
      };
    });

    sendJson(res, 200, { ok: true, ...result });
    return true;
  }

  if (req.method === 'GET' && pathname === '/api/sync/config') {
    const loaded = loadDecryptedCloudConfig(ctx, user.id);
    const maskedMode = query.get('masked') === '1';
    const rawKey = loaded.config.AiApiKey || '';
    const outConfig = maskedMode
      ? { ...loaded.config, AiApiKey: rawKey ? KEEP_EXISTING_SENTINEL : '' }
      : loaded.config;

    sendJson(res, 200, {
      ok: true,
      configVersion: loaded.configVersion,
      updatedAtIso: loaded.updatedAtIso,
      hasApiKey: Boolean(rawKey),
      maskedApiKey: maskApiKey(rawKey),
      config: outConfig,
    });
    return true;
  }

  if (req.method === 'PUT' && pathname === '/api/sync/config') {
    const body = await readJsonBody(req);
    const incoming = body.config && typeof body.config === 'object' ? body.config : body;
    const current = loadDecryptedCloudConfig(ctx, user.id);
    const nextConfig = sanitizeCloudConfigInput(incoming, current.config);
    const encrypted = encryptJson(nextConfig, ctx.config.security.masterKeyHex, user.id);
    const nextVersion = (current.configVersion || 0) + 1;
    const nowIso = new Date().toISOString();

    ctx.db.sqlite.prepare(`
      INSERT INTO user_cloud_config (user_id, ciphertext, iv, auth_tag, config_version, updated_at)
      VALUES (?, ?, ?, ?, ?, ?)
      ON CONFLICT(user_id) DO UPDATE SET
        ciphertext = excluded.ciphertext,
        iv = excluded.iv,
        auth_tag = excluded.auth_tag,
        config_version = excluded.config_version,
        updated_at = excluded.updated_at
    `).run(user.id, encrypted.ciphertext, encrypted.iv, encrypted.authTag, nextVersion, nowIso);

    sendJson(res, 200, {
      ok: true,
      configVersion: nextVersion,
      updatedAtIso: nowIso,
      hasApiKey: Boolean(nextConfig.AiApiKey),
      maskedApiKey: maskApiKey(nextConfig.AiApiKey),
    });
    return true;
  }

  if (req.method === 'GET' && pathname === '/api/sync/attachments') {
    const rows = ctx.db.sqlite.prepare(
      'SELECT file_name, mime_type, file_size, sha256, created_at FROM user_attachments WHERE user_id = ? ORDER BY created_at DESC'
    ).all(user.id);
    sendJson(res, 200, { ok: true, files: rows });
    return true;
  }

  if (req.method === 'POST' && pathname === '/api/sync/attachments') {
    const body = await readJsonBody(req, 22 * 1024 * 1024);
    const safeName = normalizeSafeFileName(body.fileName);
    if (!safeName) {
      sendJson(res, 400, { error: 'INVALID_FILE_NAME', message: '文件名不合法' });
      return true;
    }
    const rawB64 = String(body.dataBase64 || '');
    const cleanB64 = rawB64.includes(',') ? rawB64.split(',').pop() : rawB64;
    const buffer = Buffer.from(cleanB64, 'base64');
    if (buffer.length === 0 || buffer.length > MAX_ATTACHMENT_BYTES) {
      sendJson(res, 400, { error: 'INVALID_FILE_SIZE', message: '附件大小需在 1B 到 15MB 之间' });
      return true;
    }
    const mimeType = String(body.mimeType || 'application/octet-stream').slice(0, 120);
    const userDir = path.join(ctx.paths.attachmentsDir, user.id);
    fs.mkdirSync(userDir, { recursive: true });
    const targetPath = path.join(userDir, safeName);
    fs.writeFileSync(targetPath, buffer);

    const hash = sha256Hex(buffer);
    const nowIso = new Date().toISOString();
    ctx.db.sqlite.prepare(`
      INSERT INTO user_attachments (user_id, file_name, mime_type, file_size, sha256, created_at)
      VALUES (?, ?, ?, ?, ?, ?)
      ON CONFLICT(user_id, file_name) DO UPDATE SET
        mime_type = excluded.mime_type,
        file_size = excluded.file_size,
        sha256 = excluded.sha256,
        created_at = excluded.created_at
    `).run(user.id, safeName, mimeType, buffer.length, hash, nowIso);

    sendJson(res, 201, {
      ok: true,
      fileName: safeName,
      mimeType,
      fileSize: buffer.length,
      sha256: hash,
      createdAt: nowIso,
    });
    return true;
  }

  if (pathname.startsWith('/api/sync/attachments/')) {
    let rawName;
    try {
      rawName = decodeURIComponent(pathname.slice('/api/sync/attachments/'.length));
    } catch {
      sendJson(res, 400, { error: 'BAD_FILENAME', message: '文件名编码错误' });
      return true;
    }
    const safeName = normalizeSafeFileName(rawName);
    if (!safeName || safeName !== rawName) {
      sendJson(res, 400, { error: 'BAD_FILENAME', message: '非法文件名' });
      return true;
    }

    const row = ctx.db.sqlite.prepare(
      'SELECT file_name, mime_type, file_size FROM user_attachments WHERE user_id = ? AND file_name = ?'
    ).get(user.id, safeName);
    const filePath = path.join(ctx.paths.attachmentsDir, user.id, safeName);

    if (req.method === 'GET') {
      if (!row || !fs.existsSync(filePath)) {
        sendJson(res, 404, { error: 'NOT_FOUND', message: '附件不存在' });
        return true;
      }
      res.writeHead(200, {
        'Content-Type': row.mime_type || 'application/octet-stream',
        'Content-Length': String(row.file_size),
        'Content-Disposition': `attachment; filename*=UTF-8''${encodeURIComponent(safeName)}`,
      });
      fs.createReadStream(filePath).pipe(res);
      return true;
    }

    if (req.method === 'DELETE') {
      ctx.db.sqlite.prepare('DELETE FROM user_attachments WHERE user_id = ? AND file_name = ?').run(user.id, safeName);
      fs.rmSync(filePath, { force: true });
      sendJson(res, 200, { ok: true });
      return true;
    }
  }

  if (req.method === 'GET' && pathname === '/api/sync/export') {
    const syncRow = getOrInitSyncRow(ctx, user.id);
    const includeConfig = query.get('includeConfig') === '1';
    const exportPayload = {
      exportedAt: new Date().toISOString(),
      account: { id: user.id, email: user.email, nickname: user.nickname },
      syncVersion: syncRow.sync_version,
      data: JSON.parse(syncRow.data_json || '{}'),
    };
    if (includeConfig) {
      exportPayload.cloudConfig = loadDecryptedCloudConfig(ctx, user.id).config;
    }
    const jsonBuf = Buffer.from(JSON.stringify(exportPayload, null, 2), 'utf8');
    const dayStamp = new Date().toISOString().slice(0, 10).replace(/-/g, '');
    res.writeHead(200, {
      'Content-Type': 'application/json; charset=utf-8',
      'Content-Length': String(jsonBuf.length),
      'Content-Disposition': `attachment; filename="desktopmemo-backup-${dayStamp}.json"`,
    });
    res.end(jsonBuf);
    return true;
  }

  return false;
}

module.exports = {
  KEEP_EXISTING_SENTINEL,
  createEmptyAppData,
  createDefaultCloudConfig,
  getOrInitSyncRow,
  loadDecryptedCloudConfig,
  handleSyncRoute,
};
