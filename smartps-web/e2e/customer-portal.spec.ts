import { expect, test } from '@playwright/test';
import { latestCode } from './support/mail';

/**
 * Khách vãng lai xem trang chủ → đăng ký bằng email → nhập mã → vào cổng khách → đăng xuất → đăng nhập lại.
 * Cần API chạy với Email:Mode=File và captcha tắt (mặc định môi trường Development).
 */
test('khách đăng ký bằng email và vào cổng khách', async ({ page }, testInfo) => {
  test.setTimeout(90_000);
  const consoleErrors: string[] = [];
  page.on('console', (message) => {
    if (message.type() === 'error') {
      consoleErrors.push(message.text());
    }
  });

  const email = `e2e.${Date.now()}.${testInfo.project.name}@example.com`;
  const password = 'Mot-Cum-Tu-Rat-Dai-2026';

  await page.goto('/');
  await expect(page.getByRole('heading', { name: 'Bảng giá' })).toBeVisible();
  await expect(page.getByRole('heading', { name: 'Chỗ trống hiện tại' })).toBeHidden();
  await page.screenshot({ path: testInfo.outputPath('home.png'), fullPage: true });

  await page.getByRole('link', { name: 'Đăng ký tài khoản' }).first().click();
  await page.getByLabel('Họ và tên').fill('Khách E2E');
  await page.getByLabel('Email').fill(email);
  await page.getByLabel('Điện thoại').fill('0912345678');
  await page.getByLabel('Mật khẩu', { exact: true }).fill(password);
  await page.getByRole('checkbox').check();
  await page.getByRole('button', { name: 'Đăng ký' }).click();

  // Lần gọi đầu sau khi server khởi động có thể chậm (kiểm tra mật khẩu lộ qua HIBP, BCrypt)
  await expect(page.getByText('mã 6 số')).toBeVisible({ timeout: 20_000 });
  await page.getByLabel('Mã xác minh').fill(await latestCode(email));
  await page.getByRole('button', { name: 'Xác minh' }).click();

  await expect(page).toHaveURL(/\/portal\/dashboard/);
  await expect(page.getByRole('heading', { name: 'Xin chào, Khách E2E' })).toBeVisible();
  await expect(page.getByRole('heading', { name: 'Liên kết với hồ sơ ở bãi xe' })).toBeVisible();
  await expect(page.getByRole('heading', { name: 'Chỗ trống hiện tại' })).toBeVisible();
  await page.screenshot({ path: testInfo.outputPath('portal.png'), fullPage: true });

  for (const tab of ['Vé tháng', 'Xe của tôi', 'Lịch sử gửi xe', 'Thông báo', 'Tài khoản']) {
    await page
      .getByRole('navigation', { name: 'Cổng khách hàng' })
      .getByRole('link', { name: tab })
      .click();
    await expect(page.getByRole('heading', { name: tab, level: 1 })).toBeVisible();
  }
  await expect(page.getByText(email)).toBeVisible();
  await page.screenshot({ path: testInfo.outputPath('account.png'), fullPage: true });

  await page.getByRole('button', { name: 'Đăng xuất', exact: true }).click();
  await expect(page).toHaveURL(/\/$/);
  await page.goto('/portal');
  await expect(page).toHaveURL(/\/login/);

  await page.getByLabel('Email').fill(email);
  await page.getByLabel('Mật khẩu', { exact: true }).fill(password);
  await page.getByRole('button', { name: 'Đăng nhập' }).click();
  await expect(page).toHaveURL(/\/portal/);

  // Đăng xuất mọi thiết bị đưa về trang đăng nhập và phiên cũ không còn dùng được
  await page.goto('/portal/account');
  await page.getByRole('button', { name: 'Đăng xuất khỏi mọi thiết bị' }).click();
  await expect(page).toHaveURL(/\/login/);
  await page.goto('/portal');
  await expect(page).toHaveURL(/\/login/);

  expect(consoleErrors).toEqual([]);
});

