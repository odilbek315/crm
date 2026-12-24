import { expect, test } from '@playwright/test';
import { STATE } from './helpers';

test.use({ storageState: STATE });

test('Marketplace: katalog ko\'rinadi, AI ulanishi sozlanadi, kalit qayta ko\'rsatilmaydi', async ({ page }) => {
  await page.goto('/marketplace');
  await expect(page.getByRole('heading', { level: 1, name: 'Marketplace' })).toBeVisible();
  await expect(page.getByTestId('catalog-ai_gemini')).toBeVisible();
  await expect(page.getByTestId('catalog-didox').getByText('Rejada')).toBeVisible();

  await page.getByTestId('catalog-ai_openai').getByRole('link', { name: /O'rnatish|Sozlash/ }).click();
  await expect(page).toHaveURL(/\/integrations\?provider=ai_openai/);
  const secret = `sk-e2e-${Date.now()}-abcd`;
  await page.getByLabel(/API kalit/).fill(secret);
  await page.getByRole('button', { name: 'Saqlash' }).click();
  await expect(page.getByRole('status').filter({ hasText: 'Saqlandi' })).toBeVisible();
  await expect(page.getByLabel(/API kalit/)).toHaveValue('');
  await expect(page.getByLabel(/API kalit/)).toHaveAttribute('placeholder', /…abcd/);
  expect(await page.content()).not.toContain(secret);
  await expect(page.getByText('Sozlamalar saqlandi').first()).toBeVisible(); // jurnal

  await page.goto('/marketplace');
  await expect(page.getByTestId('catalog-ai_openai').getByText('Ulangan')).toBeVisible();

  // Sozlamalarda AI manbasi korxona kaliti ekanligi ko'rinadi
  await page.goto('/settings?tab=org');
  await expect(page.getByTestId('ai-source')).toContainText("o'z kalitingiz (OpenAI)");
});

test('Dasturchilar: API kalit bir marta ko\'rsatiladi, ishlaydi va bekor qilinadi', async ({ page, request }) => {
  await page.goto('/developer');
  const name = `E2E kalit ${Date.now()}`;
  await page.getByLabel('Kalit nomi', { exact: true }).fill(name);
  await page.getByRole('checkbox', { name: 'customers.read' }).check();
  await page.getByRole('button', { name: 'Kalit yaratish' }).click();
  const key = (await page.getByTestId('one-time-secret').textContent())!.trim();
  expect(key).toMatch(/^crm_[a-z0-9]{12}_/);

  const ok = await request.get('/api/v1/customers', { headers: { Authorization: `Bearer ${key}` } });
  expect(ok.status()).toBe(200);
  const denied = await request.get('/api/v1/deals', { headers: { Authorization: `Bearer ${key}` } });
  expect(denied.status()).toBe(403);

  await page.getByRole('button', { name: 'Saqlab oldim' }).click();
  await expect(page.getByTestId('one-time-secret')).toHaveCount(0);
  const row = page.getByRole('row').filter({ hasText: name });
  await row.getByRole('button', { name: 'Bekor qilish' }).click();
  await page.getByTestId('confirm-ok').click(); // tasdiq oynasi (window.confirm o'rniga)
  await expect(row.getByText('Bekor qilingan')).toBeVisible();
  const revoked = await request.get('/api/v1/customers', { headers: { Authorization: `Bearer ${key}` } });
  expect(revoked.status()).toBe(401);
});

test('Dasturchilar: webhook qo\'shiladi, sinov hodisasi navbatga tushadi', async ({ page }) => {
  await page.goto('/developer');
  const url = `https://e2e-${Date.now()}.example.test/hook`;
  await page.getByLabel('Manzil (https)').fill(url);
  await page.getByRole('checkbox', { name: 'lead.created' }).check();
  await page.getByRole('button', { name: "Webhook qo'shish" }).click();
  await expect(page.getByTestId('one-time-secret')).toContainText('whsec_');
  await page.getByRole('button', { name: 'Saqlab oldim' }).click();

  const item = page.getByRole('listitem').filter({ hasText: url });
  await item.getByRole('button', { name: 'Sinov' }).click();
  await item.getByRole('button', { name: 'Yuborishlar' }).click();
  await expect(item.getByText('ping')).toBeVisible({ timeout: 20_000 });
});

test('Owner menyusida Marketplace, Integratsiyalar va Dasturchilar bo\'limlari bor', async ({ page }) => {
  await page.goto('/');
  await expect(page.getByRole('link', { name: 'Integratsiyalar' })).toBeVisible();
  await expect(page.getByRole('link', { name: 'Dasturchilar (API)' })).toBeVisible();
  await expect(page.getByRole('link', { name: 'Marketplace' })).toBeVisible();
});
