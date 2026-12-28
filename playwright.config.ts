import { defineConfig } from '@playwright/test';

/**
 * E2E: ishlab turgan dev muhitga qarshi (backend/scripts/dev.sh + `npm run dev`).
 * Brauzer: tizimdagi Google Chrome (alohida yuklab olinmaydi). Xatlar dev Mailpit'dan o'qiladi.
 * Auth so'rovlari IP bo'yicha cheklangan (daqiqasiga 10): testlar bitta umumiy Owner sessiyasidan foydalanadi.
 */
export default defineConfig({
  testDir: './e2e',
  // e2e/.auth/ — sessiya fayllari va faqat UAT stendida (ClamAV bilan) ishlaydigan lokal testlar; dev to'plamiga kirmaydi
  testIgnore: ['**/.auth/**'],
  timeout: 60_000,
  expect: { timeout: 10_000 },
  fullyParallel: false,
  workers: 1,
  retries: 0,
  reporter: [['list']],
  globalSetup: './e2e/global-setup.ts',
  use: {
    baseURL: process.env.E2E_BASE_URL ?? 'http://localhost:5173',
    channel: 'chrome',
    headless: true,
    locale: 'uz-UZ',
    trace: 'retain-on-failure',
    screenshot: 'only-on-failure',
  },
  outputDir: 'test-results',
});
