const crypto = require('node:crypto');
const fs = require('node:fs');

function base64UrlEncode(input) {
  const buf = Buffer.isBuffer(input) ? input : Buffer.from(String(input), 'utf8');
  return buf.toString('base64').replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/g, '');
}

function base64UrlDecode(str) {
  const padLen = (4 - (str.length % 4)) % 4;
  const normalized = str.replace(/-/g, '+').replace(/_/g, '/') + '='.repeat(padLen);
  return Buffer.from(normalized, 'base64');
}

function safeEqualStr(a, b) {
  const bufA = Buffer.from(String(a || ''), 'utf8');
  const bufB = Buffer.from(String(b || ''), 'utf8');
  if (bufA.length !== bufB.length) return false;
  return crypto.timingSafeEqual(bufA, bufB);
}

function hashPassword(password) {
  const salt = crypto.randomBytes(16).toString('hex');
  const derived = crypto.scryptSync(String(password), salt, 64).toString('hex');
  return `scrypt$${salt}$${derived}`;
}

function verifyPassword(password, stored) {
  if (typeof stored !== 'string' || !stored.startsWith('scrypt$')) return false;
  const parts = stored.split('$');
  if (parts.length !== 3) return false;
  const [, salt, expectedHex] = parts;
  if (!salt || !expectedHex) return false;
  const derived = crypto.scryptSync(String(password), salt, 64);
  const expected = Buffer.from(expectedHex, 'hex');
  if (derived.length !== expected.length) return false;
  return crypto.timingSafeEqual(derived, expected);
}

function signJwt(payload, secret, ttlSeconds) {
  const now = Math.floor(Date.now() / 1000);
  const header = { alg: 'HS256', typ: 'JWT' };
  const body = {
    ...payload,
    iat: now,
    exp: now + Math.max(60, Math.floor(ttlSeconds || 86400)),
  };
  const encodedHeader = base64UrlEncode(JSON.stringify(header));
  const encodedBody = base64UrlEncode(JSON.stringify(body));
  const signingInput = `${encodedHeader}.${encodedBody}`;
  const sig = crypto.createHmac('sha256', String(secret)).update(signingInput).digest();
  return `${signingInput}.${base64UrlEncode(sig)}`;
}

function verifyJwt(token, secret) {
  if (typeof token !== 'string' || !token) return null;
  const parts = token.split('.');
  if (parts.length !== 3) return null;
  const [encodedHeader, encodedBody, encodedSig] = parts;
  const signingInput = `${encodedHeader}.${encodedBody}`;
  const expectedSig = crypto.createHmac('sha256', String(secret)).update(signingInput).digest();
  let actualSig;
  try {
    actualSig = base64UrlDecode(encodedSig);
  } catch {
    return null;
  }
  if (expectedSig.length !== actualSig.length || !crypto.timingSafeEqual(expectedSig, actualSig)) {
    return null;
  }
  try {
    const header = JSON.parse(base64UrlDecode(encodedHeader).toString('utf8'));
    if (header.alg !== 'HS256') return null;
    const payload = JSON.parse(base64UrlDecode(encodedBody).toString('utf8'));
    const now = Math.floor(Date.now() / 1000);
    if (!payload || typeof payload !== 'object') return null;
    if (typeof payload.exp !== 'number' || payload.exp < now) return null;
    return payload;
  } catch {
    return null;
  }
}

function encryptJson(obj, masterKeyHex, aad = '') {
  const key = Buffer.from(String(masterKeyHex), 'hex');
  if (key.length !== 32) {
    throw new Error('AES-256-GCM masterKeyHex must be 32 bytes (64 hex chars)');
  }
  const iv = crypto.randomBytes(12);
  const cipher = crypto.createCipheriv('aes-256-gcm', key, iv);
  if (aad) {
    cipher.setAAD(Buffer.from(String(aad), 'utf8'));
  }
  const plaintext = Buffer.from(JSON.stringify(obj), 'utf8');
  const encrypted = Buffer.concat([cipher.update(plaintext), cipher.final()]);
  const authTag = cipher.getAuthTag();
  return {
    ciphertext: encrypted.toString('base64'),
    iv: iv.toString('base64'),
    authTag: authTag.toString('base64'),
  };
}

function decryptJson(record, masterKeyHex, aad = '') {
  const key = Buffer.from(String(masterKeyHex), 'hex');
  if (key.length !== 32) {
    throw new Error('AES-256-GCM masterKeyHex must be 32 bytes (64 hex chars)');
  }
  const iv = Buffer.from(String(record.iv), 'base64');
  const authTag = Buffer.from(String(record.authTag || record.auth_tag), 'base64');
  const ciphertext = Buffer.from(String(record.ciphertext), 'base64');
  const decipher = crypto.createDecipheriv('aes-256-gcm', key, iv);
  if (aad) {
    decipher.setAAD(Buffer.from(String(aad), 'utf8'));
  }
  decipher.setAuthTag(authTag);
  const decrypted = Buffer.concat([decipher.update(ciphertext), decipher.final()]);
  return JSON.parse(decrypted.toString('utf8'));
}

