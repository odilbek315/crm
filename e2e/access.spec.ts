import { expect, test } from '@playwright/test';
import { login, mailToken, randomPassword, registerAndVerify, selectByText, STATE, uniqueEmail } from './helpers';

test('Owner sotuvchini taklif qiladi; sotuvchi taqiqlangan bo\'limda "ruxsat yo\'q" ko\'radi', async ({ browser }) => {
  const sellerEmail = uniqueEmail('sotuvchi');
  const owner = await browser.newContext({ storageState: STATE });
  const op = await owner.newPage();
  await op.goto('/settings?tab=members');
  await op.getByLabel('Email').fill(sellerEmail);
  await selectByText(op.getByLabel('Rol'), 'Sotuvchi');
  await op.getByRole('button', { name: 'Yuborish' }).click();
  await expect(op.getByText('Taklif yuborildi')).toBeVisible();
  await owner.close();

  const token = await mailToken(sellerEmail);
  const seller = await browser.newContext();
  const sp = await seller.newPage();
  await sp.goto(`/auth/accept-invite?token=${token}`);
  await sp.getByLabel('Ismingiz').fill('E2E Sotuvchi');
  const sellerPw = randomPassword();
  await sp.getByLabel('Parol (kamida 10 belgi)').fill(sellerPw);
  await sp.getByLabel('Parolni takrorlang').fill(sellerPw);
  await sp.getByRole('button', { name: 'Qabul qilish' }).click();
  await expect(sp).toHaveURL(/\/$/);

  await sp.goto('/audit');
  await expect(sp.getByText("Bu bo'limga ruxsatingiz yo'q")).toBeVisible();
  await sp.goto('/integrations');
  await expect(sp.getByText("Bu bo'limga ruxsatingiz yo'q")).toBeVisible();
  await sp.goto('/marketplace');
  await expect(sp.getByTestId('catalog-ai_gemini').getByText('Admin ulaydi')).toBeVisible();
  await sp.goto('/customers');
  await expect(sp.getByRole('button', { name: 'Yangi mijoz' })).toBeVisible(); // o'z mijozini yarata oladi
  await sp.goto('/bunday-sahifa-yoq');
  await expect(sp.getByText(/topilmadi/i).first()).toBeVisible();
  await seller.close();
});

// UAT 3-raund: hisobi bor foydalanuvchi taklifni qabul qilgach "a'zo emassiz" ekranida qolmaydi — yangi korxonaga o'tadi
test("Hisobi bor foydalanuvchi taklifni qabul qilgach taklif qilgan korxonaga o'tadi", async ({ browser }) => {
  const email = uniqueEmail('mavjud');
  const pw = randomPassword();
  const user = await browser.newContext();
  const up = await user.newPage();
  await registerAndVerify(up, `Oz korxonam ${Date.now()}`, 'Mavjud Foydalanuvchi', email, pw);
  await expect(up.getByText('Email tasdiqlandi')).toBeVisible();
  await login(up, email, pw);
  const before = (await (await up.request.get('/api/v1/auth/me')).json()).activeOrgId as string;

  const owner = await browser.newContext({ storageState: STATE });
  const op = await owner.newPage();
  const ownerOrg = (await (await op.request.get('/api/v1/auth/me')).json()).activeOrgId as string;
  await op.goto('/settings?tab=members');
  await op.getByLabel('Email').fill(email);
  await selectByText(op.getByLabel('Rol'), 'Sotuvchi');
  await op.getByRole('button', { name: 'Yuborish' }).click();
  await expect(op.getByText('Taklif yuborildi')).toBeVisible();
  await owner.close();

  const token = await mailToken(email);
  await up.goto(`/auth/accept-invite?token=${token}`);
  await up.getByRole('button', { name: 'Qabul qilish' }).click();
  await expect(up).toHaveURL(/\/$/);
  await expect.poll(async () => (await (await up.request.get('/api/v1/auth/me')).json()).activeOrgId).toBe(ownerOrg);
  expect(ownerOrg).not.toBe(before);
  await user.close();
});
