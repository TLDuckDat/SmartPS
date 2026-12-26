/** Định dạng hiển thị dùng chung (CONVENTIONS.md §3.5): tiền VND, ngày giờ theo múi giờ Việt Nam. */

export const VIETNAM_TIME_ZONE = 'Asia/Ho_Chi_Minh';

export type DisplayCurrency = 'VND' | 'USD' | 'JPY';

/** Số VND cho 1 đơn vị tiền, lấy từ máy chủ; null khi chưa có tỷ giá (thanh toán thực tế luôn bằng VND). */
export type VndRates = Readonly<Record<Exclude<DisplayCurrency, 'VND'>, number>> | null;

export function defaultCurrencyForLang(lang: string): DisplayCurrency {
  if (lang === 'en') {
    return 'USD';
  }
  if (lang === 'ja') {
    return 'JPY';
  }
  return 'VND';
}

const LOCALES: Record<string, string> = { vi: 'vi-VN', en: 'en-GB', ja: 'ja-JP' };

export function locale(lang: string): string {
  return LOCALES[lang] ?? 'vi-VN';
}

/** Server luôn trả thời gian UTC; chuỗi thiếu múi giờ được hiểu là UTC (không bao giờ theo giờ máy người xem). */
export function parseUtc(value: string): Date {
  return new Date(/[zZ]|[+-]\d{2}:\d{2}$/.test(value) ? value : `${value}Z`);
}

export function formatMoney(
  value: number | null | undefined,
  lang = 'vi',
  currency: DisplayCurrency = 'VND',
  rates: VndRates = null,
): string {
  if (value === null || value === undefined) {
    return '—';
  }

  // Chưa có tỷ giá thì hiển thị VND, không đoán số quy đổi
  if (currency === 'VND' || !rates) {
    return new Intl.NumberFormat(locale(lang), {
      style: 'currency',
      currency: 'VND',
      maximumFractionDigits: 0,
    }).format(value);
  }

  const converted = value / rates[currency];
  if (currency === 'USD') {
    return new Intl.NumberFormat(locale(lang), {
      style: 'currency',
      currency: 'USD',
      minimumFractionDigits: 2,
      maximumFractionDigits: 2,
    }).format(converted);
  }

  return new Intl.NumberFormat(locale(lang), {
    style: 'currency',
    currency: 'JPY',
    maximumFractionDigits: 0,
  }).format(Math.round(converted));
}

/** Số tiền rút gọn cho nhãn biểu đồ: 3.0tr (VND), US$114, ￥1.9万. */
export function formatShortMoney(value: number, lang: string, rates: VndRates): string {
  const currency = defaultCurrencyForLang(lang);
  if (currency !== 'VND' && rates) {
    return new Intl.NumberFormat(locale(lang), {
      style: 'currency',
      currency,
      notation: 'compact',
      maximumFractionDigits: value / rates[currency] < 1_000 ? 0 : 1,
    }).format(value / rates[currency]);
  }
  if (lang === 'ja' && value >= 10_000) {
    return `${Math.round(value / 10_000)}万`;
  }
  if (value >= 1_000_000) {
    return `${(value / 1_000_000).toFixed(1)}${lang === 'vi' ? 'tr' : 'M'}`;
  }
  return value >= 1_000 ? `${Math.round(value / 1_000)}k` : String(value);
}

export function formatDateTime(
  value: string | null | undefined,
  lang = 'vi',
  withTime = true,
): string {
  if (!value) {
    return '—';
  }

  return new Intl.DateTimeFormat(locale(lang), {
    timeZone: VIETNAM_TIME_ZONE,
    day: '2-digit',
    month: '2-digit',
    year: 'numeric',
    ...(withTime ? { hour: '2-digit', minute: '2-digit', hour12: false } : {}),
  }).format(parseUtc(value));
}

/** Ngày lịch (yyyy-MM-dd, không có giờ) như DateOnly của server. */
export function formatDate(value: string | null | undefined, lang = 'vi'): string {
  if (!value) {
    return '—';
  }

  const [year, month, day] = value.split('-').map(Number);
  return new Intl.DateTimeFormat(locale(lang), {
    timeZone: 'UTC',
    day: '2-digit',
    month: '2-digit',
    year: 'numeric',
  }).format(new Date(Date.UTC(year ?? 1970, (month ?? 1) - 1, day ?? 1)));
}

/** Thời gian gửi dạng "2 g 15 p"; chưa ra thì tính tới hiện tại. */
export function formatDuration(
  fromUtc: string,
  toUtc: string | null,
  now: Date = new Date(),
): string {
  const end = toUtc ? parseUtc(toUtc) : now;
  const totalMinutes = Math.max(
    0,
    Math.round((end.getTime() - parseUtc(fromUtc).getTime()) / 60_000),
  );
  const days = Math.floor(totalMinutes / 1440);
  const hours = Math.floor((totalMinutes % 1440) / 60);
  const minutes = totalMinutes % 60;

  if (days > 0) {
    return `${days}d ${hours}h ${minutes}m`;
  }

  return hours > 0 ? `${hours}h ${minutes}m` : `${minutes}m`;
}

/** Ngày hôm nay theo giờ Việt Nam dạng yyyy-MM-dd (giá trị mặc định cho bộ lọc ngày). */
export function todayInVietnam(now: Date = new Date()): string {
  return new Intl.DateTimeFormat('en-CA', { timeZone: VIETNAM_TIME_ZONE }).format(now);
}

export function addDays(isoDate: string, days: number): string {
  const [year, month, day] = isoDate.split('-').map(Number);
  const date = new Date(Date.UTC(year ?? 1970, (month ?? 1) - 1, (day ?? 1) + days));
  return date.toISOString().slice(0, 10);
}

/**
 * Biển số Việt Nam theo một kiểu thống nhất để hiển thị: 51K-572.78 (ô tô), 81P4-679.46 (xe máy), 59F1-2345 (biển 4 số).
 * Không nhận ra kiểu biển thì trả lại nguyên văn; dữ liệu gốc và việc so khớp không đổi.
 */
export function formatPlate(raw: string | null | undefined): string {
  const text = (raw ?? '').trim().toUpperCase();
  const compact = text.replace(/[^A-Z0-9]/g, '');
  // Người gõ đã tách sê-ri ("59F1-2345") thì theo đúng chỗ tách, vì viết liền dễ nhầm với biển ô tô 5 số
  const split = /^(\d{2})[-.\s]*([A-Z]{1,2}\d?|[A-Z]\d)[-.\s]+(\d{3}[.\s]?\d{2}|\d{4})$/.exec(text);
  const match = split ?? /^(\d{2})([A-Z]{1,2}|[A-Z]\d|[A-Z]{2}\d)(\d{5})$/.exec(compact);
  if (!match) {
    return text;
  }
  const digits = match[3].replace(/\D/g, '');
  const number = digits.length === 5 ? `${digits.slice(0, 3)}.${digits.slice(3)}` : digits;
  return `${match[1]}${match[2]}-${number}`;
}