const ENVELOPE_MARKER = 'aes-256-gcm:v1';
const ATTACH_MAGIC = Buffer.from('DME1', 'ascii');

function isEncryptedEnvelope(raw) {
  if (typeof raw !== 'string' || !raw.trim()) return false;
  try {
    const parsed = JSON.parse(raw);
    return Boolean(
      parsed &&
      typeof parsed === 'object' &&
      parsed.__dm_enc === ENVELOPE_MARKER &&
      typeof parsed.iv === 'string' &&
      typeof parsed.authTag === 'string' &&
      typeof parsed.ciphertext === 'string'
    );
  } catch {
    return false;
  }
}

function encryptJsonEnvelope(obj, masterKeyHex, aad = '') {
  return JSON.stringify({
    __dm_enc: ENVELOPE_MARKER,
    ...encryptJson(obj, masterKeyHex, aad),
  });
}

function decryptJsonEnvelope(raw, masterKeyHex, aad = '', fallback = {}) {
  if (raw === null || raw === undefined) return fallback;
  if (typeof raw === 'string' && !raw.trim()) return fallback;
  const parsed = typeof raw === 'string' ? JSON.parse(raw) : raw;
  if (
    parsed &&
    typeof parsed === 'object' &&
    parsed.__dm_enc === ENVELOPE_MARKER &&
    typeof parsed.iv === 'string' &&
    typeof parsed.authTag === 'string' &&
    typeof parsed.ciphertext === 'string'
  ) {
    return decryptJson(parsed, masterKeyHex, aad);
  }
  return parsed && typeof parsed === 'object' ? parsed : fallback;
}

function isEncryptedBuffer(buf) {
  return Buffer.isBuffer(buf) && buf.length >= 32 && buf.subarray(0, 4).equals(ATTACH_MAGIC);
}

function encryptBuffer(plainBuf, masterKeyHex, aad = '') {
  const key = Buffer.from(String(masterKeyHex), 'hex');
  if (key.length !== 32) {
    throw new Error('AES-256-GCM masterKeyHex must be 32 bytes (64 hex chars)');
  }
  const input = Buffer.isBuffer(plainBuf) ? plainBuf : Buffer.from(plainBuf || '');
  const iv = crypto.randomBytes(12);
  const cipher = crypto.createCipheriv('aes-256-gcm', key, iv);
  if (aad) {
    cipher.setAAD(Buffer.from(String(aad), 'utf8'));
  }
  const encrypted = Buffer.concat([cipher.update(input), cipher.final()]);
  const authTag = cipher.getAuthTag();
  return Buffer.concat([ATTACH_MAGIC, iv, authTag, encrypted]);
}

function decryptBuffer(rawBuf, masterKeyHex, aad = '') {
  if (!Buffer.isBuffer(rawBuf)) return Buffer.alloc(0);
  if (!isEncryptedBuffer(rawBuf)) return rawBuf;
  const key = Buffer.from(String(masterKeyHex), 'hex');
  if (key.length !== 32) {
    throw new Error('AES-256-GCM masterKeyHex must be 32 bytes (64 hex chars)');
  }
  const iv = rawBuf.subarray(4, 16);
  const authTag = rawBuf.subarray(16, 32);
  const ciphertext = rawBuf.subarray(32);
  const decipher = crypto.createDecipheriv('aes-256-gcm', key, iv);
  if (aad) {
    decipher.setAAD(Buffer.from(String(aad), 'utf8'));
  }
  decipher.setAuthTag(authTag);
  return Buffer.concat([decipher.update(ciphertext), decipher.final()]);
}

function sha256Hex(input) {
  return crypto.createHash('sha256').update(input).digest('hex');
}

function sha256File(filePath) {
  const hash = crypto.createHash('sha256');
  const data = fs.readFileSync(filePath);
  hash.update(data);
  return hash.digest('hex');
}

function generateEmailCode() {
  return String(crypto.randomInt(100000, 1000000));
}

function generateUserId() {
  return 'u_' + crypto.randomBytes(8).toString('hex');
}

module.exports = {
  ENVELOPE_MARKER,
  safeEqualStr,
  hashPassword,
  verifyPassword,
  signJwt,
  verifyJwt,
  encryptJson,
  decryptJson,
  isEncryptedEnvelope,
  encryptJsonEnvelope,
  decryptJsonEnvelope,
  isEncryptedBuffer,
  encryptBuffer,
  decryptBuffer,
  sha256Hex,
  sha256File,
  generateEmailCode,
  generateUserId,
};
