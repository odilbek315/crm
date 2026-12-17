import { expect, test } from '@playwright/test';
import { STATE } from './helpers';

test.use({ storageState: STATE });

test("Import: CSV'dan lidlar — sinov, ustunni o'zgartirish, dublikat o'tkaziladi, xato qatori ko'rsatiladi", async ({ page }) => {
  const s = Date.now();
  const csv = `Ism,Telefon,Pochta,Izoh\nImport Ali ${s},+998 91 ${String(s).slice(-7, -4)} ${String(s).slice(-4, -2)} ${String(s).slice(-2)},ali${s}@example.uz,x\nImport Vali ${s},,yomon-email,y\nImport Ali takror ${s},,ali${s}@example.uz,z\n`;
  await page.goto('/leads');
  await page.getByRole('button', { name: 'Import' }).click();
  const d = page.getByRole('dialog', { name: 'Fayldan import' });
  await d.getByLabel('Fayl').setInputFiles({ name: 'lidlar.csv', mimeType: 'text/csv', buffer: Buffer.from(csv) });

  await expect(d.getByTestId('import-created')).toHaveText('1');
  await expect(d.getByTestId('import-skipped')).toHaveText('1');
  await expect(d.getByTestId('import-failed')).toHaveText('1');
  await expect(d.getByTestId('import-errors')).toContainText('3-qator');
  await expect(d.getByLabel('Email', { exact: true })).toHaveValue('2'); // "Pochta" avtomatik moslandi

  // Email ustunini olib tashlasak — xato qatori yo'qoladi, takror ham endi telefon/email bo'yicha topilmaydi
  await d.getByLabel('Email', { exact: true }).selectOption('');
  await expect(d.getByTestId('import-failed')).toHaveText('2'); // emailsiz va telefonsiz qatorlar
  await d.getByLabel('Email', { exact: true }).selectOption({ label: 'Pochta' });
  await expect(d.getByTestId('import-created')).toHaveText('1');

  await d.getByRole('button', { name: 'Import qilish' }).click();
  await expect(d.getByText('Import tugadi: 3 qator.')).toBeVisible();
  await d.getByRole('button', { name: 'Yopish' }).last().click();
  await page.getByPlaceholder('Lidlarni qidirish...').fill(`Import Ali ${s}`);
  await expect(page.getByText(`Import Ali ${s}`).first()).toBeVisible();
});
