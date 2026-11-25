import { readdirSync, readFileSync, statSync } from 'node:fs';
import { join } from 'node:path';

/**
 * Đọc mã 6 số trong email dev (Email:Mode=File ghi .eml vào %ProgramData%\SmartPS\dev-mail).
 * Chỉ dùng cho E2E trên máy dev – production gửi SMTP thật.
 */
const MAIL_DIR =
  process.env['E2E_MAIL_DIR'] ??
  join(process.env['ProgramData'] ?? 'C:\\ProgramData', 'SmartPS', 'dev-mail');

export async function latestCode(recipient: string, timeoutMs = 10_000): Promise<string> {
  const deadline = Date.now() + timeoutMs;
  while (Date.now() < deadline) {
    const code = findCode(recipient);
    if (code) {
      return code;
    }
    await new Promise((resolve) => setTimeout(resolve, 250));
  }
  throw new Error(`No verification email for ${recipient} in ${MAIL_DIR}`);
}

function findCode(recipient: string): string | null {
  let files: string[];
  try {
    files = readdirSync(MAIL_DIR).filter((f) => f.endsWith('.eml'));
  } catch {
    return null;
  }

  const newestFirst = files
    .map((name) => ({ path: join(MAIL_DIR, name), time: statSync(join(MAIL_DIR, name)).mtimeMs }))
    .sort((a, b) => b.time - a.time);

  for (const file of newestFirst) {
    const text = decodeMime(readFileSync(file.path, 'latin1'));
    if (text.toLowerCase().includes(recipient.toLowerCase())) {
      return (
        /\b(\d{6})\b/.exec(
          text
            .split(/\r?\n\r?\n/)
            .slice(1)
            .join('\n'),
        )?.[1] ?? null
      );
    }
  }
  return null;
}

/** Giải mã thân MIME đủ để tìm mã: phần base64 và quoted-printable. */
function decodeMime(raw: string): string {
  return raw
    .split(/^--.*$/m)
    .map((part) => {
      const [headers, ...body] = part.split(/\r?\n\r?\n/);
      const content = body.join('\n');
      if (/content-transfer-encoding:\s*base64/i.test(headers ?? '')) {
        return Buffer.from(content.replace(/\s+/g, ''), 'base64').toString('utf8');
      }
      if (/content-transfer-encoding:\s*quoted-printable/i.test(headers ?? '')) {
        return content
          .replace(/=\r?\n/g, '')
          .replace(/=([0-9A-F]{2})/gi, (_, h: string) => String.fromCharCode(parseInt(h, 16)));
      }
      return part;
    })
    .join('\n');
}
