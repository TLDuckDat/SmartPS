/**
 * Tạo nội dung file văn bản (.txt) chứa 10 mã khôi phục MFA và tải xuống máy người dùng.
 */
export function buildRecoveryCodesText(
  codes: readonly string[],
  username?: string | null,
  createdAt = new Date(),
): string {
  const pad = (n: number) => String(n).padStart(2, '0');
  const stamp =
    `${createdAt.getFullYear()}-${pad(createdAt.getMonth() + 1)}-${pad(createdAt.getDate())} ` +
    `${pad(createdAt.getHours())}:${pad(createdAt.getMinutes())}`;

  const lines = ['SmartPS - Ma khoi phuc xac thuc hai lop (MFA)'];
  if (username?.trim()) {
    lines.push(`Tai khoan: ${username.trim()}`);
  }
  lines.push(`Ngay tao: ${stamp}`);
  lines.push('');
  lines.push('Moi ma chi dung duoc mot lan khi mat thiet bi Authenticator:');
  lines.push('');
  lines.push(...codes);
  lines.push('');
  return lines.join('\r\n');
}

export function buildRecoveryCodesFilename(username?: string | null): string {
  const clean = (username ?? '')
    .trim()
    .toLowerCase()
    .replace(/[^a-z0-9._-]+/g, '-');
  return clean ? `smartps-recovery-codes-${clean}.txt` : 'smartps-recovery-codes.txt';
}

export function downloadRecoveryCodesTxt(
  codes: readonly string[],
  username?: string | null,
  createdAt = new Date(),
): void {
  const content = buildRecoveryCodesText(codes, username, createdAt);
  const blob = new Blob([content], { type: 'text/plain;charset=utf-8' });
  const url = URL.createObjectURL(blob);
  const link = document.createElement('a');
  link.href = url;
  link.download = buildRecoveryCodesFilename(username);
  link.style.display = 'none';
  document.body.appendChild(link);
  try {
    link.click();
  } finally {
    document.body.removeChild(link);
    URL.revokeObjectURL(url);
  }
}
