import { deflateSync } from 'node:zlib';
import { expect, test, type Browser, type BrowserContext, type Page } from '@playwright/test';
import { mailToken, randomPassword, selectByText, STATE, uniqueEmail } from './helpers';

/**
 * Chat guruhlari (docs/CHAT_GROUPS.md): ma'lumot oynasi, nom/tavsif/rasm, a'zo qo'shish/chiqarish, admin, qadash, ovozsiz,
 * arxiv, taklif havolasi, chiqish va o'chirish. Uch foydalanuvchi: Ega (umumiy sessiya) va ikki taklif qilingan hamkasb.
 */
test.use({ storageState: STATE });
test.describe.configure({ mode: 'serial' });

const stamp = Date.now();
const name1 = `E2E Guruhdosh ${stamp}`;
const name2 = `E2E Yangi ${stamp}`;
const group = `E2E Guruh ${stamp}`;
const renamed = `${group} (yangi)`;
let owner: BrowserContext; let c1: BrowserContext; let c2: BrowserContext;
let op: Page; let p1: Page; let p2: Page;
let cred2 = { email: '', pw: '' };

/** Matn bo'yicha (maxsus belgilar — masalan, qavslar — so'zma-so'z). */
const re = (text: string) => new RegExp(text.replace(/[.*+?^${}()|[\]\\]/g, '\\$&'));
const conv = (p: Page) => p.getByTestId('chat-conversation');
const composer = (p: Page) => p.getByTestId('chat-composer');
const input = (p: Page) => composer(p).getByRole('textbox', { name: 'Xabar' });
const bubble = (p: Page, text: string) => p.getByTestId('chat-message').filter({ has: p.getByTestId('chat-message-body').getByText(text, { exact: true }) }).last();
const system = (p: Page, text: string | RegExp) => p.getByTestId('chat-system').filter({ hasText: text }).last();
const listItem = (p: Page, title: string | RegExp) => p.locator('aside').getByRole('button', { name: title }).first();
const info = (p: Page) => p.getByRole('dialog', { name: /Guruh ma'lumotlari|Suhbat ma'lumotlari/ });
const confirmDlg = (p: Page) => p.getByRole('alertdialog');

async function send(p: Page, text: string) {
  await input(p).fill(text);
  await composer(p).getByTestId('chat-send').click();
  await bubble(p, text).waitFor();
}

async function openInfo(p: Page, tab?: string) {
  await conv(p).getByTestId('chat-header-info').click();
  await expect(info(p)).toBeVisible();
  if (tab) await info(p).getByTestId(`gi-tab-${tab}`).click();
}
const closeInfo = (p: Page) => info(p).getByRole('button', { name: 'Yopish' }).click();

/** Haqiqiy, dekodlanadigan PNG (rasm tekshiruvidan o'tadi). */
function png(w: number, h: number): Buffer {
  const crcTable = Array.from({ length: 256 }, (_, n) => { let c = n; for (let k = 0; k < 8; k++) c = c & 1 ? 0xedb88320 ^ (c >>> 1) : c >>> 1; return c >>> 0; });
  const crc = (b: Buffer) => { let c = 0xffffffff; for (const x of b) c = crcTable[(c ^ x) & 0xff] ^ (c >>> 8); return (c ^ 0xffffffff) >>> 0; };
  const chunk = (type: string, data: Buffer) => {
    const len = Buffer.alloc(4); len.writeUInt32BE(data.length);
    const td = Buffer.concat([Buffer.from(type), data]);
    const c = Buffer.alloc(4); c.writeUInt32BE(crc(td));
    return Buffer.concat([len, td, c]);
  };
  const ihdr = Buffer.alloc(13); ihdr.writeUInt32BE(w, 0); ihdr.writeUInt32BE(h, 4); ihdr[8] = 8; ihdr[9] = 2;
  const raw = Buffer.alloc((w * 3 + 1) * h);
  for (let y = 0; y < h; y++) for (let x = 0; x < w; x++) { const o = y * (w * 3 + 1) + 1 + x * 3; raw[o] = (x * 7) & 255; raw[o + 1] = 120; raw[o + 2] = (y * 5) & 255; }
  return Buffer.concat([Buffer.from([137, 80, 78, 71, 13, 10, 26, 10]), chunk('IHDR', ihdr), chunk('IDAT', deflateSync(raw)), chunk('IEND', Buffer.alloc(0))]);
}

