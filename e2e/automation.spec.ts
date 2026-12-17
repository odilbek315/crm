import { expect, test } from '@playwright/test';
import { STATE } from './helpers';

test.use({ storageState: STATE });

test("Avtomatika: qoida yaratish → yangi lid → vazifa va jurnal; Telegram bo'limi", async ({ page }) => {
  const s = Date.now();
  await page.goto('/settings?tab=automation');
  await page.getByRole('button', { name: 'Yangi qoida' }).click();
  const ed = page.getByTestId('rule-editor');
  await ed.getByLabel('Qoida nomi').fill(`Sayt lidlari ${s}`);
  await ed.getByLabel('Hodisa').selectOption({ label: 'Yangi lid' });
  await ed.getByRole('button', { name: "Shart qo'shish" }).click();
  await ed.getByLabel('Maydon').selectOption({ label: 'Nomi' });
  await ed.getByLabel('Taqqoslash').selectOption({ label: 'ichida bor' });
  await ed.getByLabel('Qiymat').fill(`AvtoLid ${s}`);
  await ed.getByLabel('Amal turi').selectOption({ label: 'Vazifa yaratish' });
  await ed.getByLabel('Vazifa nomi').fill('Qayta qo\'ng\'iroq: {name}');
  await ed.getByLabel('Muhimlik').selectOption({ label: 'Yuqori' });
  await ed.getByRole('button', { name: 'Saqlash' }).click();
  await expect(page.getByTestId(`rule-Sayt lidlari ${s}`)).toBeVisible();

  await page.goto('/leads');
  await page.getByRole('button', { name: "Lid qo'shish" }).click();
  await page.getByLabel("To'liq ism").fill(`AvtoLid ${s}`);
  await page.getByLabel('Email').fill(`avto${s}@example.uz`);
  await page.getByRole('button', { name: 'Saqlash' }).click();
  // Saqlash so'rovi tugashini kutamiz — aks holda keyingi sahifaga o'tish so'rovni uzib qo'yadi
  await expect(page.getByRole('dialog')).toBeHidden();
  await expect(page.getByText(`AvtoLid ${s}`).first()).toBeVisible();

  // Fon ishchisi ~5 soniyada bajaradi
  await page.goto('/settings?tab=automation');
  await expect(page.getByTestId('automation-runs')).toContainText(`Sayt lidlari ${s}`, { timeout: 60000 });
  await expect(page.getByTestId('automation-runs')).toContainText('vazifa yaratildi');
  await page.goto('/tasks');
  await expect(page.getByText(`Qayta qo'ng'iroq: AvtoLid ${s}`).first()).toBeVisible();

  await page.goto('/settings?tab=notifications');
  await expect(page.getByTestId('tg-status')).toBeVisible();
});
