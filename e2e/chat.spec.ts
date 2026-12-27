import { expect, test } from '@playwright/test';
import { mailToken, randomPassword, selectByText, STATE, uniqueEmail } from './helpers';

test.use({ storageState: STATE });

test('Chat: umumiy real vaqt ulanishi ochiladi, bitta WebSocket', async ({ page }) => {
  const sockets: string[] = [];
  page.on('websocket', (ws) => sockets.push(ws.url()));
  await page.goto('/chat');
  await expect.poll(() => sockets.filter((u) => u.includes('/api/v1/chat/ws')).length).toBe(1);
  await expect(page.locator('[title="Ulanmoqda…"]')).toHaveCount(0, { timeout: 10_000 });
});

// UAT Z12: hamkasb kartochkasidagi "Chatda yozish" shaxsiy suhbatni ochib, uni tanlangan holda ko'rsatadi
test('Chat: kartochkadagi "Chatda yozish" suhbatni tanlaydi (mobil ham)', async ({ browser }) => {
  const email = uniqueEmail('chat-dm');
  const name = `E2E Hamkasb ${Date.now()}`;
  const owner = await browser.newContext({ storageState: STATE });
  const op = await owner.newPage();
  await op.goto('/settings?tab=members');
  await op.getByLabel('Email').fill(email);
  await selectByText(op.getByLabel('Rol'), 'Sotuvchi');
  await op.getByRole('button', { name: 'Yuborish' }).click();
  await expect(op.getByText('Taklif yuborildi')).toBeVisible();

  const token = await mailToken(email);
  const member = await browser.newContext({ storageState: { cookies: [], origins: [] } }); // fayl darajasidagi Ega holati meros bo'lmasin
  const mp = await member.newPage();
  await mp.goto(`/auth/accept-invite?token=${token}`);
  await mp.getByLabel('Ismingiz').fill(name);
  const pw = randomPassword();
  await mp.getByLabel('Parol (kamida 10 belgi)').fill(pw);
  await mp.getByLabel('Parolni takrorlang').fill(pw);
  await mp.getByRole('button', { name: 'Qabul qilish' }).click();
  await expect(mp).toHaveURL(/\/$/);
  await member.close();

  for (const width of [1280, 375]) {
    await op.setViewportSize({ width, height: 800 });
    await op.goto('/settings?tab=members');
    await op.getByRole('button', { name }).first().click();
    await op.getByTestId('person-card').getByRole('button', { name: 'Chatda yozish' }).click();
    await expect(op).toHaveURL(/\/chat$/);
    // Suhbat sarlavhasida hamkasb ismi; "Suhbatni tanlang" ko'rinmaydi
    await expect(op.locator('section header').getByText(name)).toBeVisible();
    await expect(op.getByText('Suhbatni tanlang')).toHaveCount(0);
  }
  await owner.close();
});
