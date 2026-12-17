import { expect, test } from '@playwright/test';
import { STATE } from './helpers';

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
