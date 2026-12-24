import { expect, test } from '@playwright/test';
import { readFileSync } from 'node:fs';
import { STATE } from './helpers';

test.use({ storageState: STATE });

test("IP telefoniya: ATS ulash, ichki raqam, qo'ng'iroq popupi, javobsiz → vazifa, jurnal va statistika", async ({ page, playwright, baseURL }) => {
  const num = `+99890${String(Date.now()).slice(-7)}`;

  // 1) Integratsiya: saqlash, webhook manzilini olish, o'zimga ichki raqam biriktirish
  await page.goto('/integrations?provider=pbx');
  await expect(page.getByLabel('Notanish raqamdan lid yaratish')).toBeChecked();
  await page.getByRole('button', { name: 'Saqlash' }).click();
  await expect(page.getByRole('status').filter({ hasText: 'Saqlandi' })).toBeVisible();
  await page.getByRole('button', { name: "Manzilni ko'rsatish" }).click();
  const url = (await page.getByTestId('pbx-webhook').textContent())!;
  expect(url).toContain('/api/v1/public/pbx/');
  // 3CX shabloni: maxfiy manzil bilan, ikkala ssenariy
  const dl = page.waitForEvent('download');
  await page.getByRole('button', { name: '3CX shablonini yuklab olish (XML)' }).click();
  const file = await dl;
  expect(file.suggestedFilename()).toBe('crm-3cx-template.xml');
  const xml = readFileSync(await file.path(), 'utf8');
  expect(xml).toContain(`${new URL(url).pathname}/3cx/lookup?`);
  expect(xml).toContain('Id="ReportCall"');
  const ext = page.getByTestId('pbx-extensions').getByRole('row').filter({ hasText: 'E2E Owner' }).getByRole('textbox');
  await ext.fill('7001');
  await ext.blur();
  await page.reload();
  await page.getByRole('button', { name: "Manzilni ko'rsatish" }).click();
  await expect(page.getByTestId('pbx-extensions').getByRole('row').filter({ hasText: 'E2E Owner' }).getByRole('textbox')).toHaveValue('7001');

  // 2) ATS hodisasi (tashqaridan, cookie'siz) → popup
  // 3CX shabloni token yaratadi → oddiy webhook ham uni talab qiladi (UI'da ko'rsatiladi)
  await page.getByRole('button', { name: "Manzilni ko'rsatish" }).click();
  const token = (await page.getByTestId('pbx-token').textContent())!.trim();
  expect(token.length).toBeGreaterThan(10);
  const pbx = await playwright.request.newContext({ baseURL, extraHTTPHeaders: { 'X-Crm-Token': token } });
  const path = new URL(url).pathname;
  const send = async (body: object) => expect((await pbx.post(path, { data: body })).status()).toBe(200);
  // Real vaqt ulanishi ochilgach hodisa yuboriladi: popup zaxira so'rovni (30 s) kutmasdan darhol chiqishi kerak
  const wsOpen = page.waitForEvent('websocket', (ws) => ws.url().includes('/api/v1/chat/ws'));
  await page.goto('/calls');
  await wsOpen;
  await page.waitForTimeout(1500); // dastlabki ro'yxat yuklanib bo'lsin
  await send({ event: 'ringing', callId: `e2e-${num}`, direction: 'in', from: num, ext: '7001' });
  const popup = page.getByTestId('call-popup');
  await expect(popup).toContainText(num, { timeout: 2_500 });
  await expect(popup).toContainText('Yangi lid yaratildi');

  // 3) Javobsiz → popup yo'qoladi, jurnalda "javobsiz", qayta qo'ng'iroq vazifasi
  await send({ event: 'missed', callId: `e2e-${num}`, direction: 'in' });
  await expect(popup).toBeHidden({ timeout: 2_500 });
  await page.reload();
  const row = page.getByTestId('calls-table').getByRole('row').filter({ hasText: num });
  await expect(row).toContainText('javobsiz');
  await expect(row.getByRole('link', { name: 'vazifa' })).toBeVisible();
  await expect(page.getByTestId('calls-unreturned')).not.toContainText(/^0$/);

  // Lid kartasiga o'tib, qo'ng'iroq tarixini ko'ramiz
  await row.getByRole('link', { name: `Qo'ng'iroq ${num}` }).click();
  await expect(page).toHaveURL(/\/leads\/[0-9a-f-]{36}$/);
  await page.getByRole('button', { name: /Faoliyat|Tarix/ }).first().click();
  await expect(page.getByText("Javobsiz qo'ng'iroq").first()).toBeVisible();

  await page.goto('/tasks');
  await expect(page.getByText(`Qayta qo'ng'iroq qiling: ${num}`).first()).toBeVisible();
  await pbx.dispose();
});
