import { defineConfig, devices } from '@playwright/test';

/**
 * E2E chạy trên server thật (API phục vụ bản build Angular). Mặc định https://localhost:7180 (dotnet run SmartPS.Web.Api).
 * Không bao giờ chạy với DB "SmartPS" thật – dùng DB dev riêng (AGENTS.md §5).
 */
export default defineConfig({
  testDir: './e2e',
  outputDir: './test-results',
  fullyParallel: false,
  workers: 1,
  retries: 0,
  reporter: [['list']],
  use: {
    baseURL: process.env['E2E_BASE_URL'] ?? 'https://localhost:7180',
    ignoreHTTPSErrors: true,
    locale: 'vi-VN',
    timezoneId: 'Asia/Ho_Chi_Minh',
    screenshot: 'only-on-failure',
    trace: 'retain-on-failure',
  },
  projects: [
    { name: 'desktop', use: { ...devices['Desktop Chrome'] } },
    { name: 'mobile', use: { ...devices['Pixel 7'] } },
    // Safari trên iPhone (WebKit) – PLAN 6.6
    { name: 'iphone', use: { ...devices['iPhone 14'] } },
  ],
});