async function invite(browser: Browser, name: string, prefix: string): Promise<{ ctx: BrowserContext; page: Page; email: string; pw: string }> {
  const email = uniqueEmail(prefix);
  await op.goto('/settings?tab=members');
  await op.getByLabel('Email').fill(email);
  await selectByText(op.getByLabel('Rol'), 'Sotuvchi');
  await op.getByRole('button', { name: 'Yuborish' }).click();
  await expect(op.getByText('Taklif yuborildi')).toBeVisible();
  const token = await mailToken(email);
  const ctx = await browser.newContext({ storageState: { cookies: [], origins: [] }, viewport: { width: 1280, height: 860 }, locale: 'uz-UZ' });
  const page = await ctx.newPage();
  await page.goto(`/auth/accept-invite?token=${token}`);
  await page.getByLabel('Ismingiz').fill(name);
  const pw = randomPassword();
  await page.getByLabel('Parol (kamida 10 belgi)').fill(pw);
  await page.getByLabel('Parolni takrorlang').fill(pw);
  await page.getByRole('button', { name: 'Qabul qilish' }).click();
  await expect(page).toHaveURL(/\/$/);
  return { ctx, page, email, pw };
}

test.beforeAll(async ({ browser }) => {
  owner = await browser.newContext({ storageState: STATE, viewport: { width: 1280, height: 860 }, locale: 'uz-UZ' });
  op = await owner.newPage();
  ({ ctx: c1, page: p1 } = await invite(browser, name1, 'chat-grp1'));
  let e2 = ''; let w2 = '';
  ({ ctx: c2, page: p2, email: e2, pw: w2 } = await invite(browser, name2, 'chat-grp2'));
  cred2 = { email: e2, pw: w2 };

  // Ega guruh yaratadi (1-hamkasb bilan)
  await op.goto('/chat');
  await op.getByRole('button', { name: 'Yangi suhbat' }).click();
  const dlg = op.getByRole('dialog', { name: /Yangi suhbat|Yangi guruh/ });
  await dlg.getByRole('button', { name: 'Guruh yaratish' }).click();
  await dlg.getByPlaceholder('Guruh nomi').fill(group);
  await dlg.getByRole('button', { name: re(name1) }).click();
  await dlg.getByRole('button', { name: 'Yaratish' }).click();
  await expect(conv(op).locator('header').getByText(group)).toBeVisible();
  await expect(system(op, 'guruhni yaratdi')).toBeVisible();
  await p1.goto('/chat');
  await p2.goto('/chat');
});

test.afterAll(async () => { await owner?.close(); await c1?.close(); await c2?.close(); });

test('info: name and description edits show a system message to members live', async () => {
  await listItem(p1, re(group)).click();
  await expect(system(p1, 'guruhni yaratdi')).toBeVisible();
  // Oddiy a'zo standart holatda tahrirlay olmaydi
  await openInfo(p1);
  await expect(info(p1).getByTestId('gi-edit')).toHaveCount(0);
  await expect(info(p1).getByTestId('gi-tab-settings')).toHaveCount(0);
  await closeInfo(p1);

  await openInfo(op);
  await info(op).getByTestId('gi-edit').click();
  await info(op).getByTestId('gi-title-input').fill(renamed);
  await info(op).getByTestId('gi-desc-input').fill('Sotuv jamoasi uchun');
  await info(op).getByTestId('gi-save').click();
  await expect(info(op).getByTestId('gi-name')).toHaveText(renamed);
  await expect(info(op).getByTestId('gi-desc')).toHaveText('Sotuv jamoasi uchun');
  await closeInfo(op);
  await expect(system(p1, `guruh nomini o'zgartirdi: «${renamed}»`)).toBeVisible();
  await expect(system(p1, "guruh tavsifini o'zgartirdi")).toBeVisible();
  await expect(conv(p1).locator('header').getByText(renamed)).toBeVisible();
});

