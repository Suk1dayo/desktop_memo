const fs = require('node:fs');
const path = require('node:path');
const { DatabaseSync } = require('node:sqlite');

function createDatabase(dbPath) {
  fs.mkdirSync(path.dirname(dbPath), { recursive: true });
  const sqlite = new DatabaseSync(dbPath);

  sqlite.exec(`
    PRAGMA journal_mode = WAL;
    PRAGMA foreign_keys = ON;
    PRAGMA busy_timeout = 5000;

    CREATE TABLE IF NOT EXISTS users (
      id TEXT PRIMARY KEY,
      email TEXT NOT NULL UNIQUE,
      password_hash TEXT NOT NULL,
      nickname TEXT NOT NULL DEFAULT '',
      created_at TEXT NOT NULL,
      updated_at TEXT NOT NULL,
      last_login_at TEXT NOT NULL DEFAULT ''
    );

    CREATE TABLE IF NOT EXISTS email_codes (
      id INTEGER PRIMARY KEY AUTOINCREMENT,
      email TEXT NOT NULL,
      purpose TEXT NOT NULL,
      code_hash TEXT NOT NULL,
      expires_at INTEGER NOT NULL,
      used INTEGER NOT NULL DEFAULT 0,
      attempts INTEGER NOT NULL DEFAULT 0,
      created_at INTEGER NOT NULL
    );

    CREATE INDEX IF NOT EXISTS idx_email_codes_lookup
      ON email_codes (email, purpose, created_at DESC);

    CREATE TABLE IF NOT EXISTS user_sync_state (
      user_id TEXT PRIMARY KEY REFERENCES users(id) ON DELETE CASCADE,
      schema_version INTEGER NOT NULL DEFAULT 3,
      sync_version INTEGER NOT NULL DEFAULT 0,
      data_json TEXT NOT NULL,
      tombstones_json TEXT NOT NULL DEFAULT '{}',
      updated_at TEXT NOT NULL
    );

    CREATE TABLE IF NOT EXISTS user_cloud_config (
      user_id TEXT PRIMARY KEY REFERENCES users(id) ON DELETE CASCADE,
      ciphertext TEXT NOT NULL,
      iv TEXT NOT NULL,
      auth_tag TEXT NOT NULL,
      config_version INTEGER NOT NULL DEFAULT 1,
      updated_at TEXT NOT NULL
    );

    CREATE TABLE IF NOT EXISTS user_attachments (
      id INTEGER PRIMARY KEY AUTOINCREMENT,
      user_id TEXT NOT NULL REFERENCES users(id) ON DELETE CASCADE,
      file_name TEXT NOT NULL,
      mime_type TEXT NOT NULL,
      file_size INTEGER NOT NULL,
      sha256 TEXT NOT NULL,
      created_at TEXT NOT NULL,
      UNIQUE(user_id, file_name)
    );

    CREATE TABLE IF NOT EXISTS releases (
      id INTEGER PRIMARY KEY AUTOINCREMENT,
      platform TEXT NOT NULL,
      version TEXT NOT NULL,
      label TEXT NOT NULL DEFAULT '',
      changelog TEXT NOT NULL DEFAULT '',
      file_name TEXT NOT NULL DEFAULT '',
      download_url TEXT NOT NULL DEFAULT '',
      sha256 TEXT NOT NULL DEFAULT '',
      file_size INTEGER NOT NULL DEFAULT 0,
      is_mandatory INTEGER NOT NULL DEFAULT 0,
      is_latest INTEGER NOT NULL DEFAULT 1,
      published_at TEXT NOT NULL
    );

    CREATE INDEX IF NOT EXISTS idx_releases_platform
      ON releases (platform, is_latest, id DESC);

    CREATE TABLE IF NOT EXISTS admin_audit_logs (
      id INTEGER PRIMARY KEY AUTOINCREMENT,
      actor_email TEXT NOT NULL,
      action TEXT NOT NULL,
      detail TEXT NOT NULL DEFAULT '',
      ip TEXT NOT NULL DEFAULT '',
      created_at TEXT NOT NULL
    );

    CREATE INDEX IF NOT EXISTS idx_admin_audit_created
      ON admin_audit_logs (id DESC);

    CREATE TABLE IF NOT EXISTS user_oauth_bindings (
      id INTEGER PRIMARY KEY AUTOINCREMENT,
      user_id TEXT NOT NULL REFERENCES users(id) ON DELETE CASCADE,
      provider TEXT NOT NULL,
      openid TEXT NOT NULL,
      unionid TEXT NOT NULL DEFAULT '',
      nickname TEXT NOT NULL DEFAULT '',
      avatar_url TEXT NOT NULL DEFAULT '',
      bound_at TEXT NOT NULL,
      updated_at TEXT NOT NULL,
      UNIQUE(provider, openid),
      UNIQUE(user_id, provider)
    );

    CREATE INDEX IF NOT EXISTS idx_oauth_user
      ON user_oauth_bindings (user_id, provider);

    CREATE TABLE IF NOT EXISTS wechat_qr_sessions (
      ticket TEXT PRIMARY KEY,
      purpose TEXT NOT NULL DEFAULT 'login',
      status TEXT NOT NULL DEFAULT 'pending',
      requester_user_id TEXT NOT NULL DEFAULT '',
      confirmed_user_id TEXT NOT NULL DEFAULT '',
      openid TEXT NOT NULL DEFAULT '',
      unionid TEXT NOT NULL DEFAULT '',
      wx_nickname TEXT NOT NULL DEFAULT '',
      client_type TEXT NOT NULL DEFAULT 'web',
      expires_at INTEGER NOT NULL,
      created_at INTEGER NOT NULL,
      updated_at INTEGER NOT NULL
    );

    CREATE INDEX IF NOT EXISTS idx_wx_qr_expires
      ON wechat_qr_sessions (expires_at);
  `);

  function withTransaction(fn) {
    sqlite.exec('BEGIN IMMEDIATE');
    try {
      const result = fn(sqlite);
      sqlite.exec('COMMIT');
      return result;
    } catch (err) {
      try {
        sqlite.exec('ROLLBACK');
      } catch {
        // Ignore rollback failure when already rolled back
      }
      throw err;
    }
  }

  return {
    sqlite,
    withTransaction,
    close() {
      sqlite.close();
    },
  };
}

module.exports = {
  createDatabase,
};
