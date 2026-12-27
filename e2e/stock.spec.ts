import { expect, test } from '@playwright/test';
import { STATE, selectByText, pickRemote, uniqueEmail } from './helpers';

test.use({ storageState: STATE });

test('Sozlamalar: ombor rejimi almashadi, tashqi rejimda qoldiq qo\'lda tahrirlanmaydi, tarix saqlanadi', async ({ page }) => {
  await page.goto('/settings?tab=org');
  await expect(page.getByTestId('stock-current')).toContainText("Qoldiq CRM'da");

  await page.getByLabel('Rejim', { exact: true }).selectOption('external');
  await page.getByRole('button', { name: 'Rejimni saqlash' }).click();
  await expect(page.getByText('Ombor rejimi yangilandi')).toBeVisible();
  await expect(page.getByTestId('stock-current')).toContainText('Tashqi tizim');

  await page.goto('/warehouse');
  await expect(page.getByTestId('stock-mode')).toContainText('tashqi tizimdan');
  await page.getByRole('button', { name: "Mahsulot qo'shish" }).click();
  const pd = page.getByRole('dialog', { name: "Mahsulot qo'shish" });
  await expect(pd.getByLabel('Qoldiq')).toBeDisabled();
  await expect(pd.getByText("Qoldiq tashqi tizimdan olinadi")).toBeVisible();
  await pd.getByRole('button', { name: 'Bekor qilish' }).click();

  // Qaytarish: CRM, to'langanda
  await page.goto('/settings?tab=org');
  await page.getByLabel('Rejim', { exact: true }).selectOption('crm');
  await page.getByLabel('Faktura qoldiqni qachon kamaytiradi').selectOption('payment');
  await page.getByRole('button', { name: 'Rejimni saqlash' }).click();
  await expect(page.getByTestId('stock-current')).toContainText("to'langanda");
  await page.getByText("O'zgarishlar tarixi").click();
  await expect(page.getByText('Tashqi tizim (ERP / ombor dasturi)').last()).toBeVisible();

  // Keyingi testlar uchun standart holat
  await page.getByLabel('Faktura qoldiqni qachon kamaytiradi').selectOption('issue');
  await page.getByRole('button', { name: 'Rejimni saqlash' }).click();
  await expect(page.getByTestId('stock-current')).toContainText('chiqarilganda');
});

test("Xizmat turi: qoldiqsiz yaratiladi, ro'yxatda belgisi bor, fakturada qoldiq 0 bo'lsa ham tanlanadi", async ({ page }) => {
  const s = Date.now();
  const service = `Yetkazib berish ${s}`;
  const customer = `Xizmat mijoz ${s}`;

  await page.goto('/warehouse');
  await page.getByRole('button', { name: "Mahsulot qo'shish" }).click();
  const pd = page.getByRole('dialog', { name: "Mahsulot qo'shish" });
  await expect(pd.getByLabel('Qoldiq')).toBeVisible();
  await pd.getByLabel('Turi').selectOption('service');
  await expect(pd.getByLabel('Qoldiq')).toHaveCount(0); // xizmatda qoldiq maydoni yo'q
  await pd.getByLabel('Mahsulot nomi').fill(service);
  await pd.getByLabel('SKU').fill(`SV-${s}`);
  await pd.getByLabel('Toifa').fill('Xizmat');
  await pd.getByLabel('Birlik narxi').fill('50');
  await pd.getByRole('button', { name: 'Saqlash' }).click();
  await expect(pd).toBeHidden();
  const row = page.getByRole('row').filter({ hasText: service });
  await expect(row.getByTestId('kind-service')).toHaveText('Xizmat');
  await expect(row.getByRole('button', { name: /Qoldiq harakati/ })).toHaveCount(0);

  await page.goto('/customers');
  await page.getByRole('button', { name: 'Yangi mijoz' }).click();
  const cd = page.getByRole('dialog', { name: 'Yangi mijoz' });
  await cd.getByLabel('Ism').fill(customer);
  await cd.getByLabel('Email').fill(uniqueEmail('sv'));
  await cd.getByRole('button', { name: 'Mijozni saqlash' }).click();
  await expect(cd).toBeHidden();

  await page.goto('/finance');
  await page.getByRole('button', { name: 'Faktura chiqarish' }).click();
  const inv = page.getByRole('dialog', { name: 'Yangi hisob-faktura yaratish' });
  await pickRemote(inv.getByLabel('Mijoz'), customer);
  await inv.getByLabel("To'lov muddati").fill('2030-01-31');
  await selectByText(inv.getByLabel('Mahsulotni tanlang... 1'), service);
  await inv.getByRole('button', { name: 'Faktura chiqarish' }).click();
  await expect(inv).toBeHidden();
  await expect(page.getByText(customer).first()).toBeVisible();
});