test('photo: upload goes through crop and appears for members', async () => {
  await openInfo(op);
  await op.locator('input[type=file][accept^="image/"]').last().setInputFiles({ name: 'guruh.png', mimeType: 'image/png', buffer: png(320, 240) });
  await op.getByTestId('crop-save').click();
  await expect(op.getByText('Guruh rasmi yangilandi')).toBeVisible();
  await closeInfo(op);
  await expect(system(p1, "guruh rasmini o'zgartirdi")).toBeVisible();
  await expect(conv(p1).locator('header img[src*="/photo?v="]')).toBeVisible();
});

test('members: add, make admin, remove', async () => {
  await openInfo(op, 'members');
  await info(op).getByTestId('gi-add').click();
  await info(op).getByTestId('gi-add-panel').getByRole('button', { name: re(name2) }).click();
  await info(op).getByTestId('gi-add-confirm').click();
  await expect(info(op).getByTestId('gi-member').filter({ hasText: name2 })).toBeVisible();
  await info(op).getByTestId('gi-member').filter({ hasText: name1 }).getByTestId('gi-role').click();
  await expect(info(op).getByTestId('gi-member').filter({ hasText: name1 }).getByText('Admin', { exact: true })).toBeVisible();
  await closeInfo(op);
  await expect(system(p1, re(`guruhga qo'shdi: ${name2}`))).toBeVisible();
  await expect(system(p1, 'admin qildi: Siz')).toBeVisible();
  await expect(listItem(p2, re(renamed))).toBeVisible();
  // Yangi admin endi sozlamalarni ko'radi
  await openInfo(p1);
  await expect(info(p1).getByTestId('gi-tab-settings')).toBeVisible();
  await closeInfo(p1);
});

test('pin: a pinned message shows a bar for everyone and jumps to the message', async () => {
  await send(p1, 'Ertaga 10:00 da yig\'ilish');
  const msg = bubble(op, 'Ertaga 10:00 da yig\'ilish');
  await msg.waitFor();
  await msg.locator('[role=article]').click({ button: 'right' });
  await op.getByTestId('chat-message-sheet').getByTestId('chat-pin-action').click();
  await expect(op.getByText('Xabar qadaldi')).toBeVisible();
  await expect(p1.getByTestId('chat-pinned-bar')).toContainText('Ertaga 10:00');
  await expect(system(p1, "xabarni qadab qo'ydi")).toBeVisible();
  await p1.getByTestId('chat-pinned-open').click();
  await expect(bubble(p1, 'Ertaga 10:00 da yig\'ilish').locator('[data-highlighted]')).toBeVisible();
});

test('mute is personal: bell icon only for the one who muted', async () => {
  await listItem(p2, re(renamed)).click();
  await openInfo(p2);
  await info(p2).getByTestId('gi-mute-forever').click();
  await expect(info(p2).getByTestId('gi-mute-forever')).toHaveAttribute('aria-pressed', 'true');
  await closeInfo(p2);
  await listItem(op, re(renamed)).click();
  await send(op, 'Ovozsiz tekshiruv');
  const item = p2.locator('aside li').filter({ hasText: renamed });
  await expect(item.getByLabel('Ovozsiz')).toBeVisible();
  await expect(op.locator('aside li').filter({ hasText: renamed }).getByLabel('Ovozsiz')).toHaveCount(0);
});

test('archive makes the group read-only for everyone until restored', async () => {
  await openInfo(op, 'settings');
  await info(op).getByTestId('gi-archive').click();
  await confirmDlg(op).getByRole('button', { name: 'Arxivlash' }).click();
  await expect(op.getByText('Guruh arxivlandi')).toBeVisible();
  await closeInfo(op);
  await expect(conv(p1).getByTestId('chat-archived')).toBeVisible();
  await expect(composer(p1)).toHaveCount(0);
  await expect(system(p1, 'guruhni arxivladi')).toBeVisible();
  await conv(op).getByTestId('chat-unarchive').click();
  await expect(composer(p1)).toBeVisible();
  await send(p1, 'Yana yoza olamiz');
});

