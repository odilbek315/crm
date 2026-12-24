import { expect, test } from '@playwright/test';
import { STATE } from './helpers';

const PDF = Buffer.from('%PDF-1.4\n1 0 obj<<>>endobj\ntrailer<<>>\n%%EOF\n');
const PNG = Buffer.from([0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a, 0, 0, 0, 13, 0x49, 0x48, 0x44, 0x52]);

test.use({ storageState: STATE });

test("Hujjat yuklanadi, oynada ochiladi, yuklab olinadi va tasdiq bilan o'chiriladi", async ({ page }) => {
  const name = `e2e-shartnoma-${Date.now()}.pdf`;
  await page.goto('/documents');
  await expect(page.getByTestId('document-storage')).toContainText('MB');

  await page.getByTestId('document-file-input').setInputFiles({ name, mimeType: 'application/pdf', buffer: PDF });
  await expect(page.getByTestId('document-notice')).toContainText(name);

  const card = page.getByTestId('document-card').filter({ hasText: name });
  await expect(card).toBeVisible();
  await card.click();
  const modal = page.getByTestId('document-modal');
  await expect(modal).toBeVisible();
  await expect(modal.getByTestId('document-preview')).toBeVisible(); // PDF — blob URL orqali iframe

  const download = page.waitForEvent('download');
  await modal.getByTestId('document-download').click();
  expect((await download).suggestedFilename()).toBe(name);

  await modal.getByTestId('document-delete').click();
  await expect(page.getByTestId('document-delete-confirm')).toBeVisible();
  await page.getByTestId('document-delete-yes').click();
  await expect(page.getByTestId('document-modal')).toBeHidden();
  await expect(page.getByTestId('document-card').filter({ hasText: name })).toHaveCount(0);
});

test('Rasm oldindan ko\'rinadi; HTML faqat yuklab olinadi; .exe rad etiladi', async ({ page }) => {
  await page.goto('/documents');
  const img = `e2e-rasm-${Date.now()}.png`;
  await page.getByTestId('document-file-input').setInputFiles({ name: img, mimeType: 'image/png', buffer: PNG });
  await page.getByTestId('document-card').filter({ hasText: img }).click();
  await expect(page.getByTestId('document-modal').locator('img')).toBeVisible();
  await page.keyboard.press('Escape');

  const html = `e2e-sahifa-${Date.now()}.html`;
  await page.getByTestId('document-file-input').setInputFiles({ name: html, mimeType: 'text/html', buffer: Buffer.from('<script>alert(1)</script>') });
  await page.getByTestId('document-card').filter({ hasText: html }).click();
  await expect(page.getByTestId('document-modal').getByTestId('document-preview')).toHaveCount(0);
  await expect(page.getByTestId('document-modal')).toContainText('faqat yuklab olinadi');
  await page.keyboard.press('Escape');

  await page.getByTestId('document-file-input').setInputFiles({ name: 'virus.exe', mimeType: 'application/octet-stream', buffer: Buffer.from('MZ') });
  await expect(page.getByTestId('document-notice')).toContainText('.exe');
  await expect(page.getByTestId('document-card').filter({ hasText: 'virus.exe' })).toHaveCount(0);
});

test("Sozlamalar → Ma'lumotlar: eksport navbatga qo'yiladi, audit muddati tanlanadi", async ({ page }) => {
  await page.goto('/settings?tab=data');
  await page.getByTestId('export-request').click();
  await expect(page.getByText("Eksport navbatga qo'yildi")).toBeVisible();
  await expect(page.getByTestId('export-list')).toContainText(/Navbatda|Tayyorlanmoqda|Tayyor/);
  await expect(page.getByTestId('retention-select')).toBeVisible();
  // korxonani o'chirish tugmasi nom kiritilmaguncha faol emas
  await expect(page.getByTestId('org-delete-submit')).toBeDisabled();
});
