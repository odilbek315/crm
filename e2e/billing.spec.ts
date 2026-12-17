import { execFileSync } from 'node:child_process';
import { expect, test } from '@playwright/test';
import { login, randomPassword, registerAndVerify, uniqueEmail } from './helpers';

/** Dev bazasida SQL (faqat lokal sinov uchun: sinov muddatini tugatish). */
function devSql(sql: string) {
  execFileSync('docker', ['compose', '-f', 'backend/docker-compose.dev.yml', 'exec', '-T', 'postgres', 'psql', '-U', 'postgres', '-d', 'crm', '-v', 'ON_ERROR_STOP=1', '-c', sql], { stdio: 'pipe' });
}

test('Tarif: yangi korxona sinovda; sinov tugagach Bepul tarif, banner va qulflar ko\'rinadi', async ({ page }) => {
  const email = uniqueEmail('tarif');
  const password = randomPassword();
  const org = `E2E Tarif ${Date.now()}`;
  await registerAndVerify(page, org, 'Tarif Egasi', email, password);
  await expect(page.getByText('Email tasdiqlandi')).toBeVisible();
  await login(page, email, password);

  await page.goto('/settings?tab=billing');
  await expect(page.getByTestId('plan-name')).toContainText('Biznes');
  await expect(page.getByTestId('plan-name')).toContainText('Sinov — 14 kun qoldi');
  await expect(page.getByRole('columnheader', { name: 'Bepul' })).toBeVisible();
  await expect(page.getByTestId('usage-users')).toContainText('1 / cheksiz');
  await expect(page.getByTestId('plan-banner')).toHaveCount(0);

  devSql(`update org_subscriptions set trial_ends_at = now() - interval '1 minute' where org_id = (select id from organizations where name = '${org.replace(/'/g, "''")}')`);
  await page.waitForTimeout(31_000); // server keshi (30 s)
  await page.reload();
  await expect(page.getByTestId('plan-name')).toContainText('Bepul');
  await expect(page.getByTestId('plan-banner')).toContainText('Sinov muddati tugadi');
  await expect(page.getByTestId('usage-users')).toContainText('1 / 3');

  await page.goto('/marketplace');
  await expect(page.getByTestId('catalog-ai_openai').getByTestId('plan-locked')).toContainText('Biznes');
  await page.goto('/developer');
  await expect(page.getByTestId('plan-locked')).toContainText('Biznes');
  await page.getByLabel('Kalit nomi', { exact: true }).fill('Bloklangan');
  await page.getByRole('checkbox', { name: 'customers.read' }).check();
  await page.getByRole('button', { name: 'Kalit yaratish' }).click();
  await expect(page.getByText('"REST API va webhooklar" imkoniyati "Biznes" tarifidan boshlab mavjud')).toBeVisible();
});