test('invite link: removed member cannot use the old link; a new link lets them back in after confirming', async () => {
  await openInfo(op, 'settings');
  await info(op).getByTestId('gi-invite-create').click();
  const oldUrl = await info(op).getByTestId('gi-invite-url').inputValue();
  expect(oldUrl).toMatch(/\/chat\?join=[A-Za-z0-9_-]{43}$/);
  await info(op).getByTestId('gi-tab-members').click();
  await info(op).getByTestId('gi-member').filter({ hasText: name2 }).getByTestId('gi-remove').click();
  await confirmDlg(op).getByRole('button', { name: 'Chiqarish' }).click();
  await expect(info(op).getByTestId('gi-member').filter({ hasText: name2 })).toHaveCount(0);
  await expect(listItem(p2, re(renamed))).toHaveCount(0);

  // Eski havola endi ishlamaydi
  await p2.goto(oldUrl);
  await expect(p2.getByTestId('chat-join').getByRole('alert')).toBeVisible();
  await expect(p2).toHaveURL(/\/chat$/); // token manzil satrida qolmaydi
  await p2.getByTestId('chat-join').getByRole('button', { name: 'Bekor qilish' }).click();

  await info(op).getByTestId('gi-tab-settings').click();
  await info(op).getByTestId('gi-invite-create').click();
  const url = await info(op).getByTestId('gi-invite-url').inputValue();
  expect(url).not.toBe(oldUrl);
  await closeInfo(op);
  await p2.goto(url);
  await expect(p2.getByTestId('chat-join')).toContainText(renamed);
  await expect(listItem(p2, re(renamed))).toHaveCount(0); // tasdiqlamaguncha qo'shilmaydi
  await p2.getByTestId('chat-join-confirm').click();
  await expect(conv(p2).locator('header').getByText(renamed)).toBeVisible();
  await expect(system(op, "havola orqali qo'shildi")).toBeVisible();
});

test('invite link opened while signed out survives the login', async ({ browser }) => {
  await openInfo(op, 'settings');
  const url = await info(op).getByTestId('gi-invite-url').inputValue();
  await closeInfo(op);
  const fresh = await browser.newContext({ storageState: { cookies: [], origins: [] }, viewport: { width: 1280, height: 860 }, locale: 'uz-UZ' });
  try {
    const p = await fresh.newPage();
    await p.goto(url);
    await expect(p).toHaveURL(/\/auth\/login/);
    await p.getByLabel('Elektron Pochta').fill(cred2.email);
    await p.getByLabel('Parol', { exact: true }).fill(cred2.pw);
    await p.getByRole('button', { name: /Tizimga kirish/ }).click();
    await expect(p).toHaveURL(/\/chat$/);
    await expect(p.getByTestId('chat-join')).toContainText(renamed);
    await expect(p.getByTestId('chat-join')).toContainText('allaqachon');
  } finally { await fresh.close(); }
});

test('leaving and deleting: members are notified and the group disappears', async () => {
  await openInfo(p2);
  await info(p2).getByTestId('gi-leave').click();
  await confirmDlg(p2).getByRole('button', { name: 'Guruhdan chiqish' }).click();
  await expect(listItem(p2, re(renamed))).toHaveCount(0);
  await expect(system(op, 'guruhdan chiqdi')).toBeVisible();

  await openInfo(op, 'settings');
  await info(op).getByTestId('gi-delete').click();
  await confirmDlg(op).getByRole('button', { name: "Guruhni o'chirish" }).click();
  await expect(op.getByText("Guruh o'chirildi")).toBeVisible();
  await expect(listItem(op, re(renamed))).toHaveCount(0);
  await expect(listItem(p1, re(renamed))).toHaveCount(0);
  await expect(conv(p1)).toHaveCount(0);
});
