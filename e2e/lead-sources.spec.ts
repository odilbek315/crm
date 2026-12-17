import { expect, test } from '@playwright/test';
import { STATE } from './helpers';

test.use({ storageState: STATE });

test("Lid manbalari: telefonli lid, sayt formasi (UTM bilan), xarajat va lid narxi hisoboti", async ({ page, playwright, baseURL }) => {
  const stamp = Date.now();

  // 1) Emailsiz, telefon bilan lid; manba ro'yxatdan tanlanadi
  await page.goto('/leads');
  await page.getByRole('button', { name: "Lid qo'shish" }).click();
  const d = page.getByRole('dialog');
  await d.getByLabel("To'liq ism").fill(`Insta mijoz ${stamp}`);
  await d.getByLabel('Telefon').fill('+998 90 000 11 22');
  await d.getByLabel('Manba').selectOption('instagram');
  await d.getByRole('button', { name: 'Saqlash' }).click();
  await expect(d).toBeHidden();
  await page.getByPlaceholder('Lidlarni qidirish...').fill(`Insta mijoz ${stamp}`);
  await page.getByText(`Insta mijoz ${stamp}`).first().click();
  await expect(page.getByTestId('lead-source')).toHaveText('Instagram');
  await expect(page.getByText('+998 90 000 11 22')).toBeVisible();

  // 2) Sayt formasi: yaratish, kodni olish, tashqi saytdan yuborish (cookie'siz)
  await page.goto('/lead-sources');
  await page.getByRole('tab', { name: 'Sayt formalari' }).click();
  await page.getByLabel('Forma nomi').fill(`E2E forma ${stamp}`);
  await page.getByRole('button', { name: 'Forma yaratish' }).click();
  const code = await page.getByTestId('embed-code').textContent();
  const url = /action="([^"]+)"/.exec(code ?? '')?.[1];
  expect(url).toContain('/api/v1/public/forms/');
  const outside = await playwright.request.newContext({ baseURL });
  const res = await outside.post(url!, {
    headers: { Origin: 'https://shop.example.uz' },
    data: { name: `Sayt mijozi ${stamp}`, phone: '+998901234567', message: 'Narx kerak', utm_source: 'google', utm_campaign: `e2e_${stamp}` },
  });
  expect(res.status()).toBe(200);
  await outside.dispose();
  await page.reload();
  await page.getByRole('tab', { name: 'Sayt formalari' }).click();
  await expect(page.getByTestId('web-forms')).toContainText('1 ta ariza');

  // Lid kartasida UTM ko'rinadi
  await page.goto('/leads');
  await page.getByPlaceholder('Lidlarni qidirish...').fill(`Sayt mijozi ${stamp}`);
  await page.getByText(`Sayt mijozi ${stamp}`).first().click();
  await expect(page.getByTestId('lead-source')).toHaveText('Sayt formasi');
  await expect(page.getByText(`e2e_${stamp}`)).toBeVisible();

  // 3) Xarajat → hisobotda lid narxi
  await page.goto('/lead-sources');
  await page.getByRole('tab', { name: 'Reklama xarajati' }).click();
  await page.getByLabel('Manba').selectOption('instagram');
  await page.getByLabel('Summa').fill('500000');
  await page.getByRole('button', { name: 'Saqlash' }).click();
  await expect(page.getByRole('status').filter({ hasText: 'Saqlandi' })).toBeVisible();
  await expect(page.getByTestId('spend-table')).toContainText('Instagram');

  await page.getByRole('tab', { name: 'Hisobot' }).click();
  const insta = page.getByTestId('row-instagram');
  await expect(insta).toBeVisible();
  await expect(insta.getByTestId('cpl')).not.toHaveText('—');
  await expect(page.getByTestId('row-web_form')).toContainText('Sayt formasi');
  await expect(page.getByText(`e2e_${stamp}`)).toBeVisible(); // kampaniyalar jadvali

  // Keyingi ishga tushirishlar uchun xarajatni tozalaymiz
  await page.getByRole('tab', { name: 'Reklama xarajati' }).click();
  await page.getByTestId('spend-table').getByRole('button', { name: "O'chirish" }).first().click();
  await expect(page.getByTestId('spend-table')).toContainText('kiritilmagan');
});
