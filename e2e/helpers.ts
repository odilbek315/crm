import { expect, type Page } from '@playwright/test';

export const MAILPIT = process.env.E2E_MAILPIT ?? 'http://127.0.0.1:8025';
export const STATE = 'e2e/.auth/owner.json';
export const OWNER_FILE = 'e2e/.auth/owner-info.json';

/** Har ishga tushirishda yangi, takrorlanmas email (dev bazasi tozalanmaydi). */
export function uniqueEmail(prefix: string) {
  return `${prefix}.${Date.now()}.${Math.floor(Math.random() * 1e6)}@e2e.test`;
}

/** Mailpit'dan shu manzilga kelgan oxirgi xatdagi token=... qiymatini kutib oladi. */
export async function mailToken(to: string, timeoutMs = 15_000): Promise<string> {
  const until = Date.now() + timeoutMs;
  while (Date.now() < until) {
    const r = await fetch(`${MAILPIT}/api/v1/search?query=${encodeURIComponent(`to:"${to}"`)}&limit=5`);
    const list = (await r.json()) as { messages?: { ID: string }[] };
    for (const m of list.messages ?? []) {
      const msg = (await (await fetch(`${MAILPIT}/api/v1/message/${m.ID}`)).json()) as { Text?: string };
      const hit = /token=([A-Za-z0-9_-]+)/.exec(msg.Text ?? '');
      if (hit) return hit[1];
    }
    await new Promise((res) => setTimeout(res, 500));
  }
  throw new Error(`Mailpit: ${to} uchun token topilmadi`);
}

export async function login(page: Page, email: string, password: string) {
  await page.goto('/auth/login');
  await page.getByLabel('Elektron Pochta').fill(email);
  await page.getByLabel('Parol', { exact: true }).fill(password);
  await page.getByRole('button', { name: /Tizimga kirish/ }).click();
  await expect(page).toHaveURL(/\/$/);
}

/** Ro'yxatdan o'tish (UI) + emailni tasdiqlash (Mailpit havolasi orqali). */
export async function registerAndVerify(page: Page, org: string, name: string, email: string, password: string) {
  await page.goto('/auth/register');
  await page.getByLabel('Korxona nomi').fill(org);
  await page.getByLabel('Ismingiz').fill(name);
  await page.getByLabel('Elektron Pochta').fill(email);
  await page.getByLabel('Parol (kamida 10 belgi)').fill(password);
  await page.getByLabel('Parolni takrorlang').fill(password);
  await page.getByRole('button', { name: /Ro'yxatdan o'tish|Hisob yaratish/ }).click();
  const token = await mailToken(email);
  await page.goto(`/auth/verify-email?token=${token}`);
}

export function randomPassword() {
  return `E2e-${crypto.randomUUID()}`;
}

/** <select> ichidan matni bo'yicha variant tanlaydi (variant matnida qo'shimcha ma'lumot bo'lsa ham). */
export async function selectByText(select: import('@playwright/test').Locator, text: string) {
  const value = await select.locator('option', { hasText: text }).first().getAttribute('value');
  if (!value) throw new Error(`Variant topilmadi: ${text}`);
  await select.selectOption(value);
}

/** Serverda qidiriladigan tanlash maydoni (RemoteSelect): matn yoziladi, ro'yxatdan mos variant tanlanadi. */
export async function pickRemote(input: import('@playwright/test').Locator, text: string) {
  await input.click();
  await input.fill(text);
  await input.page().getByRole('option', { name: new RegExp(text.replace(/[.*+?^${}()|[\]\\]/g, '\\$&')) }).first().click();
}
