import en from '../../../../public/i18n/en.json';
import ja from '../../../../public/i18n/ja.json';
import vi from '../../../../public/i18n/vi.json';
import { catalogKeyFor } from './catalog-name.pipe';

function resolvePath(obj: Record<string, unknown>, path: string): unknown {
  return path.split('.').reduce<unknown>((acc, part) => {
    if (acc && typeof acc === 'object' && part in (acc as Record<string, unknown>)) {
      return (acc as Record<string, unknown>)[part];
    }
    return undefined;
  }, obj);
}

describe('catalogName', () => {
  const seededNames = [
    'Xe máy',
    'Xe ô tô',
    'Xe đạp / Xe điện',
    'Khu A - Xe Máy (Tầng B1)',
    'Khu B - Ô Tô (Tầng B2)',
    'Khu Cư dân (B2)',
  ];

  it.each(seededNames)('ánh xạ "%s" sang khoá i18n có mặt ở cả 3 ngôn ngữ vi/en/ja', (name) => {
    const key = catalogKeyFor(name);
    expect(key).not.toBeNull();
    expect(typeof resolvePath(vi, key!)).toBe('string');
    expect(typeof resolvePath(en, key!)).toBe('string');
    expect(typeof resolvePath(ja, key!)).toBe('string');
    // Bản tiếng Anh và tiếng Nhật phải khác bản gốc tiếng Việt
    expect(resolvePath(en, key!)).not.toBe(name);
    expect(resolvePath(ja, key!)).not.toBe(name);
  });

  it('trả về null cho tên khu vực / loại xe tuỳ biến chưa có trong bảng ánh xạ', () => {
    expect(catalogKeyFor('Khu VIP Tầng 3')).toBeNull();
    expect(catalogKeyFor('')).toBeNull();
    expect(catalogKeyFor(null)).toBeNull();
  });
});
