import { fileNameFrom } from './reports.api';

describe('fileNameFrom', () => {
  it('ưu tiên tên UTF-8 (filename*) để giữ dấu tiếng Việt', () => {
    expect(
      fileNameFrom(`attachment; filename="Bao-cao.xlsx"; filename*=UTF-8''B%C3%A1o-c%C3%A1o.xlsx`),
    ).toBe('Báo-cáo.xlsx');
  });

  it('đọc filename thường', () => {
    expect(fileNameFrom('attachment; filename="SmartPS-20261101.xlsx"')).toBe(
      'SmartPS-20261101.xlsx',
    );
  });

  it('không có header thì trả null', () => {
    expect(fileNameFrom(null)).toBeNull();
  });
});
