import en from '../../../../public/i18n/en.json';
import ja from '../../../../public/i18n/ja.json';
import vi from '../../../../public/i18n/vi.json';

/** Ba ngôn ngữ phải có đúng cùng một bộ khoá (giống LocalizationKeyParityTests của desktop). */
function keys(value: unknown, prefix = ''): string[] {
  if (typeof value !== 'object' || value === null) {
    return [prefix];
  }

  return Object.entries(value as Record<string, unknown>).flatMap(([key, child]) =>
    keys(child, prefix ? `${prefix}.${key}` : key),
  );
}

describe('translations', () => {
  const vietnamese = keys(vi).sort();

  it.each([
    ['en', en],
    ['ja', ja],
  ])('%s có cùng bộ khoá với tiếng Việt', (_name, catalog) => {
    expect(keys(catalog).sort()).toEqual(vietnamese);
  });

  it('có thông báo cho mọi mã lỗi đăng nhập mà API trả về', () => {
    const codes = [
      'Auth.InvalidCredentials',
      'Auth.LockedOut',
      'Auth.NoWebAccess',
      'Auth.InvalidMfaCode',
      'Auth.SessionExpired',
      'Password.TooShort',
      'Password.Breached',
      'Password.SameAsCurrent',
      'Security.AntiforgeryFailed',
      'Security.RateLimited',
      'Validation',
    ];

    for (const code of codes) {
      expect(vietnamese).toContain(`errors.${code}`);
    }
  });
});
