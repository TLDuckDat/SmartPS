import {
  addDays,
  defaultCurrencyForLang,
  formatDateTime,
  formatDuration,
  formatMoney,
  parseUtc,
  todayInVietnam,
} from './format';

describe('format', () => {
  it('hiểu thời gian không có múi giờ là UTC', () => {
    expect(parseUtc('2026-11-21T01:00:00').toISOString()).toBe('2026-11-21T01:00:00.000Z');
    expect(parseUtc('2026-11-21T01:00:00Z').toISOString()).toBe('2026-11-21T01:00:00.000Z');
  });

  it('hiển thị theo giờ Việt Nam bất kể múi giờ của máy', () => {
    // 17:30 UTC = 00:30 ngày hôm sau ở Việt Nam
    expect(formatDateTime('2026-11-21T17:30:00Z', 'vi')).toContain('22/11/2026');
    expect(formatDateTime('2026-11-21T17:30:00Z', 'vi')).toContain('00:30');
  });

  it('định dạng tiền VND không có phần lẻ', () => {
    expect(formatMoney(1250000, 'vi').replace(/\s/g, ' ')).toMatch(/1\.250\.000/);
    expect(formatMoney(null)).toBe('—');
  });

  it('quy đổi tham khảo sang USD và JPY theo tỉ giá cấu hình', () => {
    expect(defaultCurrencyForLang('vi')).toBe('VND');
    expect(defaultCurrencyForLang('en')).toBe('USD');
    expect(defaultCurrencyForLang('ja')).toBe('JPY');
    expect(formatMoney(255000, 'en', 'USD')).toMatch(/10\.00/);
    expect(formatMoney(165000, 'ja', 'JPY')).toMatch(/1,000/);
  });

  it('tính thời gian gửi', () => {
    expect(formatDuration('2026-11-21T01:00:00Z', '2026-11-21T03:15:00Z')).toBe('2h 15m');
    expect(formatDuration('2026-11-20T01:00:00Z', '2026-11-21T03:00:00Z')).toBe('1d 2h 0m');
    expect(formatDuration('2026-11-21T01:00:00Z', null, new Date('2026-11-21T01:05:00Z'))).toBe(
      '5m',
    );
  });

  it('ngày hôm nay theo giờ Việt Nam', () => {
    expect(todayInVietnam(new Date('2026-11-21T18:00:00Z'))).toBe('2026-11-22');
    expect(addDays('2026-11-30', 1)).toBe('2026-12-01');
  });
});
