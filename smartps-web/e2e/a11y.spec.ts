import AxeBuilder from '@axe-core/playwright';
import { expect, test } from '@playwright/test';

/** PLAN 6.5: không có lỗi truy cập mức nghiêm trọng (serious/critical, WCAG 2.1 AA) trên các trang chính công khai. */
const PAGES = [
  '/',
  '/services',
  '/lookup',
  '/about',
  '/news',
  '/careers',
  '/login',
  '/register',
  '/forgot-password',
  '/privacy',
  '/terms',
  '/admin/login',
];

for (const path of PAGES) {
  test(`trang ${path} không có lỗi truy cập nghiêm trọng`, async ({ page }) => {
    await page.goto(path);
    await expect(page.locator('h1').first()).toBeVisible();

    const results = await new AxeBuilder({ page })
      .withTags(['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa'])
      .analyze();
    const serious = results.violations
      .filter((v) => v.impact === 'serious' || v.impact === 'critical')
      .map((v) => `${v.id}: ${v.nodes.map((n) => n.target.join(' ')).join(', ')}`);

    expect(serious).toEqual([]);
  });
}
