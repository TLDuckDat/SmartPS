import {
  buildRecoveryCodesFilename,
  buildRecoveryCodesText,
} from './recovery-codes-export';

describe('recovery-codes-export', () => {
  it('tạo nội dung file txt đầy đủ mã khôi phục và thông tin tài khoản', () => {
    const text = buildRecoveryCodesText(
      ['ABCD-1234', 'EFGH-5678'],
      'admin.demo',
      new Date(2026, 11, 7, 22, 30),
    );

    expect(text).toContain('Tai khoan: admin.demo');
    expect(text).toContain('Ngay tao: 2026-12-07 22:30');
    expect(text).toContain('ABCD-1234\r\nEFGH-5678');
  });

  it('tạo tên file .txt sạch theo tên tài khoản', () => {
    expect(buildRecoveryCodesFilename('Admin.Demo')).toBe('smartps-recovery-codes-admin.demo.txt');
    expect(buildRecoveryCodesFilename(null)).toBe('smartps-recovery-codes.txt');
  });
});
