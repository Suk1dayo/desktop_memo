'use strict';

const { getAuthUser } = require('./auth');
const {
  KEEP_EXISTING_SENTINEL,
  loadDecryptedCloudConfig,
  getOrInitSyncRow,
} = require('./sync');

const DEFAULT_TIMEOUT_MS = 45000;

function normalizeChatEndpoint(baseUrl) {
  let u = String(baseUrl || '').trim();
  if (!u) return 'https://api.deepseek.com/v1/chat/completions';
  while (u.endsWith('/')) u = u.slice(0, -1);
  const lower = u.toLowerCase();
  if (lower.endsWith('/chat/completions')) return u;
  if (lower.endsWith('/v1') || lower.endsWith('/v1beta') || lower.endsWith('/openai/v1')) {
    return `${u}/chat/completions`;
  }
  return `${u}/v1/chat/completions`;
}

function shouldOmitTemperature(model) {
  const m = String(model || '').toLowerCase();
  return m.includes('reasoner') || m.startsWith('o1') || m.startsWith('o3') || m.startsWith('o4');
}

function formatNowContext(nowIso) {
  const dt = nowIso ? new Date(nowIso) : new Date();
  const safeDate = Number.isNaN(dt.getTime()) ? new Date() : dt;
  const pad = (n) => String(n).padStart(2, '0');
  const y = safeDate.getFullYear();
  const m = pad(safeDate.getMonth() + 1);
  const d = pad(safeDate.getDate());
  const hh = pad(safeDate.getHours());
  const mm = pad(safeDate.getMinutes());
  const weekdays = ['周日', '周一', '周二', '周三', '周四', '周五', '周六'];
  const wd = weekdays[safeDate.getDay()];
  return `${y}-${m}-${d} ${hh}:${mm} (${wd})`;
}

function extractJsonPayload(rawText) {
  const text = String(rawText || '').trim();
  if (!text) return null;

  const tryParse = (s) => {
    try {
      return JSON.parse(s);
    } catch {
      return null;
    }
  };

  let parsed = tryParse(text);
  if (parsed !== null) return parsed;

  const fenceMatch = text.match(/```(?:json)?\s*([\s\S]*?)```/i);
  if (fenceMatch && fenceMatch[1]) {
    parsed = tryParse(fenceMatch[1].trim());
    if (parsed !== null) return parsed;
  }

  const firstObj = text.indexOf('{');
  const lastObj = text.lastIndexOf('}');
  if (firstObj !== -1 && lastObj > firstObj) {
    parsed = tryParse(text.slice(firstObj, lastObj + 1));
    if (parsed !== null) return parsed;
  }

  const firstArr = text.indexOf('[');
  const lastArr = text.lastIndexOf(']');
  if (firstArr !== -1 && lastArr > firstArr) {
    parsed = tryParse(text.slice(firstArr, lastArr + 1));
    if (parsed !== null) return parsed;
  }

  return null;
}

function sanitizeQuadrant(q) {
  const n = Number(q);
  if (n >= 1 && n <= 4) return Math.round(n);
  return 2;
}

function sanitizeScore(s) {
  const n = Number(s);
  if (!Number.isFinite(n)) return 60;
  return Math.max(1, Math.min(100, Math.round(n)));
}

function sanitizeDeadlineIso(raw) {
  const str = String(raw || '').trim();
  if (!str) return '';
  if (/^\d{4}-\d{2}-\d{2} \d{2}:\d{2}$/.test(str)) return str;
  if (/^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}/.test(str)) {
    return `${str.slice(0, 10)} ${str.slice(11, 16)}`;
  }
  if (/^\d{4}-\d{2}-\d{2}$/.test(str)) return `${str} 23:59`;
  return '';
}

