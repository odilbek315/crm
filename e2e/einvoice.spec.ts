import { expect, test } from '@playwright/test';
import { STATE, selectByText, pickRemote, uniqueEmail } from './helpers';

test.use({ storageState: STATE });

test("E-faktura: rekvizitlar to'ldiriladi, faktura oynasida tekshiruv ro'yxati ko'rinadi", async ({ page }) => {
  const s = Date.now();
  const customer = `EF mijoz ${s}`;
  const product = `EF mahsulot ${s}`;

  // Korxona rekvizitlari
  await page.goto('/settings?tab=org');
  const rq = page.getByTestId('requisites');
  await rq.getByLabel(/^STIR/).fill('12345');
  await expect(rq.getByText("STIR: 9 ta raqam bo'lishi kerak")).toBeVisible();
  await rq.getByLabel(/^STIR/).fill('300000001');
  await rq.getByLabel('Yuridik nomi').fill('Sinov MChJ');
  await rq.getByLabel('Yuridik manzil').fill('Toshkent sh.');
  await rq.getByLabel(/^Hisob raqami/).fill('20208000900100000001');
  await rq.getByLabel(/^Bank MFO/).fill('00014');
  await rq.getByLabel(/^QQS to'lovchi/).fill('326010000001');
  await rq.getByRole('button', { name: 'Saqlash' }).click();
  await expect(rq.getByText('Saqlandi')).toBeVisible();

  // Mijoz va uning STIR
  await page.goto('/customers');
  await page.getByRole('button', { name: 'Yangi mijoz' }).click();
  const cd = page.getByRole('dialog', { name: 'Yangi mijoz' });
  await cd.getByLabel('Ism').fill(customer);
  await cd.getByLabel('Email').fill(uniqueEmail('ef'));
  await cd.getByRole('button', { name: 'Mijozni saqlash' }).click();
  await expect(cd).toBeHidden();
  await page.getByText(customer).first().click();
  await page.getByRole('button', { name: 'Rekvizitlar' }).click();
  const crq = page.getByTestId('requisites');
  await crq.getByLabel(/^STIR/).fill('300000002');
  await crq.getByLabel('Yuridik manzil').fill('Samarqand');
  await crq.getByRole('button', { name: 'Saqlash' }).click();
  await expect(crq.getByText('Saqlandi')).toBeVisible();

  // Mahsulot MXIK kodi bilan
  await page.goto('/warehouse');
  await page.getByRole('button', { name: "Mahsulot qo'shish" }).click();
  const pd = page.getByRole('dialog', { name: "Mahsulot qo'shish" });
  await pd.getByLabel('Mahsulot nomi').fill(product);
  await pd.getByLabel('SKU').fill(`EF-${s}`);
  await pd.getByLabel('Toifa').fill('Sinov');
  await pd.getByLabel('Birlik narxi').fill('100');
  await pd.getByLabel('Qoldiq').fill('10');
  await pd.getByLabel('MXIK (IKPU) kodi').fill('02523001001000000');
  await pd.getByLabel("O'lchov birligi (qadoq) kodi").fill('1501');
  await pd.getByRole('button', { name: 'Saqlash' }).click();
  await expect(pd).toBeHidden();

  await page.goto('/finance');
  await page.getByRole('button', { name: 'Faktura chiqarish' }).click();
  const inv = page.getByRole('dialog', { name: 'Yangi hisob-faktura yaratish' });
  await pickRemote(inv.getByLabel('Mijoz'), customer);
  await inv.getByLabel("To'lov muddati").fill('2030-01-31');
  await selectByText(inv.getByLabel('Mahsulotni tanlang... 1'), product);
  await inv.getByRole('button', { name: 'Faktura chiqarish' }).click();
  await expect(inv).toBeHidden();

  const row = page.locator('div').filter({ hasText: customer }).filter({ has: page.getByRole('button', { name: 'E-faktura' }) }).last();
  await row.getByRole('button', { name: 'E-faktura' }).click();
  const ef = page.getByRole('dialog', { name: 'Elektron hisob-faktura' });
  const check = ef.getByTestId('ef-check');
  await expect(check).toBeVisible();
  // Rekvizitlar va MXIK to'liq — faqat valyuta (korxona USD da, so'm kursi kiritilmagan) qolishi mumkin
  await expect(check).not.toContainText('STIR');
  await expect(check).not.toContainText('MXIK');
  await expect(ef.getByTestId('ef-lines')).toContainText('02523001001000000');
});
