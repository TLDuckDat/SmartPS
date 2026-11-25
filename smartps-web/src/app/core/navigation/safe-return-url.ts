/**
 * Chỉ chấp nhận đường dẫn nội bộ cho returnUrl để chống open redirect
 * (CONVENTIONS.md §3.3): phải bắt đầu bằng "/" nhưng không phải "//" hoặc "/\" (URL tuyệt đối trá hình).
 */
export function safeReturnUrl(url: string | null | undefined, fallback: string): string {
  if (!url || !url.startsWith('/') || url.startsWith('//') || url.startsWith('/\\')) {
    return fallback;
  }

  return url;
}