async function callChatCompletion({ baseUrl, apiKey, model, messages, maxTokens = 1600, timeoutMs = DEFAULT_TIMEOUT_MS }) {
  const endpoint = normalizeChatEndpoint(baseUrl);
  const payload = {
    model: String(model || 'deepseek-chat').trim(),
    messages,
    max_tokens: maxTokens,
  };
  if (!shouldOmitTemperature(payload.model)) {
    payload.temperature = 0.2;
  }

  const controller = new AbortController();
  const timer = setTimeout(() => controller.abort(), timeoutMs);
  const startedAt = Date.now();

  try {
    const resp = await fetch(endpoint, {
      method: 'POST',
      headers: {
        'Content-Type': 'application/json',
        Authorization: `Bearer ${apiKey}`,
      },
      body: JSON.stringify(payload),
      signal: controller.signal,
    });

    const rawBody = await resp.text();
    let json = null;
    try {
      json = JSON.parse(rawBody);
    } catch {
      // keep rawBody for error diagnostics
    }

    if (!resp.ok) {
      const errMsg =
        json?.error?.message ||
        json?.message ||
        rawBody.slice(0, 260) ||
        `HTTP ${resp.status}`;
      const err = new Error(`AI 服务请求失败 (${resp.status}): ${errMsg}`);
      err.status = resp.status >= 400 && resp.status < 500 ? 400 : 502;
      throw err;
    }

    const content = json?.choices?.[0]?.message?.content;
    if (typeof content !== 'string' || !content.trim()) {
      const err = new Error('AI 服务返回内容为空');
      err.status = 502;
      throw err;
    }

    return {
      endpoint,
      model: payload.model,
      content: content.trim(),
      latencyMs: Date.now() - startedAt,
    };
  } catch (e) {
    if (e.name === 'AbortError') {
      const err = new Error('AI 请求超时，请稍后重试或检查模型服务响应速度');
      err.status = 504;
      throw err;
    }
    throw e;
  } finally {
    clearTimeout(timer);
  }
}

function resolveAiRuntimeConfig(ctx, userId, body) {
  const saved = loadDecryptedCloudConfig(ctx, userId).config || {};
  const baseUrl = String(body?.baseUrl || saved.AiBaseUrl || '').trim();
  const model = String(body?.model || saved.AiModel || 'deepseek-chat').trim();
  const incomingKey = typeof body?.apiKey === 'string' ? body.apiKey.trim() : '';
  const apiKey =
    incomingKey && incomingKey !== KEEP_EXISTING_SENTINEL
      ? incomingKey
      : String(saved.AiApiKey || '').trim();

  return {
    baseUrl: baseUrl || 'https://api.deepseek.com',
    model: model || 'deepseek-chat',
    apiKey,
    providerPreset: saved.AiProviderPreset || 'deepseek',
  };
}

