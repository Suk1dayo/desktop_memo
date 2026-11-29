const net = require('node:net');
const tls = require('node:tls');
const crypto = require('node:crypto');

function createSmtpLineReader(socket, getStage) {
  let buffer = '';
  let closed = false;
  const lineWaiters = [];
  const lines = [];

  function onData(chunk) {
    buffer += chunk.toString('utf8');
    let idx;
    while ((idx = buffer.indexOf('\n')) !== -1) {
      const rawLine = buffer.slice(0, idx).replace(/\r$/, '');
      buffer = buffer.slice(idx + 1);
      if (lineWaiters.length > 0) {
        lineWaiters.shift().resolve(rawLine);
      } else {
        lines.push(rawLine);
      }
    }
  }

  function onError(err) {
    closed = true;
    while (lineWaiters.length > 0) {
      lineWaiters.shift().reject(err);
    }
  }

  function onClose() {
    closed = true;
    while (lineWaiters.length > 0) {
      lineWaiters.shift().reject(new Error(`SMTP connection closed unexpectedly (stage: ${getStage()})`));
    }
  }

  function onTimeout() {
    socket.destroy(new Error(`SMTP socket timeout (stage: ${getStage()})`));
  }

  function attach(sock) {
    socket = sock;
    sock.setTimeout(15000);
    sock.on('timeout', onTimeout);
    sock.on('data', onData);
    sock.on('error', onError);
    sock.on('close', onClose);
  }

  function detach(sock) {
    sock.setTimeout(0);
    sock.off('timeout', onTimeout);
    sock.off('data', onData);
    sock.off('error', onError);
    sock.off('close', onClose);
  }

  attach(socket);

  async function nextLine() {
    if (lines.length > 0) return lines.shift();
    if (closed) throw new Error(`SMTP connection is closed (stage: ${getStage()})`);
    return new Promise((resolve, reject) => {
      lineWaiters.push({ resolve, reject });
    });
  }

  async function readResponse() {
    const collected = [];
    while (true) {
      const line = await nextLine();
      collected.push(line);
      if (/^\d{3} /.test(line) || line.length === 3) {
        const code = Number(line.slice(0, 3));
        return { code, message: collected.join('\n') };
      }
    }
  }

  async function sendCmd(cmd, expectedCodes) {
    socket.write(`${cmd}\r\n`, 'utf8');
    const res = await readResponse();
    if (!expectedCodes.includes(res.code)) {
      const err = new Error(`SMTP command "${cmd.split(' ')[0]}" failed (${res.code}): ${res.message}`);
      err.smtpCode = res.code;
      throw err;
    }
    return res;
  }

  function swapSocket(newSock) {
    detach(socket);
    attach(newSock);
  }

  return {
    getSocket: () => socket,
    swapSocket,
    readResponse,
    sendCmd,
  };
}

function encodeMimeSubject(text) {
  return `=?UTF-8?B?${Buffer.from(String(text), 'utf8').toString('base64')}?=`;
}

function dotStuff(body) {
  return String(body)
    .replace(/\r?\n/g, '\r\n')
    .split('\r\n')
    .map((line) => (line.startsWith('.') ? `.${line}` : line))
    .join('\r\n');
}

function connectSocketWithReader({ useDirectTls, host, port, getStage }) {
  return new Promise((resolve, reject) => {
    let settled = false;
    const conn = useDirectTls
      ? tls.connect({ host, port, servername: host })
      : net.connect({ host, port });

    conn.setTimeout(15000);

    const onTimeout = () => {
      if (settled) return;
      settled = true;
      conn.destroy(new Error(`SMTP connect timeout (${host}:${port}, stage: ${getStage()})`));
    };
    const onErr = (err) => {
      if (settled) return;
      settled = true;
      reject(err);
    };
    const readyEvent = useDirectTls ? 'secureConnect' : 'connect';
    const onReady = () => {
      if (settled) return;
      settled = true;
      conn.off('timeout', onTimeout);
      conn.off('error', onErr);
      // Attach reader immediately in the connect callback so fast 220 banners are never missed
      const reader = createSmtpLineReader(conn, getStage);
      resolve({ sock: conn, reader });
    };

    conn.once('timeout', onTimeout);
    conn.once('error', onErr);
    conn.once(readyEvent, onReady);
  });
}

