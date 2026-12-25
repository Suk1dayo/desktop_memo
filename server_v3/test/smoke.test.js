const assert = require('node:assert/strict');
const fs = require('node:fs');
const os = require('node:os');
const path = require('node:path');
const crypto = require('node:crypto');
const http = require('node:http');
const net = require('node:net');
const { createServer } = require('../src/index');
const { compareVersions, normalizeVersion } = require('../src/releases');
const { sendSmtpRaw } = require('../src/smtp');
const { ENVELOPE_MARKER } = require('../src/crypto');
const { migratePlaintextStorageToEncrypted } = require('../src/sync');

async function jsonReq(baseUrl, pathname, options = {}) {
  const headers = { ...(options.headers || {}) };
  if (options.body && typeof options.body === 'object' && !Buffer.isBuffer(options.body)) {
    headers['Content-Type'] = 'application/json';
    options.body = JSON.stringify(options.body);
  }
  const res = await fetch(`${baseUrl}${pathname}`, { ...options, headers });
  const text = await res.text();
  let json = null;
  try {
    json = text ? JSON.parse(text) : null;
  } catch {
    json = null;
  }
  return { status: res.status, headers: res.headers, text, json };
}

async function runTests() {
  const tmpRoot = fs.mkdtempSync(path.join(os.tmpdir(), 'dm-v3-test-'));
  const profilePath = path.join(tmpRoot, 'site_profile.json');
  const dataDir = path.join(tmpRoot, 'data');
  const releasesDir = path.join(tmpRoot, 'releases');
  fs.mkdirSync(releasesDir, { recursive: true });

  // Place a fake Windows installer in releasesDir for auto-detection + download test
  const sampleInstallerName = 'DesktopMemoSetup.exe';
  const sampleInstallerBytes = Buffer.from('DM_TEST_SETUP_BINARY_V3_CONTENT_' + Date.now(), 'utf8');
  const expectedSha256 = crypto.createHash('sha256').update(sampleInstallerBytes).digest('hex');
  fs.writeFileSync(path.join(releasesDir, sampleInstallerName), sampleInstallerBytes);

  const capturedCaptchas = new Map();
  const capturedEmails = [];

  const app = await createServer({
    host: '127.0.0.1',
    port: 0,
    profilePath,
    dataDir,
    releasesDir,
    overrides: {
      admin: { emails: ['admin@example.com'], requirePasswordReauth: true, requireEmailOtp: false },
      security: { allowDevCodeInConsole: false },
    },
    hooks: {
      onCaptchaCreated: ({ captchaId, code }) => {
        capturedCaptchas.set(captchaId, code);
      },
      onEmailCode: (entry) => {
        capturedEmails.push(entry);
      },
      wechatClient: {
        getUnlimitedQr: async () => Buffer.from(
          'iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==',
          'base64'
        ),
        code2Session: async (jsCode) => {
          if (jsCode === 'code-alice') return { openid: 'wx-openid-alice', unionid: 'wx-union-alice' };
          if (jsCode === 'code-bob') return { openid: 'wx-openid-bob', unionid: '' };
          return null;
        },
      },
    },
  });

  const baseUrl = app.baseUrl;
  let passed = 0;

  try {
    // 1. Version comparison unit assertions (including V3beta1 pre-release)
    assert.equal(compareVersions('3.0.0', 'V3beta1'), 1);
    assert.equal(compareVersions('V3beta2', 'V3beta1'), 1);
    assert.equal(compareVersions('V3Beta1 Fixed', 'V3beta1'), 1);
    assert.equal(compareVersions('V3beta2', 'V3Beta1 Fixed'), 1);
    assert.equal(compareVersions('V3beta1', '2.11'), 1);
    assert.equal(normalizeVersion('v3beta1'), normalizeVersion('V3beta1'));
    assert.equal(normalizeVersion('v3beta1 fixed'), normalizeVersion('V3Beta1 Fixed'));
    assert.equal(compareVersions('v2.11', '2.11.0'), 0);
    assert.ok(fs.existsSync(profilePath), 'site_profile.json must exist separately');
    assert.ok(fs.existsSync(path.join(dataDir, 'runtime_secrets.json')), 'runtime_secrets.json must exist inside data/');
    const profileDisk = JSON.parse(fs.readFileSync(profilePath, 'utf8'));
    assert.ok(!profileDisk.security, 'site_profile.json must NOT store runtime secrets');
    passed++;

    // 2. Static HTML pages, CSS, JS, Logo images, and security headers
    for (const p of ['/', '/download', '/admin', '/privacy', '/terms', '/styles.css', '/theme-fx.js', '/app.js', '/admin.js']) {
      const r = await fetch(`${baseUrl}${p}`);
      assert.equal(r.status, 200, `Expected 200 on ${p}`);
      assert.equal(r.headers.get('x-content-type-options'), 'nosniff');
      assert.equal(r.headers.get('x-frame-options'), 'DENY');
    }
    for (const imgPath of ['/logo.png', '/favicon.png']) {
      const imgRes = await fetch(`${baseUrl}${imgPath}`);
      assert.equal(imgRes.status, 200, `Expected 200 on ${imgPath}`);
      assert.equal(imgRes.headers.get('content-type'), 'image/png');
    }

    const homeHtml = await (await fetch(`${baseUrl}/`)).text();
    assert.ok(homeHtml.includes('closedby="any"'));
    assert.ok(homeHtml.includes('name="color-scheme"'));
    assert.ok(!homeHtml.includes('headerVersionPill'), 'Top header must not display version pill');
    assert.ok(!homeHtml.includes('theme-segmented'), 'Homepage must not include duplicate bottom theme switcher');
    assert.ok(homeHtml.includes('data-theme-toggle'), 'Homepage must include Sun/Moon orb toggle');
    assert.ok(homeHtml.includes('/theme-fx.js'), 'Homepage must load /theme-fx.js');
    assert.ok(homeHtml.includes('/christmas.js'), 'Homepage must load /christmas.js');
    assert.ok(homeHtml.includes('id="dmXmasHeroPill"'), 'Homepage must include Christmas hero pill');
    assert.ok(homeHtml.includes('/logo.png'), 'Homepage must reference /logo.png');
    assert.ok(homeHtml.includes('href="/download"'), 'Homepage must link to dedicated /download page');

    const downloadHtml = await (await fetch(`${baseUrl}/download`)).text();
    assert.ok(downloadHtml.includes('installerDownloadBtn'));
    assert.ok(downloadHtml.includes('githubReleasesLink'));

    const cssText = await (await fetch(`${baseUrl}/styles.css`)).text();
    assert.ok(cssText.includes('@view-transition'));
    assert.ok(cssText.includes('@starting-style'));
    assert.ok(cssText.includes('transition-behavior: allow-discrete'));
    assert.ok(cssText.includes('sibling-index()'));
    assert.ok(cssText.includes('appearance: base-select'));
    assert.ok(cssText.includes('touch-action: manipulation'), 'styles.css must disable mobile 300ms tap delay / double-tap zoom');
    passed++;

    // 3. Site metadata
    const meta = await jsonReq(baseUrl, '/api/site-meta');
    assert.equal(meta.status, 200);
    assert.equal(meta.json.reviewMode, false);
    assert.equal(meta.json.filing.isSampleIcp, true);
    assert.equal(meta.json.filing.icpUrl, 'https://beian.miit.gov.cn/');
    passed++;

    // 4. Unauthenticated downloads & update check API + traversal guard
    const relCheck = await jsonReq(baseUrl, '/api/releases/latest?platform=windows_setup&currentVersion=2.10');
    assert.equal(relCheck.status, 200);
    assert.equal(relCheck.json.hasUpdate, true);
    assert.ok(relCheck.json.githubReleasesUrl && relCheck.json.githubReleasesUrl.includes('github.com'));
    assert.equal(relCheck.json.updateInfo.sha256, expectedSha256);
    assert.ok(relCheck.json.updateInfo.downloadUrl.endsWith('/downloads/DesktopMemoSetup.exe'));

    const dlRes = await fetch(`${baseUrl}/downloads/DesktopMemoSetup.exe`);
    assert.equal(dlRes.status, 200);
    assert.equal(dlRes.headers.get('x-file-sha256'), expectedSha256);
    const dlBuf = Buffer.from(await dlRes.arrayBuffer());
    assert.deepEqual(dlBuf, sampleInstallerBytes);

    const traversalRes = await fetch(`${baseUrl}/downloads/..%2Fdata%2Fserver_config.json`);
    assert.equal(traversalRes.status, 400);
    passed++;

    // 5. Captcha + Email Code + Cooldown + Registration
    const email = 'alice@example.com';
    const cap1 = await jsonReq(baseUrl, '/api/captcha');
    assert.equal(cap1.status, 200);
    assert.ok(cap1.json.svg.includes('<svg'));

    const wrongCap = await jsonReq(baseUrl, '/api/auth/send-code', {
      method: 'POST',
      body: { email, purpose: 'register', captchaId: cap1.json.captchaId, captchaText: '0000' },
    });
    assert.equal(wrongCap.status, 400);
    assert.equal(wrongCap.json.error, 'INVALID_CAPTCHA');

    const cap2 = await jsonReq(baseUrl, '/api/captcha');
    const codeText = capturedCaptchas.get(cap2.json.captchaId);
    assert.ok(codeText && codeText.length === 4);

    const sendOk = await jsonReq(baseUrl, '/api/auth/send-code', {
      method: 'POST',
      body: { email, purpose: 'register', captchaId: cap2.json.captchaId, captchaText: codeText },
    });
    assert.equal(sendOk.status, 200);
    assert.ok(!JSON.stringify(sendOk.json).includes(capturedEmails[0].code), 'HTTP response must never leak verification code');

    // Cooldown check (60s)
    const cap3 = await jsonReq(baseUrl, '/api/captcha');
    const sendCooldown = await jsonReq(baseUrl, '/api/auth/send-code', {
      method: 'POST',
      body: {
        email,
        purpose: 'register',
        captchaId: cap3.json.captchaId,
        captchaText: capturedCaptchas.get(cap3.json.captchaId),
      },
    });
    assert.equal(sendCooldown.status, 429);
    assert.equal(sendCooldown.json.error, 'CODE_COOLDOWN');

    const regRes = await jsonReq(baseUrl, '/api/auth/register', {
      method: 'POST',
      body: {
        email,
        nickname: 'Alice',
        emailCode: capturedEmails[0].code,
        password: 'StrongPassword123!',
      },
    });
    assert.equal(regRes.status, 201);
    assert.ok(regRes.json.token);
    const token = regRes.json.token;
    passed++;

    // 6. Login (bad & valid) + /api/auth/me
    const badLogin = await jsonReq(baseUrl, '/api/auth/login', {
      method: 'POST',
      body: { email, password: 'WrongPassword' },
    });
    assert.equal(badLogin.status, 401);

    const meRes = await jsonReq(baseUrl, '/api/auth/me', {
      headers: { Authorization: `Bearer ${token}` },
    });
    assert.equal(meRes.status, 200);
    assert.equal(meRes.json.user.email, email);
    passed++;

    // 7. Encrypted Cloud Config (verify default MisEnabled=true + NO plaintext API key + __KEEP_EXISTING__)
    const defaultCfg = await jsonReq(baseUrl, '/api/sync/config', {
      headers: { Authorization: `Bearer ${token}` },
    });
    assert.equal(defaultCfg.status, 200);
    assert.equal(defaultCfg.json.configVersion, 0);
    assert.equal(defaultCfg.json.config.MisEnabled, true);

    const putCfg = await jsonReq(baseUrl, '/api/sync/config', {
      method: 'PUT',
      headers: { Authorization: `Bearer ${token}` },
      body: {
        AiProviderPreset: 'deepseek_flash',
        AiBaseUrl: 'https://api.deepseek.com/v1',
        AiApiKey: 'sk-test-secret-999',
        AiModel: 'deepseek-flash',
        MisEnabled: true,
        MisUrl: 'https://mis.bjtu.edu.cn/test',
      },
    });
    assert.equal(putCfg.status, 200);
    assert.equal(putCfg.json.hasApiKey, true);

    const rawDbRow = app.ctx.db.sqlite.prepare('SELECT * FROM user_cloud_config WHERE user_id = ?').get(regRes.json.user.id);
    assert.ok(rawDbRow && rawDbRow.ciphertext && rawDbRow.iv && rawDbRow.auth_tag);
    assert.ok(!rawDbRow.ciphertext.includes('sk-test-secret-999'), 'API key must be encrypted in SQLite');

    const getCfg = await jsonReq(baseUrl, '/api/sync/config', {
      headers: { Authorization: `Bearer ${token}` },
    });
    assert.equal(getCfg.status, 200);
    assert.equal(getCfg.json.config.AiApiKey, 'sk-test-secret-999');

    const keepCfg = await jsonReq(baseUrl, '/api/sync/config', {
      method: 'PUT',
      headers: { Authorization: `Bearer ${token}` },
      body: {
        AiApiKey: '__KEEP_EXISTING__',
        AiModel: 'deepseek-reasoner',
      },
    });
    assert.equal(keepCfg.status, 200);
    const getCfgAfter = await jsonReq(baseUrl, '/api/sync/config', {
      headers: { Authorization: `Bearer ${token}` },
    });
    assert.equal(getCfgAfter.json.config.AiApiKey, 'sk-test-secret-999');
    assert.equal(getCfgAfter.json.config.AiModel, 'deepseek-reasoner');
    passed++;

    // 8. Incremental Sync Merge + Tombstones + Export + Per-User Attachments
    const merge1 = await jsonReq(baseUrl, '/api/sync/merge', {
      method: 'POST',
      headers: { Authorization: `Bearer ${token}` },
      body: {
        baseSyncVersion: 1,
        data: {
          Tasks: [
            { Id: 't1', Title: '完成实验报告', Quadrant: 1, CreatedAtIso: '2026-11-28 10:00:00' },
            { Id: 't2', Title: '将被删除的任务', Quadrant: 2, CreatedAtIso: '2026-11-28 10:01:00' },
          ],
          StickyNotes: [{ Id: 's1', Title: '桌面便签', Content: '记住交作业' }],
          Parcels: [
            { Id: 'p1', Code: '3-2-1048', Station: '学生活动中心驿站', Courier: '菜鸟驿站', Note: '键帽', Completed: false, CreatedAtIso: '2026-11-28 10:02:00', UpdatedAtIso: '2026-11-28 10:02:00' },
            { Id: 'p2', Code: '998877', Station: '待删丰巢柜', Courier: '丰巢', Note: '', Completed: true, CompletedAtIso: '2026-11-28 10:03:00', CreatedAtIso: '2026-11-28 10:00:00', UpdatedAtIso: '2026-11-28 10:03:00' },
          ],
          Timetable: {
            SemesterName: '2026秋',
            SectionsPerDay: 7,
            Courses: [{ Id: 'c1', Name: '计算机网络', DayOfWeek: 1, StartSection: 1, EndSection: 2 }],
          },
        },
      },
    });
    assert.equal(merge1.status, 200);
    assert.equal(merge1.json.syncVersion, 2);
    assert.equal(merge1.json.data.Tasks.length, 2);
    assert.equal(merge1.json.data.Parcels.length, 2);

    const merge2 = await jsonReq(baseUrl, '/api/sync/merge', {
      method: 'POST',
      headers: { Authorization: `Bearer ${token}` },
      body: {
        baseSyncVersion: 2,
        deletedIds: { Tasks: { t2: Date.now() + 5000 }, Parcels: { p2: Date.now() + 5000 } },
        data: { Tasks: [], Parcels: [] },
      },
    });
    assert.equal(merge2.status, 200);
    assert.equal(merge2.json.data.Tasks.length, 1);
    assert.equal(merge2.json.data.Tasks[0].Id, 't1');
    assert.equal(merge2.json.data.Parcels.length, 1);
    assert.equal(merge2.json.data.Parcels[0].Id, 'p1');

    // Undo resurrection: revivedIds removes tombstone and brings p2 back + newer UpdatedAtIso reverts Completed
    const mergeRevive = await jsonReq(baseUrl, '/api/sync/merge', {
      method: 'POST',
      headers: { Authorization: `Bearer ${token}` },
      body: {
        baseSyncVersion: merge2.json.syncVersion,
        revivedIds: { Parcels: ['p2'] },
        data: {
          Parcels: [
            { Id: 'p1', Code: '3-2-1048', Station: '学生活动中心驿站', Courier: '菜鸟驿站', Note: '键帽', Completed: false, CreatedAtIso: '2026-11-28 10:02:00', UpdatedAtIso: '2026-12-25T16:00:00.000Z' },
            { Id: 'p2', Code: '998877', Station: '待删丰巢柜', Courier: '丰巢', Note: '', Completed: false, CompletedAtIso: '', CreatedAtIso: '2026-11-28 10:00:00', UpdatedAtIso: '2026-12-25T16:00:00.000Z' },
          ],
        },
      },
    });
    assert.equal(mergeRevive.status, 200);
    assert.equal(mergeRevive.json.data.Parcels.length, 2, 'revivedIds must restore tombstoned parcel');
    assert.ok(!mergeRevive.json.deletedIds.Parcels?.p2, 'revived parcel tombstone must be cleared');
    assert.equal(mergeRevive.json.data.Parcels.find((p) => p.Id === 'p2').Completed, false, 'newer UpdatedAtIso must revert Completed');

    // Cleanly delete p2 again so subsequent task/parcel count assertions stay consistent
    const mergeReDelete = await jsonReq(baseUrl, '/api/sync/merge', {
      method: 'POST',
      headers: { Authorization: `Bearer ${token}` },
      body: {
        baseSyncVersion: mergeRevive.json.syncVersion,
        deletedIds: { Parcels: { p2: Date.now() + 9000 } },
        data: { Parcels: [] },
      },
    });
    assert.equal(mergeReDelete.status, 200);
    assert.equal(mergeReDelete.json.data.Parcels.length, 1);

    const mergeNoop = await jsonReq(baseUrl, '/api/sync/merge', {
      method: 'POST',
      headers: { Authorization: `Bearer ${token}` },
      body: {
        baseSyncVersion: mergeReDelete.json.syncVersion,
        deletedIds: mergeReDelete.json.deletedIds,
        data: mergeReDelete.json.data,
      },
    });
    assert.equal(mergeNoop.status, 200);
    assert.equal(mergeNoop.json.syncVersion, mergeReDelete.json.syncVersion, 'No-op merge must not increment syncVersion');
    assert.equal(mergeNoop.json.noChanges, true, 'No-op merge must report noChanges=true');

    const upAttach = await jsonReq(baseUrl, '/api/sync/attachments', {
      method: 'POST',
      headers: { Authorization: `Bearer ${token}` },
      body: {
        fileName: 'syllabus.txt',
        mimeType: 'text/plain',
        dataBase64: Buffer.from('hello syllabus', 'utf8').toString('base64'),
      },
    });
    assert.equal(upAttach.status, 201);

    const dlAttach = await fetch(`${baseUrl}/api/sync/attachments/syllabus.txt`, {
      headers: { Authorization: `Bearer ${token}` },
    });
    assert.equal(dlAttach.status, 200);
    assert.equal(await dlAttach.text(), 'hello syllabus');

    const exportRes = await fetch(`${baseUrl}/api/sync/export`, {
      headers: { Authorization: `Bearer ${token}` },
    });
    assert.equal(exportRes.status, 200);
    const exportJson = JSON.parse(await exportRes.text());
    assert.equal(exportJson.data.Tasks.length, 1);

    // 8b. Verify sync_state & attachment are AES-256-GCM encrypted at rest + /api/auth/me summary + legacy migration
    const syncRawRow = app.ctx.db.sqlite.prepare(
      'SELECT data_json, tombstones_json FROM user_sync_state WHERE user_id = ?'
    ).get(regRes.json.user.id);
    assert.ok(syncRawRow.data_json.includes(ENVELOPE_MARKER), 'data_json must be encrypted at rest');
    assert.ok(syncRawRow.tombstones_json.includes(ENVELOPE_MARKER), 'tombstones_json must be encrypted at rest');
    for (const leaked of ['完成实验报告', '记住交作业', '计算机网络', '3-2-1048', '学生活动中心驿站', 't2']) {
      assert.ok(!syncRawRow.data_json.includes(leaked), `Plaintext leak in data_json: ${leaked}`);
      assert.ok(!syncRawRow.tombstones_json.includes(leaked), `Plaintext leak in tombstones_json: ${leaked}`);
    }

    const diskAttachPath = path.join(dataDir, 'attachments', regRes.json.user.id, 'syllabus.txt');
    const diskAttachBytes = fs.readFileSync(diskAttachPath);
    assert.equal(diskAttachBytes.subarray(0, 4).toString('ascii'), 'DME1', 'Attachment must start with DME1 magic');
    assert.ok(!diskAttachBytes.toString('utf8').includes('hello syllabus'), 'Attachment must not store plaintext on disk');

    const meSummaryRes = await jsonReq(baseUrl, '/api/auth/me', {
      headers: { Authorization: `Bearer ${token}` },
    });
    assert.equal(meSummaryRes.status, 200);
    assert.equal(meSummaryRes.json.syncSummary.taskCount, 1);
    assert.equal(meSummaryRes.json.syncSummary.stickyCount, 1);
    assert.equal(meSummaryRes.json.syncSummary.courseCount, 1);

    // Simulate legacy plaintext rows & file, verify auto-migration encrypts them losslessly
    const legacyPlainData = {
      SchemaVersion: 3,
      Tasks: [{ Id: 't-legacy', Title: '历史明文待办', Quadrant: 2 }],
      StickyNotes: [{ Id: 's-legacy', Title: '历史便签', Content: '旧数据平滑迁移' }],
      Timetable: { SemesterName: '2026秋', Courses: [{ Id: 'c-legacy', Name: '数值分析', DayOfWeek: 2, StartSection: 3, EndSection: 4 }] },
    };
    app.ctx.db.sqlite.prepare('UPDATE user_sync_state SET data_json = ?, tombstones_json = ? WHERE user_id = ?')
      .run(JSON.stringify(legacyPlainData), JSON.stringify({ Tasks: { old1: 123 } }), regRes.json.user.id);
    fs.writeFileSync(diskAttachPath, Buffer.from('legacy plain text', 'utf8'));

    const migRes = migratePlaintextStorageToEncrypted(app.ctx);
    assert.ok(migRes.migratedSyncRows >= 1);
    assert.ok(migRes.migratedAttachments >= 1);

    const afterMigRow = app.ctx.db.sqlite.prepare(
      'SELECT data_json, tombstones_json FROM user_sync_state WHERE user_id = ?'
    ).get(regRes.json.user.id);
    assert.ok(afterMigRow.data_json.includes(ENVELOPE_MARKER));
    assert.ok(afterMigRow.tombstones_json.includes(ENVELOPE_MARKER));
    assert.ok(!afterMigRow.data_json.includes('历史明文待办'));
    assert.equal(fs.readFileSync(diskAttachPath).subarray(0, 4).toString('ascii'), 'DME1');

    const stateAfterMig = await jsonReq(baseUrl, '/api/sync/state', {
      headers: { Authorization: `Bearer ${token}` },
    });
    assert.equal(stateAfterMig.status, 200);
    assert.equal(stateAfterMig.json.data.Tasks[0].Title, '历史明文待办');
    assert.equal(stateAfterMig.json.deletedIds.Tasks.old1, 123);

    const attachAfterMig = await fetch(`${baseUrl}/api/sync/attachments/syllabus.txt`, {
      headers: { Authorization: `Bearer ${token}` },
    });
    assert.equal(attachAfterMig.status, 200);
    assert.equal(await attachAfterMig.text(), 'legacy plain text');
    passed++;

    // 9. Admin Auth Elevation, CSRF, Binary Release Upload & Profile Editing
    const adminToken = app.ctx.config.security.adminToken;
    const badAdmin = await jsonReq(baseUrl, '/api/admin/filing', {
      method: 'PUT',
      headers: { 'X-Admin-Token': 'wrong-token' },
      body: { reviewMode: true },
    });
    assert.equal(badAdmin.status, 403);

    // Register admin user
    const adminEmail = 'admin@example.com';
    const capAdmin = await jsonReq(baseUrl, '/api/captcha');
    await jsonReq(baseUrl, '/api/auth/send-code', {
      method: 'POST',
      body: { email: adminEmail, purpose: 'register', captchaId: capAdmin.json.captchaId, captchaText: capturedCaptchas.get(capAdmin.json.captchaId) },
    });
    const adminReg = await jsonReq(baseUrl, '/api/auth/register', {
      method: 'POST',
      body: { email: adminEmail, nickname: 'Boss', emailCode: capturedEmails[capturedEmails.length - 1].code, password: 'AdminPassword123!' },
    });
    assert.equal(adminReg.status, 201);
    assert.equal(adminReg.json.user.isAdmin, true);
    assert.equal(meRes.json.user.isAdmin, false, 'Regular user must NOT have isAdmin=true');

    // Non-admin user cannot elevate
    const denyElevate = await jsonReq(baseUrl, '/api/admin/elevate', {
      method: 'POST',
      headers: { Authorization: `Bearer ${token}`, 'User-Agent': 'SmokeTest/1.0' },
      body: { password: 'StrongPassword123!' },
    });
    assert.equal(denyElevate.status, 403);

    // Admin must supply correct password + CSRF token
    const elevateRes = await fetch(`${baseUrl}/api/admin/elevate`, {
      method: 'POST',
      headers: {
        Authorization: `Bearer ${adminReg.json.token}`,
        'Content-Type': 'application/json',
        'User-Agent': 'SmokeTest/1.0',
      },
      body: JSON.stringify({ password: 'AdminPassword123!' }),
    });
    assert.equal(elevateRes.status, 200);
    const elevateJson = await elevateRes.json();
    assert.ok(elevateJson.csrfToken);
    assert.ok(elevateJson.adminSessionToken);
    const setCookies = elevateRes.headers.getSetCookie ? elevateRes.headers.getSetCookie() : [elevateRes.headers.get('set-cookie') || ''];
    const adminCookie = setCookies.map((c) => c.split(';')[0]).find((c) => c.startsWith('dm_admin_session='));
    assert.ok(adminCookie, 'dm_admin_session cookie must be set on elevation');

    // Verify X-Admin-Session header fallback also works without cookie
    const headerFallbackOv = await jsonReq(baseUrl, '/api/admin/overview', {
      headers: {
        Authorization: `Bearer ${adminReg.json.token}`,
        'X-Admin-Session': elevateJson.adminSessionToken,
      },
    });
    assert.equal(headerFallbackOv.status, 200);

    // Verify site_profile.json hot-reload works without restart
    const diskProf = JSON.parse(fs.readFileSync(profilePath, 'utf8'));
    diskProf.filing.siteName = 'HotReloadSite';
    fs.writeFileSync(profilePath, JSON.stringify(diskProf, null, 2), 'utf8');
    app.ctx._lastProfileStatCheck = 0;
    app.ctx._profileMtimeMs = 1;
    const hotMeta = await jsonReq(baseUrl, '/api/site-meta');
    assert.equal(hotMeta.json.filing.siteName, 'HotReloadSite');

    // Upload binary release using elevated cookie + X-Admin-CSRF
    const newInstallerBytes = Buffer.from('NEW_V3_BETA_2_BINARY_' + Date.now(), 'utf8');
    const newSha = crypto.createHash('sha256').update(newInstallerBytes).digest('hex');
    const upMissingCsrf = await fetch(`${baseUrl}/api/admin/releases/upload`, {
      method: 'POST',
      headers: {
        Cookie: `dm_session=${adminReg.json.token}; ${adminCookie}`,
        'User-Agent': 'SmokeTest/1.0',
        'X-Platform': 'windows_setup',
        'X-Version': 'V3beta2',
        'X-File-Name': 'DesktopMemoSetup.exe',
      },
      body: newInstallerBytes,
    });
    assert.equal(upMissingCsrf.status, 403, 'Upload without X-Admin-CSRF must be rejected');

    const upOk = await fetch(`${baseUrl}/api/admin/releases/upload`, {
      method: 'POST',
      headers: {
        Cookie: `dm_session=${adminReg.json.token}; ${adminCookie}`,
        'User-Agent': 'SmokeTest/1.0',
        'X-Admin-CSRF': elevateJson.csrfToken,
        'X-Platform': 'windows_setup',
        'X-Version': 'V3beta2',
        'X-File-Name': 'DesktopMemoSetup.exe',
        'X-Changelog-B64': Buffer.from('V3beta2 更新日志测试', 'utf8').toString('base64'),
      },
      body: newInstallerBytes,
    });
    assert.equal(upOk.status, 201);
    const upOkJson = await upOk.json();
    assert.equal(upOkJson.sha256, newSha);

    const relV3Check = await jsonReq(baseUrl, '/api/releases/latest?platform=windows_setup&currentVersion=V3beta1');
    assert.equal(relV3Check.json.hasUpdate, true);
    assert.equal(relV3Check.json.updateInfo.version, 'V3beta2');
    assert.equal(relV3Check.json.updateInfo.changelog, 'V3beta2 更新日志测试');

    const profUpdate = await jsonReq(baseUrl, '/api/admin/profile', {
      method: 'PUT',
      headers: {
        Cookie: `dm_session=${adminReg.json.token}; ${adminCookie}`,
        'User-Agent': 'SmokeTest/1.0',
        'X-Admin-CSRF': elevateJson.csrfToken,
      },
      body: {
        filing: {
          reviewMode: true,
          icpNumber: '京ICP备2026000001号-1',
          psbNumber: '京公网安备11010802099999号',
          psbCode: '11010802099999',
          isSampleIcp: false,
        },
      },
    });
    assert.equal(profUpdate.status, 200);

    const psbMetaRes = await jsonReq(baseUrl, '/api/site-meta');
    assert.equal(psbMetaRes.status, 200);
    assert.equal(psbMetaRes.json.filing.psbNumber, '京公网安备11010802099999号');
    assert.equal(psbMetaRes.json.filing.psbCode, '11010802099999');

    const adminHtmlRes = await fetch(`${baseUrl}/admin`);
    assert.equal(adminHtmlRes.status, 200);
    const adminHtmlText = await adminHtmlRes.text();
    assert.ok(adminHtmlText.includes('id="profPsbNumber"'), '/admin must include PSB number input');
    assert.ok(adminHtmlText.includes('id="profPsbCode"'), '/admin must include PSB code input');

    const beianPngRes = await fetch(`${baseUrl}/beian.png`);
    assert.equal(beianPngRes.status, 200);
    assert.equal(beianPngRes.headers.get('content-type'), 'image/png', '/beian.png must be served as image/png');
    const homeHtmlRes = await fetch(`${baseUrl}/?home=1`);
    assert.equal(homeHtmlRes.status, 200);
    const homeHtmlText = await homeHtmlRes.text();
    assert.ok(homeHtmlText.includes('https://beian.mps.gov.cn/#/query/webSearch?code=11010802051967'), '/ must embed official PSB link');
    assert.ok(homeHtmlText.includes('京公网安备11010802051967号'), '/ must embed official PSB text');
    assert.ok(homeHtmlText.includes('/beian.png'), '/ must embed /beian.png emblem');

    const blockedReg = await jsonReq(baseUrl, '/api/auth/register', {
      method: 'POST',
      body: { email: 'bob@example.com', emailCode: '123456', password: 'Password123!' },
    });
    assert.equal(blockedReg.status, 403);
    assert.equal(blockedReg.json.error, 'REVIEW_MODE_LOCKED');

    const ovRes = await jsonReq(baseUrl, '/api/admin/overview', {
      headers: { Cookie: `dm_session=${adminReg.json.token}; ${adminCookie}`, 'User-Agent': 'SmokeTest/1.0' },
    });
    assert.equal(ovRes.status, 200);
    assert.ok(ovRes.json.auditLogs.length >= 2);
    passed++;

    // 10. Reset Password + Delete Account Permanently
    const capReset = await jsonReq(baseUrl, '/api/captcha');
    const sendReset = await jsonReq(baseUrl, '/api/auth/send-code', {
      method: 'POST',
      body: {
        email,
        purpose: 'reset',
        captchaId: capReset.json.captchaId,
        captchaText: capturedCaptchas.get(capReset.json.captchaId),
      },
    });
    assert.equal(sendReset.status, 200);
    const resetCode = capturedEmails[capturedEmails.length - 1].code;

    const resetRes = await jsonReq(baseUrl, '/api/auth/reset-password', {
      method: 'POST',
      body: { email, emailCode: resetCode, newPassword: 'NewStrongPassword999!' },
    });
    assert.equal(resetRes.status, 200);

    const loginNew = await jsonReq(baseUrl, '/api/auth/login', {
      method: 'POST',
      body: { email, password: 'NewStrongPassword999!' },
    });
    assert.equal(loginNew.status, 200);

    const delRes = await jsonReq(baseUrl, '/api/auth/account', {
      method: 'DELETE',
      headers: { Authorization: `Bearer ${loginNew.json.token}` },
      body: { password: 'NewStrongPassword999!' },
    });
    assert.equal(delRes.status, 200);

    const loginDeleted = await jsonReq(baseUrl, '/api/auth/login', {
      method: 'POST',
      body: { email, password: 'NewStrongPassword999!' },
    });
    assert.equal(loginDeleted.status, 401);
    assert.equal(fs.existsSync(path.join(dataDir, 'attachments', regRes.json.user.id)), false);
    passed++;

    // 11. Mock RFC 5321 SMTP protocol test (verifies exact \r\n.\r\n DATA termination and 535 handling)
    let capturedDataBlock = '';
    const smtpServer = net.createServer((sock) => {
      let buf = '';
      let state = 'cmd';
      let expectUser = false;
      let expectPass = false;
      let authPassValid = true;
      sock.write('220 mock.smtp.local ESMTP Ready\r\n');
      sock.on('data', (chunk) => {
        buf += chunk.toString('utf8');
        if (state === 'data') {
          const endIdx = buf.indexOf('\r\n.\r\n');
          if (endIdx !== -1) {
            capturedDataBlock = buf.slice(0, endIdx);
            buf = buf.slice(endIdx + 5);
            state = 'cmd';
            sock.write('250 2.0.0 OK queued\r\n');
          }
          return;
        }
        let nl;
        while ((nl = buf.indexOf('\r\n')) !== -1) {
          const line = buf.slice(0, nl);
          buf = buf.slice(nl + 2);
          if (expectUser) {
            expectUser = false;
            expectPass = true;
            sock.write('334 UGFzc3dvcmQ6\r\n');
          } else if (expectPass) {
            expectPass = false;
            const decodedPass = Buffer.from(line, 'base64').toString('utf8');
            authPassValid = decodedPass === 'correct-auth-code';
            if (authPassValid) {
              sock.write('235 2.7.0 Authentication successful\r\n');
            } else {
              sock.write('535 Error: authentication failed\r\n');
            }
          } else if (/^EHLO /i.test(line)) {
            sock.write('250-mock.smtp.local\r\n250 AUTH LOGIN PLAIN\r\n');
          } else if (/^AUTH LOGIN$/i.test(line)) {
            expectUser = true;
            sock.write('334 VXNlcm5hbWU6\r\n');
          } else if (/^MAIL FROM:/i.test(line) || /^RCPT TO:/i.test(line)) {
            sock.write('250 2.1.0 Ok\r\n');
          } else if (/^DATA$/i.test(line)) {
            state = 'data';
            sock.write('354 End data with <CR><LF>.<CR><LF>\r\n');
          } else if (/^QUIT$/i.test(line)) {
            sock.write('221 2.0.0 Bye\r\n');
            sock.end();
          } else {
            sock.write('250 Ok\r\n');
          }
        }
      });
    });

    await new Promise((resolve) => smtpServer.listen(0, '127.0.0.1', resolve));
    try {
      const smtpPort = smtpServer.address().port;
      await sendSmtpRaw(
        { host: '127.0.0.1', port: smtpPort, secure: false, user: 'bot@example.com', pass: 'correct-auth-code', fromName: 'DesktopMemo' },
        { to: 'alice@example.com', subject: '测试验证码', htmlBody: '<p>Code: 654321</p>' }
      );
      assert.ok(capturedDataBlock.includes('Message-ID: <'), 'MIME Message-ID should be present');
      assert.ok(Buffer.from('<p>Code: 654321</p>', 'utf8').toString('base64').split('\r\n').every((seg) => capturedDataBlock.includes(seg)));

      await assert.rejects(
        () => sendSmtpRaw(
          { host: '127.0.0.1', port: smtpPort, secure: false, user: 'bot@example.com', pass: 'bad-code', fromName: 'DesktopMemo' },
          { to: 'alice@example.com', subject: '测试', htmlBody: 'test' }
        ),
        /535/
      );
      passed++;
    } finally {
      await new Promise((resolve) => smtpServer.close(resolve));
    }

    // 12. Phase 2 /app workspace static routes, authenticated / -> /app redirect & /api/ai/* proxy endpoints
    const appHtmlRes = await fetch(`${baseUrl}/app`);
    assert.equal(appHtmlRes.status, 200);
    const appHtmlText = await appHtmlRes.text();
    assert.ok(appHtmlText.includes('登录云端工作台'));
    assert.ok(appHtmlText.includes('id="wsAuthDialog"'));
    assert.ok(appHtmlText.includes('id="tab-account"'), '/app must include dedicated account hub tab');
    assert.ok(appHtmlText.includes('id="wsQuickAddForm"'), '/app must include quick-add form');
    assert.ok(appHtmlText.includes('data-theme-toggle'), '/app must include Sun/Moon orb toggle');
    assert.ok(appHtmlText.includes('viewport-fit=cover'));
    assert.ok(appHtmlText.includes('id="wsAiFabBtn"'), '/app must include floating AI quick-extract FAB');
    assert.ok(appHtmlText.includes('id="wsQuickAiDialog"'), '/app must include quick AI extract dialog');
    assert.ok(!appHtmlText.includes('id="noteThemeInput"'), '/app must not expose desktop sticky color picker');
    assert.ok(!appHtmlText.includes('theme-segmented'), '/app must not include duplicate bottom theme switcher');
    assert.ok(!appHtmlText.includes('liquid-glass'), '/app must not load removed Liquid Glass assets');
    assert.ok(appHtmlText.includes('id="courseColorConfirmBtn"'), '/app must include explicit course color confirm button');
    assert.ok(appHtmlText.includes('data-no-light-dismiss="1"'), '/app course dialog must guard against accidental light-dismiss');
    assert.ok(appHtmlText.includes('id="wsAccXmasToggle"'), '/app must include Christmas & snowfall toggle');
    assert.ok(appHtmlText.includes('id="tab-parcels"'), '/app must include parcels pickup tab');
    assert.ok(appHtmlText.includes('id="parcelDialog"'), '/app must include parcel entry & AI dialog');
    assert.ok(appHtmlText.includes('id="parcelAiExtractBtn"'), '/app must include AI parcel extract button');
    assert.ok(appHtmlText.includes('id="wsTasksViewSwitch"'), '/app must include unified tasks view switcher');
    assert.ok(appHtmlText.includes('id="wsQuickAddAiBtn"'), '/app must include quick-add AI extract trigger');
    assert.ok(appHtmlText.includes('ws-drawer-dialog'), '/app must include left slide-out mobile drawer');

    const publicDir = path.join(__dirname, '..', 'public');
    const emojiRe = /[\u{1F300}-\u{1FAFF}\u{2600}-\u{27BF}]/u;
    for (const fname of ['index.html', 'workspace.html', 'download.html', 'admin.html', 'privacy.html', 'terms.html', 'app.js', 'workspace.js', 'parcels.js', 'admin.js', 'christmas.js', 'styles.css', 'workspace.css', 'parcels.css', 'christmas.css']) {
      const fpath = path.join(publicDir, fname);
      if (fs.existsSync(fpath)) {
        const text = fs.readFileSync(fpath, 'utf8');
        assert.ok(!emojiRe.test(text), `Web asset ${fname} must not contain emojis`);
        if (fname.endsWith('.html') || fname === 'workspace.js' || fname === 'parcels.js' || fname === 'app.js' || fname === 'christmas.js') {
          const svgs = text.match(/<svg\b[^>]*>/g) || [];
          for (const tag of svgs) {
            assert.ok(/\bwidth=/.test(tag) && /\bheight=/.test(tag), `SVG in ${fname} must declare intrinsic width and height: ${tag}`);
          }
        }
      }
    }

    const wsCssRes = await fetch(`${baseUrl}/workspace.css`);
    assert.equal(wsCssRes.status, 200);
    assert.equal(wsCssRes.headers.get('cache-control'), 'no-cache', 'workspace.css must disable stale HTTP caching');
    const wsCssText = await wsCssRes.text();
    assert.ok(wsCssText.includes('touch-action: manipulation'), 'workspace.css must disable mobile 300ms tap delay / double-tap zoom');
    assert.ok(wsCssText.includes('pointer-events: none'), 'workspace.css must prevent field labels from capturing clicks above controls');
    const wsJsRes = await fetch(`${baseUrl}/workspace.js`);
    assert.equal(wsJsRes.status, 200);
    assert.equal(wsJsRes.headers.get('cache-control'), 'no-cache', 'workspace.js must disable stale HTTP caching');
    const xmasCssRes = await fetch(`${baseUrl}/christmas.css`);
    assert.equal(xmasCssRes.status, 200);
    assert.equal(xmasCssRes.headers.get('cache-control'), 'no-cache', 'christmas.css must disable stale HTTP caching');
    const xmasJsRes = await fetch(`${baseUrl}/christmas.js`);
    assert.equal(xmasJsRes.status, 200);
    assert.equal(xmasJsRes.headers.get('cache-control'), 'no-cache', 'christmas.js must disable stale HTTP caching');
    const parcelsCssRes = await fetch(`${baseUrl}/parcels.css`);
    assert.equal(parcelsCssRes.status, 200);
    assert.equal(parcelsCssRes.headers.get('cache-control'), 'no-cache', 'parcels.css must disable stale HTTP caching');
    const parcelsJsRes = await fetch(`${baseUrl}/parcels.js`);
    assert.equal(parcelsJsRes.status, 200);
    assert.equal(parcelsJsRes.headers.get('cache-control'), 'no-cache', 'parcels.js must disable stale HTTP caching');
    const wsJsText = await wsJsRes.text();
    assert.ok(wsJsText.includes('StickyNotes'), 'workspace.js must sync StickyNotes schema');
    assert.ok(!wsJsText.includes('__KEEP_EXISTING_KEY__'), 'workspace.js must use __KEEP_EXISTING__ sentinel');
    assert.ok(wsJsText.includes('MisEnabled') && wsJsText.includes('MisUrl'), 'workspace.js must use MisEnabled and MisUrl');
    assert.ok(!wsJsText.includes('MisPortalUrl') && !wsJsText.includes('MisAutoSyncEnabled'), 'workspace.js must not use stale MisPortalUrl/MisAutoSyncEnabled keys');

    const aiToken = adminReg.json.token;

    const authedHomeRes = await fetch(`${baseUrl}/`, {
      headers: { Authorization: `Bearer ${aiToken}` },
      redirect: 'manual',
    });
    assert.equal(authedHomeRes.status, 302, 'Authenticated GET / must redirect to /app');
    assert.equal(authedHomeRes.headers.get('location'), '/app');

    const authedHomeBypassRes = await fetch(`${baseUrl}/?home=1`, {
      headers: { Authorization: `Bearer ${aiToken}` },
      redirect: 'manual',
    });
    assert.equal(authedHomeBypassRes.status, 200, 'Authenticated GET /?home=1 must still serve homepage');

    const mockAiServer = http.createServer((req, res) => {
      let body = '';
      req.on('data', (c) => { body += c.toString('utf8'); });
      req.on('end', () => {
        const parsed = JSON.parse(body || '{}');
        const sys = parsed.messages?.[0]?.content || '';
        let content = 'OK';
        if (sys.includes('快递取件码提取助手')) {
          content = JSON.stringify({
            reply: '已识别 1 个待取包裹',
            parcels: [
              {
                code: '12-4-2088',
                station: '西门菜鸟驿站',
                courier: '菜鸟',
                note: '蓝牙耳机',
              },
            ],
          });
        } else if (sys.includes('提取助手')) {
          content = JSON.stringify({
            reply: '已提取 1 条实验作业',
            tasks: [
              {
                title: '提交编译原理实验二',
                notes: '上传源码与报告',
                deadlineIso: '2026-12-01 22:00',
                quadrant: 1,
                aiReason: '临近截止且重要',
              },
            ],
          });
        } else if (sys.includes('四象限专家')) {
          const usr = JSON.parse(parsed.messages?.[1]?.content || '{}');
          const firstId = usr.tasks?.[0]?.id || 'missing';
          content = JSON.stringify({
            assignments: [{ id: firstId, quadrant: 1, aiScore: 95, aiReason: '核心优先' }],
          });
        }
        res.writeHead(200, { 'Content-Type': 'application/json' });
        res.end(JSON.stringify({ choices: [{ message: { content } }] }));
      });
    });

    await new Promise((resolve) => mockAiServer.listen(0, '127.0.0.1', resolve));
    try {
      const mockAiBaseUrl = `http://127.0.0.1:${mockAiServer.address().port}/v1`;
      const saveCfgRes = await jsonReq(baseUrl, '/api/sync/config', {
        method: 'PUT',
        headers: { Authorization: `Bearer ${aiToken}` },
        body: {
          config: {
            AiProviderPreset: 'custom',
            AiBaseUrl: mockAiBaseUrl,
            AiModel: 'mock-gpt',
            AiApiKey: 'sk-mock-secret',
          },
        },
      });
      assert.equal(saveCfgRes.status, 200);

      const testAiRes = await jsonReq(baseUrl, '/api/ai/test', {
        method: 'POST',
        headers: { Authorization: `Bearer ${aiToken}` },
        body: {},
      });
      assert.equal(testAiRes.status, 200);
      assert.equal(testAiRes.json.reply, 'OK');

      const extractRes = await jsonReq(baseUrl, '/api/ai/extract', {
        method: 'POST',
        headers: { Authorization: `Bearer ${aiToken}` },
        body: { text: '12月1日晚上10点前提交编译原理实验二' },
      });
      assert.equal(extractRes.status, 200);
      assert.equal(extractRes.json.tasks.length, 1);
      assert.equal(extractRes.json.tasks[0].title, '提交编译原理实验二');

      const extractParcelsRes = await jsonReq(baseUrl, '/api/ai/extract-parcels', {
        method: 'POST',
        headers: { Authorization: `Bearer ${aiToken}` },
        body: { text: '【菜鸟驿站】您的蓝牙耳机已到西门菜鸟驿站，取件码 12-4-2088。' },
      });
      assert.equal(extractParcelsRes.status, 200);
      assert.equal(extractParcelsRes.json.ok, true);
      assert.ok(extractParcelsRes.json.parcels.length >= 1);
      assert.equal(extractParcelsRes.json.parcels[0].code, '12-4-2088');
      assert.equal(extractParcelsRes.json.parcels[0].station, '西门菜鸟驿站');

      const sortRes = await jsonReq(baseUrl, '/api/ai/sort', {
        method: 'POST',
        headers: { Authorization: `Bearer ${aiToken}` },
        body: {
          tasks: [{ Id: 't-ai-1', Title: '完成毕业论文初稿', Notes: '', DeadlineIso: '2026-12-02 18:00', Quadrant: 2 }],
        },
      });
      assert.equal(sortRes.status, 200);
      assert.equal(sortRes.json.assignments[0].id, 't-ai-1');
      assert.equal(sortRes.json.assignments[0].aiScore, 95);
      passed++;
    } finally {
      await new Promise((resolve) => mockAiServer.close(resolve));
    }

    // 13. WeChat Mini Program QR Login & Account Binding
    const wxStatusBefore = await jsonReq(baseUrl, '/api/auth/wechat/status');
    assert.equal(wxStatusBefore.status, 200);
    assert.equal(wxStatusBefore.json.configured, false);
    assert.equal(wxStatusBefore.json.enabled, false);

    const wxUnconfiguredCreate = await jsonReq(baseUrl, '/api/auth/wechat/qr/create', {
      method: 'POST',
      body: { purpose: 'login', clientType: 'web' },
    });
    assert.equal(wxUnconfiguredCreate.status, 503);
    assert.equal(wxUnconfiguredCreate.json.error, 'WECHAT_NOT_CONFIGURED');

    // Configure WeChat Mini AppID/AppSecret via /admin/profile (and reset reviewMode for login tests)
    const wxProfUpdate = await jsonReq(baseUrl, '/api/admin/profile', {
      method: 'PUT',
      headers: {
        Cookie: `dm_session=${adminReg.json.token}; ${adminCookie}`,
        'User-Agent': 'SmokeTest/1.0',
        'X-Admin-CSRF': elevateJson.csrfToken,
      },
      body: {
        filing: { reviewMode: false },
        wechatMini: {
          enabled: true,
          appId: 'wx_test_appid',
          appSecret: 'wx_test_secret_123',
          loginPage: 'pages/qr-login/index',
          envVersion: 'trial',
        },
      },
    });
    assert.equal(wxProfUpdate.status, 200);

    const wxAdminOv = await jsonReq(baseUrl, '/api/admin/overview', {
      headers: { Cookie: `dm_session=${adminReg.json.token}; ${adminCookie}`, 'User-Agent': 'SmokeTest/1.0' },
    });
    assert.equal(wxAdminOv.status, 200);
    assert.equal(wxAdminOv.json.profile.wechatMini.appId, 'wx_test_appid');
    assert.equal(wxAdminOv.json.profile.wechatMini.appSecret, '__KEEP_EXISTING__');
    assert.equal(wxAdminOv.json.profile.wechatMini.hasAppSecret, true);

    const wxMeta = await jsonReq(baseUrl, '/api/site-meta');
    assert.equal(wxMeta.status, 200);
    assert.equal(wxMeta.json.wechatLogin.enabled, true);
    assert.equal(wxMeta.json.wechatLogin.configured, true);
    assert.equal(wxMeta.json.wechatLogin.mode, 'wechat_mini_qr');

    // 13a. Login QR -> scan -> confirm (new OpenID) -> needs_bind -> complete-bind(existing Alice)
    const qrLogin1 = await jsonReq(baseUrl, '/api/auth/wechat/qr/create', {
      method: 'POST',
      body: { purpose: 'login', clientType: 'windows_desktop' },
    });
    assert.equal(qrLogin1.status, 200);
    assert.ok(qrLogin1.json.ticket);
    assert.ok(qrLogin1.json.qrImageDataUrl.startsWith('data:image/png;base64,'));

    const pollPending = await jsonReq(baseUrl, `/api/auth/wechat/qr/poll?ticket=${qrLogin1.json.ticket}`);
    assert.equal(pollPending.status, 200);
    assert.equal(pollPending.json.status, 'pending');

    const scanRes = await jsonReq(baseUrl, '/api/auth/wechat/mini/confirm-qr', {
      method: 'POST',
      body: { scene: qrLogin1.json.scene, code: 'code-alice', action: 'scan', nickname: '微信Alice' },
    });
    assert.equal(scanRes.status, 200);
    assert.equal(scanRes.json.status, 'scanned');

    const confirmNew = await jsonReq(baseUrl, '/api/auth/wechat/mini/confirm-qr', {
      method: 'POST',
      body: { ticket: qrLogin1.json.ticket, code: 'code-alice', action: 'confirm', nickname: '微信Alice' },
    });
    assert.equal(confirmNew.status, 200);
    assert.equal(confirmNew.json.status, 'needs_bind');

    const pollNeedsBind = await jsonReq(baseUrl, `/api/auth/wechat/qr/poll?ticket=${qrLogin1.json.ticket}`);
    assert.equal(pollNeedsBind.status, 200);
    assert.equal(pollNeedsBind.json.status, 'needs_bind');

    const wxTargetEmail = 'admin@example.com';
    const wxTargetPass = 'AdminPassword123!';
    const wxTargetToken = adminReg.json.token;

    const bindExisting = await jsonReq(baseUrl, '/api/auth/wechat/complete-bind', {
      method: 'POST',
      body: {
        ticket: qrLogin1.json.ticket,
        mode: 'existing',
        email: wxTargetEmail,
        password: wxTargetPass,
        nickname: '微信Alice',
      },
    });
    assert.equal(bindExisting.status, 200);
    assert.ok(bindExisting.json.token);
    assert.equal(bindExisting.json.user.email, wxTargetEmail);
    assert.equal(bindExisting.json.wechatBinding.bound, true);
    assert.equal(bindExisting.json.wechatBinding.nickname, '微信Alice');

    const meBound = await jsonReq(baseUrl, '/api/auth/me', {
      headers: { Authorization: `Bearer ${wxTargetToken}` },
    });
    assert.equal(meBound.status, 200);
    assert.equal(meBound.json.wechatBinding.bound, true);

    // 13b. Second QR login with already-bound OpenID -> direct confirmed + cookie + replay consumed
    const qrLogin2 = await jsonReq(baseUrl, '/api/auth/wechat/qr/create', {
      method: 'POST',
      body: { purpose: 'login', clientType: 'web' },
    });
    assert.equal(qrLogin2.status, 200);

    const confirmBound = await jsonReq(baseUrl, '/api/auth/wechat/mini/confirm-qr', {
      method: 'POST',
      body: { ticket: qrLogin2.json.ticket, code: 'code-alice', action: 'confirm', nickname: '微信Alice' },
    });
    assert.equal(confirmBound.status, 200);
    assert.equal(confirmBound.json.status, 'confirmed');

    const pollConfirmed = await jsonReq(baseUrl, `/api/auth/wechat/qr/poll?ticket=${qrLogin2.json.ticket}`);
    assert.equal(pollConfirmed.status, 200);
    assert.equal(pollConfirmed.json.status, 'confirmed');
    assert.ok(pollConfirmed.json.token);
    assert.equal(pollConfirmed.json.user.email, wxTargetEmail);
    const wxCookieList = pollConfirmed.headers.getSetCookie
      ? pollConfirmed.headers.getSetCookie()
      : [pollConfirmed.headers.get('set-cookie') || ''];
    assert.ok(wxCookieList.some((c) => c.startsWith('dm_session=')), 'poll confirmed must set dm_session cookie');

    const pollReplay = await jsonReq(baseUrl, `/api/auth/wechat/qr/poll?ticket=${qrLogin2.json.ticket}`);
    assert.equal(pollReplay.status, 200);
    assert.equal(pollReplay.json.status, 'consumed');

    const miniDirect = await jsonReq(baseUrl, '/api/auth/wechat/mini/login', {
      method: 'POST',
      body: { code: 'code-alice', nickname: '微信Alice' },
    });
    assert.equal(miniDirect.status, 200);
    assert.equal(miniDirect.json.bound, true);
    assert.equal(miniDirect.json.user.email, wxTargetEmail);

    // 13c. Unbind & re-bind via purpose='bind'
    const unbindAlice = await jsonReq(baseUrl, '/api/auth/wechat/unbind', {
      method: 'POST',
      headers: { Authorization: `Bearer ${wxTargetToken}` },
      body: {},
    });
    assert.equal(unbindAlice.status, 200);
    assert.equal(unbindAlice.json.wechatBinding.bound, false);

    const qrBind = await jsonReq(baseUrl, '/api/auth/wechat/qr/create', {
      method: 'POST',
      headers: { Authorization: `Bearer ${wxTargetToken}` },
      body: { purpose: 'bind', clientType: 'web' },
    });
    assert.equal(qrBind.status, 200);
    assert.equal(qrBind.json.purpose, 'bind');

    const confirmBind = await jsonReq(baseUrl, '/api/auth/wechat/mini/confirm-qr', {
      method: 'POST',
      body: { ticket: qrBind.json.ticket, code: 'code-alice', action: 'confirm', nickname: '微信Alice新' },
    });
    assert.equal(confirmBind.status, 200);
    assert.equal(confirmBind.json.status, 'confirmed');

    const pollBind = await jsonReq(baseUrl, `/api/auth/wechat/qr/poll?ticket=${qrBind.json.ticket}`);
    assert.equal(pollBind.status, 200);
    assert.equal(pollBind.json.status, 'confirmed');
    assert.equal(pollBind.json.wechatBinding.bound, true);

    // 13d. Create new WeChat-only synthetic account & verify CANNOT_UNBIND_ONLY_AUTH
    const qrCreateAcc = await jsonReq(baseUrl, '/api/auth/wechat/qr/create', {
      method: 'POST',
      body: { purpose: 'login', clientType: 'windows_desktop' },
    });
    assert.equal(qrCreateAcc.status, 200);

    const confirmBob = await jsonReq(baseUrl, '/api/auth/wechat/mini/confirm-qr', {
      method: 'POST',
      body: { ticket: qrCreateAcc.json.ticket, code: 'code-bob', action: 'confirm', nickname: 'Bob微信' },
    });
    assert.equal(confirmBob.status, 200);
    assert.equal(confirmBob.json.status, 'needs_bind');

    const createBobAcc = await jsonReq(baseUrl, '/api/auth/wechat/complete-bind', {
      method: 'POST',
      body: { ticket: qrCreateAcc.json.ticket, mode: 'create', nickname: 'Bob微信' },
    });
    assert.equal(createBobAcc.status, 201);
    assert.ok(createBobAcc.json.token);
    assert.ok(createBobAcc.json.user.email.endsWith('@wechat.desktopmemo.local'));

    const denyUnbindBob = await jsonReq(baseUrl, '/api/auth/wechat/unbind', {
      method: 'POST',
      headers: { Authorization: `Bearer ${createBobAcc.json.token}` },
      body: {},
    });
    assert.equal(denyUnbindBob.status, 400);
    assert.equal(denyUnbindBob.json.error, 'CANNOT_UNBIND_ONLY_AUTH');
    passed++;

    console.log(`ALL ${passed} TEST GROUPS PASSED (DesktopMemo v3.0 Phase 1 + Phase 2)`);
  } finally {
    await app.close();
    fs.rmSync(tmpRoot, { recursive: true, force: true });
  }
}

runTests().catch((err) => {
  console.error('TEST FAILED:', err);
  process.exit(1);
});