test('tra cứu lượt gửi với mã sai báo không tìm thấy', async ({ page }) => {
  await page.goto('/lookup');
  await page.getByLabel('Mã vé').fill('VL-000000-0000');
  await page.getByLabel('4 ký tự cuối biển số').fill('9999');
  await page.getByRole('button', { name: 'Tra cứu' }).click();
  await expect(page.getByRole('alert')).toContainText('Không tìm thấy lượt gửi');
});

test('trang chính sách quyền riêng tư hiển thị nội dung', async ({ page }) => {
  await page.goto('/privacy');
  await expect(
    page.getByRole('heading', { name: 'Chính sách quyền riêng tư', level: 1 }),
  ).toBeVisible();
  await expect(page.getByRole('heading', { name: '6. Quyền của bạn' })).toBeVisible();
});

test('tra cứu vé tháng với mã sai báo không tìm thấy', async ({ page }) => {
  await page.goto('/lookup');
  await page.getByRole('radio', { name: 'Vé tháng' }).click();
  await page.getByLabel('Mã vé').fill('VT-2000-9999');
  await page.getByLabel('4 ký tự cuối biển số').fill('9999');
  await page.getByRole('button', { name: 'Tra cứu' }).click();
  await expect(page.getByRole('alert').first()).toContainText('Không tìm thấy');
});

test('khách mới gửi đơn đăng ký vé tháng và theo dõi trạng thái', async ({ page }, testInfo) => {
  test.setTimeout(90_000);
  const email = `e2e.dk.${Date.now()}.${testInfo.project.name}@example.com`;
  await page.goto('/register');
  await page.getByLabel('Họ và tên').fill('Khách Đăng Ký');
  await page.getByLabel('Email').fill(email);
  await page.getByLabel('Điện thoại').fill('0987654321');
  await page.getByLabel('Mật khẩu', { exact: true }).fill('Mot-Cum-Tu-Rat-Dai-2026');
  await page.getByRole('checkbox').check();
  await page.getByRole('button', { name: 'Đăng ký' }).click();
  await page.getByLabel('Mã xác minh').fill(await latestCode(email));
  await page.getByRole('button', { name: 'Xác minh' }).click();
  await expect(page).toHaveURL(/\/portal\/dashboard/);

  await page.getByRole('link', { name: 'Đăng ký vé tháng (khách mới)' }).click();
  await page.getByLabel('Họ và tên').fill('Khách Đăng Ký');
  await page.getByLabel('Số CCCD').fill('0' + String(Date.now()).slice(-11));
  await page.getByLabel('Biển số').fill(`29A-${String(Date.now()).slice(-5)}`);
  await page.getByLabel('Loại xe').click();
  await page.getByRole('option').first().click();
  await expect(page.getByText('Giá tạm tính')).toBeVisible();
  await page.screenshot({ path: testInfo.outputPath('registration-form.png'), fullPage: true });
  await page.getByRole('button', { name: 'Gửi đơn' }).click();

  await expect(page).toHaveURL(/\/portal\/registrations\/DK-/);
  await expect(page.getByText('Chờ duyệt')).toBeVisible();
  await expect(page.getByText('Đơn đã gửi, đang chờ nhân viên duyệt.')).toBeVisible();
  await page.screenshot({ path: testInfo.outputPath('registration-detail.png'), fullPage: true });

  // Đính kèm ảnh giấy đăng ký xe (server kiểm loại file, re-encode và quét bằng Microsoft Defender)
  await page.locator('input[type=file]').setInputFiles({
    name: 'cavet.png',
    mimeType: 'image/png',
    buffer: Buffer.from(
      'iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==',
      'base64',
    ),
  });
  await expect(page.getByRole('button', { name: /File 1/ })).toBeVisible();

  await page.getByRole('button', { name: 'Huỷ đơn' }).click();
  await expect(page.getByText('Bạn đã huỷ đơn này.')).toBeVisible();
});
