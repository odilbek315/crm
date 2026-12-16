import { chromium, expect, type FullConfig } from '@playwright/test';
import fs from 'node:fs';
import { login, OWNER_FILE, randomPassword, registerAndVerify, STATE, uniqueEmail } from './helpers';

/** Bitta Owner yaratiladi (UI orqali ro'yxatdan o'tish + email tasdiqlash + kirish), sessiyasi testlarga ulashiladi. */
export default async function globalSetup(config: FullConfig) {
  const baseURL = config.projects[0].use.baseURL!;
  const browser = await chromium.launch({ channel: 'chrome' });
  const page = await browser.newPage({ baseURL, locale: 'uz-UZ' });
  const email = uniqueEmail('owner');
  const password = randomPassword();
  const org = `E2E Korxona ${Date.now()}`;
  await registerAndVerify(page, org, 'E2E Owner', email, password);
  await expect(page.getByText('Email tasdiqlandi')).toBeVisible();
  await login(page, email, password);
  fs.mkdirSync('e2e/.auth', { recursive: true });
  await page.context().storageState({ path: STATE });
  fs.writeFileSync(OWNER_FILE, JSON.stringify({ email, password, org }));
  await browser.close();
}
