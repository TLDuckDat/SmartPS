import { expect, test, type Page } from '@playwright/test';
import { totp, waitForFreshTotpWindow } from './support/totp';

/**
 * Đi qua toàn bộ khu quản trị bằng một tài khoản đã bật MFA.
 * Biến môi trường: E2E_STAFF_USER, E2E_STAFF_PASSWORD, E2E_STAFF_TOTP_SECRET (tài khoản trên DB dev).
 */
const user = process.env['E2E_STAFF_USER'];
const password = process.env['E2E_STAFF_PASSWORD'];
const secret = process.env['E2E_STAFF_TOTP_SECRET'];

const AREAS = [
  { path: 'dashboard', heading: 'Tổng quan' },
  { path: 'parking-map', heading: 'Sơ đồ bãi' },
  { path: 'sessions', heading: 'Lượt gửi xe' },
  { path: 'customers', heading: 'Khách hàng' },
  { path: 'households', heading: 'Hộ dân' },
  { path: 'tickets', heading: 'Vé tháng' },
  { path: 'blacklist', heading: 'Danh sách đen' },
  { path: 'shifts', heading: 'Ca trực' },
  { path: 'incidents', heading: 'Sự cố' },
  { path: 'reports', heading: 'Báo cáo' },
  { path: 'audit', heading: 'Nhật ký hệ thống' },
];

test.skip(
  !user || !password || !secret,
  'Set E2E_STAFF_USER, E2E_STAFF_PASSWORD and E2E_STAFF_TOTP_SECRET',
);

async function signIn(page: Page): Promise<void> {
  await page.goto('/admin/login');
  await page.getByLabel('Tên đăng nhập').fill(user!);
  await page.getByLabel('Mật khẩu', { exact: true }).fill(password!);
  await page.getByRole('button', { name: 'Đăng nhập' }).click();

  await expect(page.getByRole('heading', { name: 'Xác thực hai lớp' })).toBeVisible();
  await waitForFreshTotpWindow();
  await page.getByLabel('Mã 6 số').fill(totp(secret!));
  await page.getByRole('button', { name: 'Xác nhận' }).click();
  await expect(page).toHaveURL(/\/admin\/dashboard/);
}

test('nhân viên đăng nhập và xem được mọi khu quản trị', async ({ page }, testInfo) => {
  test.setTimeout(120_000);
  const consoleErrors: string[] = [];
  page.on('console', (message) => {
    if (message.type() === 'error') {
      consoleErrors.push(message.text());
    }
  });

  await signIn(page);

  for (const area of AREAS) {
    await page.goto(`/admin/${area.path}`);
    await expect(page.getByRole('heading', { level: 1, name: area.heading })).toBeVisible();
    await expect(page.getByRole('progressbar')).toHaveCount(0, { timeout: 15_000 });
    await expect(page.getByRole('alert').filter({ hasText: /\S/ })).toHaveCount(0);
    await page.screenshot({ path: testInfo.outputPath(`${area.path}.png`), fullPage: true });
  }

  // Mở chi tiết một lượt gửi và một khách hàng (nếu DB dev đã có dữ liệu)
  await page.goto('/admin/sessions');
  await expect(page.getByRole('progressbar')).toHaveCount(0, { timeout: 15_000 });
  const firstSession = page.locator('tr.sps-clickable').first();
  if ((await firstSession.count()) > 0) {
    await firstSession.click();
    await expect(page.getByRole('dialog')).toBeVisible();
    await page.screenshot({ path: testInfo.outputPath('session-detail.png') });
    await page.keyboard.press('Escape');
  }

  await page.goto('/admin/customers');
  await expect(page.getByRole('progressbar')).toHaveCount(0, { timeout: 15_000 });
  const firstCustomer = page.locator('tr.sps-clickable').first();
  if ((await firstCustomer.count()) > 0) {
    await firstCustomer.click();
    await expect(page).toHaveURL(/\/admin\/customers\/\d+/);
    await page.screenshot({ path: testInfo.outputPath('customer-detail.png'), fullPage: true });
  }

  await page.getByRole('button', { name: 'Đăng xuất' }).click();
  await expect(page).toHaveURL(/\/admin\/login/);

  expect(consoleErrors).toEqual([]);
});
