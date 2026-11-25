import { createHmac } from 'node:crypto';

/** TOTP RFC 6238 (SHA-1, 6 số, 30 giây) – như ứng dụng Authenticator, dùng cho E2E. */
export function totp(secretBase32: string, at: Date = new Date()): string {
  const key = base32Decode(secretBase32);
  const counter = Buffer.alloc(8);
  counter.writeBigUInt64BE(BigInt(Math.floor(at.getTime() / 1000 / 30)));
  const digest = createHmac('sha1', key).update(counter).digest();
  const offset = digest[digest.length - 1]! & 0x0f;
  const code = (digest.readUInt32BE(offset) & 0x7fffffff) % 1_000_000;
  return code.toString().padStart(6, '0');
}

function base32Decode(input: string): Buffer {
  const alphabet = 'ABCDEFGHIJKLMNOPQRSTUVWXYZ234567';
  let bits = '';
  for (const char of input.replace(/=+$/, '').toUpperCase()) {
    const value = alphabet.indexOf(char);
    if (value < 0) {
      throw new Error('Invalid base32 secret');
    }
    bits += value.toString(2).padStart(5, '0');
  }

  const bytes: number[] = [];
  for (let i = 0; i + 8 <= bits.length; i += 8) {
    bytes.push(parseInt(bits.slice(i, i + 8), 2));
  }
  return Buffer.from(bytes);
}

/** Chờ sang bước 30 giây mới để không bị chặn "dùng lại mã" khi test chạy liền nhau. */
export async function waitForFreshTotpWindow(): Promise<void> {
  const secondsIntoWindow = (Date.now() / 1000) % 30;
  await new Promise((resolve) => setTimeout(resolve, (30 - secondsIntoWindow + 1) * 1000));
}
