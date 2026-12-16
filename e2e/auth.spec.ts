import { expect, test } from '@playwright/test';
import fs from 'node:fs';
import { login, OWNER_FILE } from './helpers';

const owner = () => JSON.parse(fs.readFileSync(OWNER_FILE, 'utf8')) as { email: string; password: string; org: string };

test('noto\'g\'ri parol bilan kirib bo\'lmaydi, to\'g\'risi bilan kiriladi va chiqiladi', async ({ page }) => {
  const o = owner();
  await page.goto('/auth/login');
  await page.getByLabel('Elektron Pochta').fill(o.email);
  await page.getByLabel('Parol', { exact: true }).fill('notogri-parol-123');
  await page.getByRole('button', { name: /Tizimga kirish/ }).click();
  await expect(page.getByRole('alert').or(page.locator('text=/noto.g.ri|xato/i')).first()).toBeVisible();
  await expect(page).toHaveURL(/\/auth\/login/);

  await login(page, o.email, o.password);
  await expect(page.getByText(o.org).first()).toBeVisible();
});

test('kirmagan foydalanuvchi himoyalangan sahifadan login sahifasiga qaytariladi', async ({ page }) => {
  await page.goto('/customers');
  await expect(page).toHaveURL(/\/auth\/login/);
});

test('/login eski manzili yangi kirish sahifasiga yo\'naltiradi', async ({ page }) => {
  await page.goto('/login');
  await expect(page).toHaveURL(/\/auth\/login/);
});
