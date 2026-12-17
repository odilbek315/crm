import { expect, test } from '@playwright/test';
import { STATE } from './helpers';

test.use({ storageState: STATE });

test("Platforma: oddiy foydalanuvchiga yopiq; Tarif bo'limida onlayn to'lov holati ko'rinadi", async ({ page }) => {
  await page.goto('/platform');
  await expect(page.getByText('Ruxsat yo\'q')).toBeVisible();
  await expect(page.getByRole('link', { name: 'Platforma boshqaruvi' })).toHaveCount(0);

  await page.goto('/settings?tab=billing');
  await expect(page.getByTestId('plan-name')).toBeVisible();
  // Dev muhitida narx/provayder yo'q — tushunarli xabar, to'lov tugmasi yo'q
  await expect(page.getByTestId('pay-unavailable')).toBeVisible();
});
