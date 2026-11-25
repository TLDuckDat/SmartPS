import { safeReturnUrl } from './safe-return-url';

describe('safeReturnUrl', () => {
  it('giữ đường dẫn nội bộ', () => {
    expect(safeReturnUrl('/admin/customers?page=2', '/admin')).toBe('/admin/customers?page=2');
  });

  it.each([
    ['https://evil.example/phish'],
    ['//evil.example'],
    ['/\\evil.example'],
    ['javascript:alert(1)'],
    [''],
    [null],
    [undefined],
  ])('từ chối %s (chống open redirect)', (url) => {
    expect(safeReturnUrl(url, '/admin')).toBe('/admin');
  });
});
