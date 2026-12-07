import { expect, test } from '@playwright/test';
import { totp, waitForFreshTotpWindow } from './support/totp';

/**
 * Nhân viên mới (tạo bằng `SmartPS.Web.Api --create-staff <tên> Admin`) đăng nhập lần đầu: đổi mật khẩu tạm → bật MFA
 * (đọc secret hiển thị trên trang) → lưu mã khôi phục → đi qua các khu quản trị của giai đoạn 4–5.
 * Biến môi trường: E2E_NEW_ADMIN_USER, E2E_NEW_ADMIN_PASSWORD (mật khẩu tạm in ra khi tạo). Mỗi tài khoản chỉ chạy được một lần.
 */
const user = process.env['E2E_NEW_ADMIN_USER'];
const tempPassword = process.env['E2E_NEW_ADMIN_PASSWORD'];

const AREAS = [
  { path: 'registrations', heading: 'Đơn đăng ký vé tháng online' },
  { path: 'customer-accounts', heading: 'Tài khoản khách' },
  { path: 'users', heading: 'Nhân viên' },
  { path: 'roles', heading: 'Phân quyền' },
  { path: 'pricing', heading: 'Bảng giá' },
  { path: 'settings', heading: 'Cài đặt' },
  { path: 'account', heading: 'Tài khoản của tôi' },
];

test('admin mới đổi mật khẩu, bật MFA và dùng được các khu quản trị', async ({
  page,
}, testInfo) => {
  test.skip(!user || !tempPassword, 'Set E2E_NEW_ADMIN_USER and E2E_NEW_ADMIN_PASSWORD');
  test.skip(
    testInfo.project.name !== 'desktop',
    'Tài khoản dùng một lần – chỉ chạy trên một project',
  );
  test.setTimeout(180_000);
  const consoleErrors: string[] = [];
  page.on('console', (message) => {
    if (message.type() === 'error') {
      consoleErrors.push(message.text());
    }
  });

  await page.goto('/admin/login');
  await page.getByLabel('Tên đăng nhập').fill(user!);
  await page.getByLabel('Mật khẩu', { exact: true }).fill(tempPassword!);
  await page.getByRole('button', { name: 'Đăng nhập' }).click();

  await expect(page.getByRole('heading', { name: 'Đổi mật khẩu' })).toBeVisible({
    timeout: 20_000,
  });
  await page.getByLabel('Mật khẩu hiện tại').fill(tempPassword!);
  await page.getByLabel('Mật khẩu mới').fill(`E2E-Admin-${Date.now()}-Mat-Khau`);
  await page.getByRole('button', { name: 'Đổi mật khẩu' }).click();

  await expect(page.getByRole('heading', { name: 'Bật xác thực hai lớp' })).toBeVisible({
    timeout: 20_000,
  });
  const secret = (await page.locator('.secret').innerText()).replace(/\s+/g, '');
  await waitForFreshTotpWindow();
  await page.getByLabel('Mã 6 số').fill(totp(secret));
  await page.getByRole('button', { name: 'Xác nhận' }).click();
  await expect(page.getByRole('heading', { name: 'Lưu mã khôi phục' })).toBeVisible();
  await page.getByRole('button', { name: 'Tôi đã lưu mã, vào hệ thống' }).click();
  await expect(page).toHaveURL(/\/admin\//);

  for (const area of AREAS) {
    await page.goto(`/admin/${area.path}`);
    await expect(page.getByRole('heading', { name: area.heading, level: 1 })).toBeVisible();
    await page.screenshot({ path: testInfo.outputPath(`${area.path}.png`), fullPage: true });
  }

  // Mở rồi đóng hộp thoại thêm nhân viên (không lưu)
  await page.goto('/admin/users');
  await page.getByRole('button', { name: 'Thêm nhân viên' }).click();
  await expect(page.getByRole('dialog')).toBeVisible();
  await page.getByRole('button', { name: 'Đóng' }).click();

  expect(consoleErrors).toEqual([]);
});