async function handleAiRoute(req, res, ctx, pathname, readJsonBody, sendJson) {
  if (!pathname.startsWith('/api/ai/')) return false;

  const user = getAuthUser(req, ctx);
  if (!user) {
    sendJson(res, 401, { ok: false, error: '请先登录后再使用云端 AI 功能' });
    return true;
  }

  if (pathname === '/api/ai/test' && req.method === 'POST') {
    let body = {};
    try {
      body = await readJsonBody(req, 64 * 1024);
    } catch (e) {
      sendJson(res, 400, { ok: false, error: e.message });
      return true;
    }

    const cfg = resolveAiRuntimeConfig(ctx, user.id, body);
    if (!cfg.apiKey) {
      sendJson(res, 400, { ok: false, error: '尚未配置 AI API Key，请先在设置中保存 Key' });
      return true;
    }

    try {
      const result = await callChatCompletion({
        baseUrl: cfg.baseUrl,
        apiKey: cfg.apiKey,
        model: cfg.model,
        maxTokens: 32,
        timeoutMs: 25000,
        messages: [
          { role: 'system', content: 'You are a concise healthcheck assistant.' },
          { role: 'user', content: 'Reply with OK only.' },
        ],
      });
      sendJson(res, 200, {
        ok: true,
        model: result.model,
        endpoint: result.endpoint,
        reply: result.content,
        latencyMs: result.latencyMs,
      });
    } catch (e) {
      sendJson(res, e.status || 502, { ok: false, error: e.message });
    }
    return true;
  }

  if (pathname === '/api/ai/extract' && req.method === 'POST') {
    let body = {};
    try {
      body = await readJsonBody(req, 12 * 1024 * 1024);
    } catch (e) {
      sendJson(res, 400, { ok: false, error: e.message });
      return true;
    }

    const text = String(body.text || '').trim();
    const imageBase64 = String(body.imageBase64 || '').trim();
    const mimeType = String(body.mimeType || 'image/jpeg').trim() || 'image/jpeg';

    if (!text && !imageBase64) {
      sendJson(res, 400, { ok: false, error: '请输入文本描述或上传/粘贴截图' });
      return true;
    }

    const cfg = resolveAiRuntimeConfig(ctx, user.id, body);
    if (!cfg.apiKey) {
      sendJson(res, 400, { ok: false, error: '尚未配置 AI API Key，请先在设置中保存 Key' });
      return true;
    }

    const nowText = formatNowContext(body.nowIso);
    const systemPrompt = [
      '你是 DesktopMemo 的智能日程与待办提取助手。',
      `当前参考时间：${nowText}。请据此精确推断所有相对时间（如“今晚”“明天下午3点”“下周五前”）。`,
      '请分析用户的文字或截图，提取出所有明确的待办事项或日程安排，并仅输出严格的 JSON 对象：',
      '{',
      '  "reply": "用简短中文总结提取结果或给用户的建议",',
      '  "tasks": [',
      '    {',
      '      "title": "简明任务标题（不超过40字）",',
      '      "notes": "补充说明、地点或关键细节（无则空字符串）",',
      '      "deadlineIso": "yyyy-MM-dd HH:mm 或空字符串",',
      '      "quadrant": 1,',
      '      "aiReason": "归类到该四象限的简短理由"',
      '    }',
      '  ]',
      '}',
      '四象限约定：1=重要且紧急，2=重要不紧急，3=紧急不重要，4=不重要不紧急。只输出 JSON，不要多余前后缀。',
    ].join('\n');

    const userContent = imageBase64
      ? [
          {
            type: 'text',
            text: text || '请识别这张图片中的所有通知、作业、DDL或日程，提取为结构化待办事项。',
          },
          {
            type: 'image_url',
            image_url: {
              url: imageBase64.startsWith('data:')
                ? imageBase64
                : `data:${mimeType};base64,${imageBase64}`,
            },
          },
        ]
      : text;

    try {
      const result = await callChatCompletion({
        baseUrl: cfg.baseUrl,
        apiKey: cfg.apiKey,
        model: cfg.model,
        maxTokens: 1800,
        messages: [
          { role: 'system', content: systemPrompt },
          { role: 'user', content: userContent },
        ],
      });

      const parsed = extractJsonPayload(result.content);
      const rawTasks = Array.isArray(parsed)
        ? parsed
        : Array.isArray(parsed?.tasks)
          ? parsed.tasks
          : [];

      const tasks = rawTasks
        .filter((t) => t && String(t.title || '').trim())
        .slice(0, 30)
        .map((t) => ({
          title: String(t.title).trim().slice(0, 120),
          notes: String(t.notes || '').trim().slice(0, 600),
          deadlineIso: sanitizeDeadlineIso(t.deadlineIso),
          quadrant: sanitizeQuadrant(t.quadrant),
          aiReason: String(t.aiReason || 'AI 提取').trim().slice(0, 160),
        }));

      const reply =
        typeof parsed?.reply === 'string' && parsed.reply.trim()
          ? parsed.reply.trim()
          : tasks.length > 0
            ? `已为你识别并提取 ${tasks.length} 条待办/日程。`
            : result.content;

      sendJson(res, 200, {
        ok: true,
        model: result.model,
        latencyMs: result.latencyMs,
        reply,
        tasks,
      });
    } catch (e) {
      sendJson(res, e.status || 502, { ok: false, error: e.message });
    }
    return true;
  }

  if (pathname === '/api/ai/extract-parcels' && req.method === 'POST') {
    let body = {};
    try {
      body = await readJsonBody(req, 12 * 1024 * 1024);
    } catch (e) {
      sendJson(res, 400, { ok: false, error: e.message });
      return true;
    }

    const text = String(body.text || '').trim();
    const imageBase64 = String(body.imageBase64 || '').trim();
    const mimeType = String(body.mimeType || 'image/jpeg').trim() || 'image/jpeg';

    if (!text && !imageBase64) {
      sendJson(res, 400, { ok: false, error: '请粘贴取件短信或上传/粘贴取件截图' });
      return true;
    }

    const cfg = resolveAiRuntimeConfig(ctx, user.id, body);
    if (!cfg.apiKey) {
      sendJson(res, 400, { ok: false, error: '尚未配置 AI API Key，请先在设置中保存 Key' });
      return true;
    }

    const systemPrompt = [
      '你是 DesktopMemo 的快递取件码提取助手。',
      '请仔细识别用户提供的短信、聊天文字或截图（如菜鸟、丰巢、兔喜、京东、顺丰、微信通知等）中的每一条快递取件信息。',
      '支持一次提取多条包裹，并仅输出严格的 JSON 对象：',
      '{',
      '  "reply": "简要中文说明识别结果",',
      '  "parcels": [',
      '    {',
      '      "code": "取件码（必填，如 3-2-1048 或 682491）",',
      '      "station": "驿站或快递柜位置（如 北门菜鸟驿站）",',
      '      "courier": "快递品牌或平台（如 顺丰 / 菜鸟驿站 / 丰巢）",',
      '      "note": "简短备注（如商品、尾号或楼栋，无则空字符串）"',
      '    }',
      '  ]',
      '}',
      '要求：忽略广告、链接与无关通知；取件码保留原始连字符与字母数字；只输出 JSON，不要多余前后缀。',
    ].join('\n');

    const userContent = imageBase64
      ? [
          {
            type: 'text',
            text: text || '请识别这张图片中的所有快递取件码、驿站位置、快递品牌和备注信息。',
          },
          {
            type: 'image_url',
            image_url: {
              url: imageBase64.startsWith('data:')
                ? imageBase64
                : `data:${mimeType};base64,${imageBase64}`,
            },
          },
        ]
      : text;

    try {
      const result = await callChatCompletion({
        baseUrl: cfg.baseUrl,
        apiKey: cfg.apiKey,
        model: cfg.model,
        maxTokens: 1600,
        messages: [
          { role: 'system', content: systemPrompt },
          { role: 'user', content: userContent },
        ],
      });

      const parsed = extractJsonPayload(result.content);
      const rawParcels = Array.isArray(parsed)
        ? parsed
        : Array.isArray(parsed?.parcels)
          ? parsed.parcels
          : [];

      const parcels = rawParcels
        .filter((p) => p && String(p.code || '').trim())
        .slice(0, 20)
        .map((p) => ({
          code: String(p.code).trim().slice(0, 40),
          station: String(p.station || '').trim().slice(0, 80) || '待确认驿站',
          courier: String(p.courier || '').trim().slice(0, 30) || '快递',
          note: String(p.note || '').trim().slice(0, 80),
        }));

      const reply =
        typeof parsed?.reply === 'string' && parsed.reply.trim()
          ? parsed.reply.trim()
          : parcels.length > 0
            ? `已识别出 ${parcels.length} 个待取包裹。`
            : '未识别到明确的取件码，请检查文字或截图是否清晰。';

      sendJson(res, 200, {
        ok: true,
        model: result.model,
        latencyMs: result.latencyMs,
        reply,
        parcels,
      });
    } catch (e) {
      sendJson(res, e.status || 502, { ok: false, error: e.message });
    }
    return true;
  }

  if (pathname === '/api/ai/sort' && req.method === 'POST') {
    let body = {};
    try {
      body = await readJsonBody(req, 512 * 1024);
    } catch (e) {
      sendJson(res, 400, { ok: false, error: e.message });
      return true;
    }

    const cfg = resolveAiRuntimeConfig(ctx, user.id, body);
    if (!cfg.apiKey) {
      sendJson(res, 400, { ok: false, error: '尚未配置 AI API Key，请先在设置中保存 Key' });
      return true;
    }

    let sourceTasks = Array.isArray(body.tasks) ? body.tasks : null;
    if (!sourceTasks) {
      const row = getOrInitSyncRow(ctx, user.id);
      sourceTasks = (row.data?.Tasks || []).filter((t) => t && !t.Completed);
    }

    const activeTasks = sourceTasks
      .filter((t) => t && t.Id && !t.Completed && String(t.Title || '').trim())
      .slice(0, 80);

    if (activeTasks.length === 0) {
      sendJson(res, 200, { ok: true, assignments: [], message: '暂无需要排序的未完成任务' });
      return true;
    }

    const compactTasks = activeTasks.map((t) => ({
      id: String(t.Id),
      title: String(t.Title || '').slice(0, 100),
      notes: String(t.Notes || '').slice(0, 180),
      deadlineIso: String(t.DeadlineIso || ''),
      currentQuadrant: Number(t.Quadrant || 0),
    }));

    const nowText = formatNowContext(body.nowIso);
    const systemPrompt = [
      '你是时间管理与艾森豪威尔四象限专家。',
      `当前参考时间：${nowText}。`,
      '请对输入的所有未完成任务评估重要度与紧迫度，并输出严格的 JSON 对象：',
      '{',
      '  "assignments": [',
      '    { "id": "原任务id", "quadrant": 1, "aiScore": 88, "aiReason": "15字以内的中文依据" }',
      '  ]',
      '}',
      'quadrant 定义：1=重要且紧急，2=重要不紧急，3=紧急不重要，4=不重要不紧急。aiScore 为 1-100 整数。仅输出 JSON。',
    ].join('\n');

    try {
      const result = await callChatCompletion({
        baseUrl: cfg.baseUrl,
        apiKey: cfg.apiKey,
        model: cfg.model,
        maxTokens: 2200,
        messages: [
          { role: 'system', content: systemPrompt },
          { role: 'user', content: JSON.stringify({ tasks: compactTasks }) },
        ],
      });

      const parsed = extractJsonPayload(result.content);
      const rawList = Array.isArray(parsed)
        ? parsed
        : Array.isArray(parsed?.assignments)
          ? parsed.assignments
          : [];

      const validIdSet = new Set(compactTasks.map((t) => t.id));
      const assignments = rawList
        .filter((a) => a && validIdSet.has(String(a.id || '')))
        .map((a) => ({
          id: String(a.id),
          quadrant: sanitizeQuadrant(a.quadrant),
          aiScore: sanitizeScore(a.aiScore),
          aiReason: String(a.aiReason || 'AI 已分类').trim().slice(0, 120),
        }));

      sendJson(res, 200, {
        ok: true,
        model: result.model,
        latencyMs: result.latencyMs,
        assignments,
      });
    } catch (e) {
      sendJson(res, e.status || 502, { ok: false, error: e.message });
    }
    return true;
  }

  sendJson(res, 404, { ok: false, error: '未知 AI 接口' });
  return true;
}

module.exports = {
  normalizeChatEndpoint,
  extractJsonPayload,
  handleAiRoute,
};