async function sendSmtpRaw(smtpCfg, { to, subject, htmlBody }) {
  const host = String(smtpCfg.host || '').trim();
  const port = Number(smtpCfg.port) || (smtpCfg.secure ? 465 : 587);
  const useDirectTls = Boolean(smtpCfg.secure);
  const user = String(smtpCfg.user || '').trim();
  const pass = String(smtpCfg.pass || '');
  const fromEmail = String(smtpCfg.fromEmail || user).trim();
  const fromName = String(smtpCfg.fromName || 'DesktopMemo').trim();

  let stage = 'connect';
  const getStage = () => stage;

  let { sock, reader } = await connectSocketWithReader({ useDirectTls, host, port, getStage });

  try {
    stage = 'greeting';
    const greet = await reader.readResponse();
    if (greet.code !== 220) {
      throw new Error(`SMTP greeting failed (${greet.code}): ${greet.message}`);
    }

    stage = 'EHLO';
    const ehloRes = await reader.sendCmd('EHLO desktopmemo.cloud', [250]);
    if (!useDirectTls && /STARTTLS/i.test(ehloRes.message)) {
      stage = 'STARTTLS';
      await reader.sendCmd('STARTTLS', [220]);
      sock = await new Promise((resolve, reject) => {
        const upgraded = tls.connect({ socket: sock, servername: host });
        upgraded.setTimeout(15000);
        upgraded.once('error', reject);
        upgraded.once('timeout', () => upgraded.destroy(new Error('SMTP STARTTLS handshake timeout')));
        upgraded.once('secureConnect', () => resolve(upgraded));
      });
      reader.swapSocket(sock);
      stage = 'EHLO_TLS';
      await reader.sendCmd('EHLO desktopmemo.cloud', [250]);
    }

    if (user) {
      stage = 'AUTH';
      try {
        await reader.sendCmd('AUTH LOGIN', [334]);
        await reader.sendCmd(Buffer.from(user, 'utf8').toString('base64'), [334]);
        await reader.sendCmd(Buffer.from(pass, 'utf8').toString('base64'), [235]);
      } catch (authErr) {
        if (authErr && (authErr.smtpCode === 500 || authErr.smtpCode === 502 || authErr.smtpCode === 504)) {
          const plainToken = Buffer.from(`\u0000${user}\u0000${pass}`, 'utf8').toString('base64');
          await reader.sendCmd(`AUTH PLAIN ${plainToken}`, [235]);
        } else {
          throw authErr;
        }
      }
    }

    stage = 'MAIL_FROM';
    await reader.sendCmd(`MAIL FROM:<${fromEmail}>`, [250]);
    stage = 'RCPT_TO';
    await reader.sendCmd(`RCPT TO:<${to}>`, [250, 251]);
    stage = 'DATA';
    await reader.sendCmd('DATA', [354]);

    stage = 'DATA_END';
    const domain = fromEmail.includes('@') ? fromEmail.split('@')[1] : 'desktopmemo.cloud';
    const messageId = `<${crypto.randomBytes(12).toString('hex')}@${domain}>`;
    const encodedFromName = encodeMimeSubject(fromName);
    const mimeContent = [
      `From: ${encodedFromName} <${fromEmail}>`,
      `To: <${to}>`,
      `Subject: ${encodeMimeSubject(subject)}`,
      `Date: ${new Date().toUTCString()}`,
      `Message-ID: ${messageId}`,
      'MIME-Version: 1.0',
      'Content-Type: text/html; charset=UTF-8',
      'Content-Transfer-Encoding: base64',
      '',
      Buffer.from(htmlBody, 'utf8').toString('base64').replace(/(.{76})/g, '$1\r\n').trimEnd(),
    ].join('\r\n');

    // Append SMTP DATA terminator AFTER dotStuff so the final "." is never escaped to ".."
    sock.write(dotStuff(mimeContent) + '\r\n.\r\n', 'utf8');
    const dataRes = await reader.readResponse();
    if (dataRes.code !== 250) {
      throw new Error(`SMTP DATA rejected (${dataRes.code}): ${dataRes.message}`);
    }

    stage = 'QUIT';
    try {
      await reader.sendCmd('QUIT', [221]);
    } catch {
      // Ignore QUIT error after successful delivery
    }
  } finally {
    if (sock && !sock.destroyed) sock.destroy();
  }
}

function buildVerificationEmailHtml({ siteName, purpose, code }) {
  const actionLabel = purpose === 'reset' ? '重置登录密码' : '注册 DesktopMemo 云端账号';
  return `<!doctype html>
<html lang="zh-CN">
<body style="margin:0;padding:24px;background:#FAF9F5;font-family:-apple-system,BlinkMacSystemFont,'Segoe UI','Microsoft YaHei UI',sans-serif;color:#1F1E1C;">
  <div style="max-width:480px;margin:0 auto;background:#FFFFFF;border:1px solid #E5E0D5;border-radius:16px;padding:28px;">
    <p style="margin:0 0 8px;font-size:13px;color:#706B61;">${siteName}</p>
    <h1 style="margin:0 0 14px;font-size:20px;">你的 6 位邮箱验证码</h1>
    <p style="margin:0 0 18px;font-size:14px;line-height:1.6;">你正在进行<strong>${actionLabel}</strong>，请在 10 分钟内输入以下验证码：</p>
    <div style="padding:14px 18px;background:#F4F1EA;border-radius:12px;text-align:center;font-size:28px;font-weight:700;letter-spacing:6px;color:#C96442;">${code}</div>
    <p style="margin:18px 0 0;font-size:12px;color:#706B61;line-height:1.6;">如非本人操作，请忽略此邮件，切勿将验证码泄露给他人。</p>
  </div>
</body>
</html>`;
}

async function sendVerificationCodeEmail(ctx, { email, purpose, code }) {
  const cfg = ctx.config;
  const siteName = (cfg.filing && cfg.filing.siteName) || 'DesktopMemo 桌面便签';
  const subject = purpose === 'reset'
    ? `[${siteName}] 找回密码验证码：${code}`
    : `[${siteName}] 注册验证码：${code}`;

  if (ctx.hooks && typeof ctx.hooks.onEmailCode === 'function') {
    ctx.hooks.onEmailCode({ email, purpose, code });
  }

  const smtp = cfg.smtp || {};
  const isConfigured = Boolean(smtp.enabled && smtp.host && smtp.user && smtp.pass);
  if (!isConfigured) {
    if (!ctx.config.security || ctx.config.security.allowDevCodeInConsole !== false) {
      console.log(`[SMTP 演示模式] -> ${email} (${purpose}) 验证码: ${code}`);
    }
    return { delivered: false, mode: 'console_demo' };
  }

  const htmlBody = buildVerificationEmailHtml({ siteName, purpose, code });
  await sendSmtpRaw(smtp, { to: email, subject, htmlBody });
  return { delivered: true, mode: 'smtp' };
}

module.exports = {
  sendVerificationCodeEmail,
  sendSmtpRaw,
};
