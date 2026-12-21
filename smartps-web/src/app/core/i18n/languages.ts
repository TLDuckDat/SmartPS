/** Ngôn ngữ hỗ trợ (giống app desktop); tiếng Việt là mặc định. */
export const LANGUAGES = [
  { code: 'vi', label: 'Tiếng Việt' },
  { code: 'en', label: 'English' },
  { code: 'ja', label: '日本語' },
] as const;

export type LanguageCode = (typeof LANGUAGES)[number]['code'];

export const DEFAULT_LANGUAGE: LanguageCode = 'vi';

const COOKIE_NAME = 'smartps_lang';
const ONE_YEAR_SECONDS = 365 * 24 * 60 * 60;

/** Ngôn ngữ khách đã chọn lần trước (cookie tuỳ chọn giao diện, không chứa phiên) để tải lại trang không bị về tiếng Việt. */
export function storedLanguage(): LanguageCode {
  const match = new RegExp(`(?:^|; )${COOKIE_NAME}=([^;]*)`).exec(document.cookie);
  return LANGUAGES.find((l) => l.code === match?.[1])?.code ?? DEFAULT_LANGUAGE;
}

export function rememberLanguage(code: string): void {
  document.cookie = `${COOKIE_NAME}=${code}; max-age=${ONE_YEAR_SECONDS}; path=/; SameSite=Lax`;
}
