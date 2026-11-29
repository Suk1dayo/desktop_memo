const crypto = require('node:crypto');

const ALPHABET = 'ABCDEFGHJKLMNPQRSTUVWXYZ23456789';
const COLORS = ['#C96442', '#1F1E1C', '#2B5B84', '#5A4A3A', '#3D6B4F'];

function escapeXml(s) {
  return String(s).replace(/[<>&'"]/g, (ch) => {
    if (ch === '<') return '&lt;';
    if (ch === '>') return '&gt;';
    if (ch === '&') return '&amp;';
    if (ch === "'") return '&apos;';
    return '&quot;';
  });
}

class CaptchaStore {
  constructor(ttlMs = 5 * 60 * 1000, maxEntries = 2000) {
    this.ttlMs = ttlMs;
    this.maxEntries = maxEntries;
    this.items = new Map();
  }

  prune() {
    const now = Date.now();
    for (const [id, entry] of this.items.entries()) {
      if (entry.expiresAt <= now) {
        this.items.delete(id);
      }
    }
    while (this.items.size > this.maxEntries) {
      const oldestKey = this.items.keys().next().value;
      if (!oldestKey) break;
      this.items.delete(oldestKey);
    }
  }

  create() {
    this.prune();
    let code = '';
    for (let i = 0; i < 4; i++) {
      code += ALPHABET[crypto.randomInt(0, ALPHABET.length)];
    }
    const id = crypto.randomBytes(12).toString('hex');
    const expiresAt = Date.now() + this.ttlMs;
    this.items.set(id, { answerLower: code.toLowerCase(), expiresAt });
    return {
      captchaId: id,
      svg: this.renderSvg(code),
      expiresInSeconds: Math.floor(this.ttlMs / 1000),
      // Helper exposed only via test hook if explicitly requested inside in-process unit test
      _code: code,
    };
  }

  renderSvg(code) {
    const width = 136;
    const height = 44;
    const lines = [];
    for (let i = 0; i < 3; i++) {
      const y1 = crypto.randomInt(6, height - 6);
      const y2 = crypto.randomInt(6, height - 6);
      const cy = crypto.randomInt(4, height - 4);
      const color = COLORS[crypto.randomInt(0, COLORS.length)];
      lines.push(
        `<path d="M 4 ${y1} Q ${Math.floor(width / 2)} ${cy} ${width - 4} ${y2}" fill="none" stroke="${color}" stroke-opacity="0.28" stroke-width="1.6"/>`
      );
    }
    const dots = [];
    for (let i = 0; i < 16; i++) {
      const cx = crypto.randomInt(4, width - 4);
      const cy = crypto.randomInt(4, height - 4);
      const r = (crypto.randomInt(10, 22) / 10).toFixed(1);
      dots.push(`<circle cx="${cx}" cy="${cy}" r="${r}" fill="#9E998E" fill-opacity="0.35"/>`);
    }
    const chars = [];
    for (let i = 0; i < code.length; i++) {
      const x = 18 + i * 28 + crypto.randomInt(-3, 4);
      const y = 30 + crypto.randomInt(-3, 4);
      const rot = crypto.randomInt(-18, 19);
      const color = COLORS[crypto.randomInt(0, COLORS.length)];
      chars.push(
        `<text x="${x}" y="${y}" transform="rotate(${rot} ${x} ${y})" font-family="Consolas, 'Courier New', monospace" font-size="24" font-weight="700" fill="${color}">${escapeXml(code[i])}</text>`
      );
    }
    return [
      `<svg xmlns="http://www.w3.org/2000/svg" width="${width}" height="${height}" viewBox="0 0 ${width} ${height}" role="img" aria-label="图形验证码">`,
      `<rect width="${width}" height="${height}" rx="8" fill="#F4F1EA"/>`,
      ...lines,
      ...dots,
      ...chars,
      '</svg>',
    ].join('');
  }

  verifyAndConsume(captchaId, userInput) {
    this.prune();
    if (!captchaId || typeof captchaId !== 'string') return false;
    const entry = this.items.get(captchaId);
    // Always consume on first attempt to prevent brute force replay
    this.items.delete(captchaId);
    if (!entry) return false;
    if (entry.expiresAt <= Date.now()) return false;
    const normalized = String(userInput || '').trim().toLowerCase();
    return normalized.length === 4 && normalized === entry.answerLower;
  }
}

class RateLimiter {
  constructor() {
    this.buckets = new Map();
  }

  allow(key, maxRequests, windowMs) {
    const now = Date.now();
    const cutoff = now - windowMs;
    const list = (this.buckets.get(key) || []).filter((ts) => ts > cutoff);
    if (list.length >= maxRequests) {
      this.buckets.set(key, list);
      return false;
    }
    list.push(now);
    this.buckets.set(key, list);
    if (this.buckets.size > 5000) {
      for (const [k, v] of this.buckets.entries()) {
        if (!v.length || v[v.length - 1] <= cutoff) {
          this.buckets.delete(k);
        }
      }
    }
    return true;
  }

  isBlocked(key, maxFailures, windowMs) {
    const now = Date.now();
    const cutoff = now - windowMs;
    const list = (this.buckets.get(key) || []).filter((ts) => ts > cutoff);
    this.buckets.set(key, list);
    return list.length >= maxFailures;
  }

  recordFailure(key) {
    const list = this.buckets.get(key) || [];
    list.push(Date.now());
    this.buckets.set(key, list);
  }

  reset(key) {
    this.buckets.delete(key);
  }
}

module.exports = {
  CaptchaStore,
  RateLimiter,
};
