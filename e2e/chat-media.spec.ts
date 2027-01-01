import { deflateSync } from 'node:zlib';
import { expect, test, type BrowserContext, type Locator, type Page } from '@playwright/test';
import fs from 'node:fs';
import path from 'node:path';
import { login, mailToken, OWNER_FILE, randomPassword, selectByText, STATE, uniqueEmail } from './helpers';

/**
 * Chat: fayllar, emoji, reaksiyalar, javob, so'rovnoma/viktorina (docs/CHAT_MEDIA.md). Ikki foydalanuvchi: Ega (umumiy sessiya)
 * va taklif qilingan hamkasb (alohida kontekst) — real vaqt hodisalari ikkinchi oynada tekshiriladi.
 * Skrinshotlar: CHAT_SHOTS=<papka> berilsa 1280/375, yorug'/qorong'i rejimda saqlanadi.
 */
test.use({ storageState: STATE });
test.describe.configure({ mode: 'serial' });

const SHOTS = process.env.CHAT_SHOTS ?? '';
const memberName = `E2E Media ${Date.now()}`;
let owner: BrowserContext; let member: BrowserContext;
let op: Page; let mp: Page;
let memberEmail = ''; let memberPw = '';

const composer = (p: Page) => p.getByTestId('chat-composer');
const input = (p: Page) => composer(p).getByRole('textbox', { name: 'Xabar' });
const bubble = (p: Page, text: string) => p.getByTestId('chat-message').filter({ has: p.getByTestId('chat-message-body').getByText(text, { exact: true }) }).last();

async function send(p: Page, text: string) {
  await input(p).fill(text);
  await composer(p).getByTestId('chat-send').click();
  await bubble(p, text).waitFor();
}

async function shot(p: Page, name: string, target?: Locator) {
  if (!SHOTS) return;
  fs.mkdirSync(SHOTS, { recursive: true });
  for (const mode of ['dark', 'light'] as const) {
    for (const width of [1280, 375]) {
      await p.evaluate((m) => document.documentElement.setAttribute('data-theme', m), mode);
      await p.setViewportSize({ width, height: 860 });
      await p.waitForTimeout(150);
      const file = path.join(SHOTS, `${name}-${width}-${mode}.png`);
      if (target && (await target.count())) await target.first().screenshot({ path: file }).catch(() => p.screenshot({ path: file }));
      else await p.screenshot({ path: file });
    }
  }
  await p.evaluate(() => document.documentElement.setAttribute('data-theme', 'dark'));
  await p.setViewportSize({ width: 1280, height: 860 });
}

test.beforeAll(async ({ browser }) => {
  owner = await browser.newContext({ storageState: STATE, viewport: { width: 1280, height: 860 }, locale: 'uz-UZ' });
  op = await owner.newPage();
  const email = uniqueEmail('chat-media');
  memberEmail = email;
  await op.goto('/settings?tab=members');
  await op.getByLabel('Email').fill(email);
  await selectByText(op.getByLabel('Rol'), 'Sotuvchi');
  await op.getByRole('button', { name: 'Yuborish' }).click();
  await expect(op.getByText('Taklif yuborildi')).toBeVisible();
  const token = await mailToken(email);

  member = await browser.newContext({ storageState: { cookies: [], origins: [] }, viewport: { width: 1280, height: 860 }, locale: 'uz-UZ' });
  mp = await member.newPage();
  await mp.goto(`/auth/accept-invite?token=${token}`);
  await mp.getByLabel('Ismingiz').fill(memberName);
  const pw = randomPassword();
  memberPw = pw;
  await mp.getByLabel('Parol (kamida 10 belgi)').fill(pw);
  await mp.getByLabel('Parolni takrorlang').fill(pw);
  await mp.getByRole('button', { name: 'Qabul qilish' }).click();
  await expect(mp).toHaveURL(/\/$/);

  // Ega shaxsiy suhbat ochadi va birinchi xabarni yozadi
  await op.goto('/chat');
  await op.getByRole('button', { name: 'Yangi suhbat' }).click();
  await op.getByRole('dialog', { name: 'Yangi suhbat' }).getByRole('button', { name: new RegExp(memberName) }).click();
  await expect(op.locator('[data-testid="chat-conversation"] header').getByText(memberName)).toBeVisible();
  await send(op, 'Salom, hamkasb!');

  await mp.goto('/chat');
  await mp.getByRole('button', { name: /E2E Owner/ }).first().click();
  await bubble(mp, 'Salom, hamkasb!').waitFor();
});

test.afterAll(async () => { await owner?.close(); await member?.close(); });

test.beforeEach(async () => { await op.bringToFront(); });

test('emoji: tanlagich kursor joyiga qo\'yadi, CDN\'ga so\'rov yo\'q, "so\'nggi"da saqlanadi', async () => {
  const external: string[] = [];
  op.on('request', (r) => { const u = new URL(r.url()); if (!['localhost', '127.0.0.1'].includes(u.hostname) && !u.hostname.endsWith('googleapis.com') && !u.hostname.endsWith('gstatic.com')) external.push(r.url()); });
  await input(op).fill('Ab');
  await input(op).evaluate((el: HTMLTextAreaElement) => el.setSelectionRange(1, 1));
  await composer(op).getByTestId('chat-emoji-open').click();
  const picker = op.getByTestId('emoji-picker');
  await picker.waitFor();
  const first = picker.locator('[frimousse-emoji]:visible').first();
  await first.waitFor({ timeout: 15_000 });
  await shot(op, 'emoji-picker', op.getByTestId('chat-conversation'));
  const emoji = (await first.textContent())!.trim();
  await first.click();
  await expect(input(op)).toHaveValue(`A${emoji}b`);
  // Qidiruv (ru ma'lumotlari, chunki emojibase'da o'zbekcha yo'q)
  const search = picker.getByRole('searchbox').or(picker.locator('input')).first();
  await search.fill('сердце'); // ruscha kalit so'zlar ham ishlaydi
  await expect(picker.locator('[frimousse-emoji]:visible').first()).toBeVisible();
  // UAT AA14: o'zbekcha qidiruv (lotin va kirill) va bo'lim nomlari
  for (const q of ['kul', 'кул', 'rahmat', 'smile']) {
    await search.fill(q);
    await expect(picker.locator('[frimousse-emoji]:visible').first(), q).toBeVisible();
    await expect(picker.getByText('Hech narsa topilmadi')).toHaveCount(0);
  }
  await search.fill('');
  await expect(picker.getByText("Kulgichlar va his-tuyg'ular")).toBeVisible();
  await op.keyboard.press('Escape');
  await expect(op.getByTestId('emoji-popover')).toHaveCount(0);
  const recent = await op.evaluate(() => localStorage.getItem('crm-chat-emoji-recent'));
  expect(JSON.parse(recent ?? '[]')[0]).toBe(emoji);
  expect(external, 'tashqi so\'rovlar').toEqual([]);
  await composer(op).getByTestId('chat-send').click();
  await bubble(op, `A${emoji}b`).waitFor();
});

test('reaksiya: ikkinchi foydalanuvchi real vaqtda ko\'radi, bosish almashtiradi', async () => {
  const mine = bubble(op, 'Salom, hamkasb!');
  await mine.getByRole('article').first().hover();
  await mine.getByTestId('chat-hover-bar').getByRole('button', { name: '👍 bilan munosabat bildirish' }).click();
  const chipOwner = mine.locator('[data-testid="chat-reaction"][data-emoji="👍"]');
  await expect(chipOwner).toHaveAttribute('aria-pressed', 'true');
  await expect(chipOwner).toContainText('1');

  await mp.bringToFront();
  const theirs = bubble(mp, 'Salom, hamkasb!');
  const chipMember = theirs.locator('[data-testid="chat-reaction"][data-emoji="👍"]');
  await expect(chipMember).toContainText('1');
  await expect(chipMember).toHaveAttribute('aria-pressed', 'false');
  await chipMember.click();
  await expect(chipMember).toHaveAttribute('aria-pressed', 'true');
  await expect(chipMember).toContainText('2');
  await expect(chipOwner).toContainText('2');
  // Kim qo'ygani — sichqoncha ustida
  await op.bringToFront();
  await chipOwner.hover();
  await expect(op.getByRole('tooltip')).toContainText(memberName);
  await shot(op, 'reactions', mine);
  // O'zimiznikini olib tashlash
  await chipOwner.click();
  await expect(chipOwner).toContainText('1');
  await expect(chipOwner).toHaveAttribute('aria-pressed', 'false');
  await expect(chipMember).toContainText('1');
});

test('javob: iqtibos ko\'rinadi, bosilsa asl xabarga o\'tadi va yoritiladi', async () => {
  await mp.bringToFront(); // fon oynada requestAnimationFrame to'xtaydi — Playwright "stable" tekshiruvi kutib qoladi
  const original = bubble(mp, 'Salom, hamkasb!');
  await original.getByRole('article').first().hover();
  await original.getByTestId('chat-hover-bar').getByRole('button', { name: 'Javob berish' }).click();
  await expect(composer(mp).getByTestId('chat-reply-draft')).toContainText('Salom, hamkasb!');
  await send(mp, 'Va alaykum salom');
  await expect(composer(mp).getByTestId('chat-reply-draft')).toHaveCount(0);

  await op.bringToFront();
  const reply = bubble(op, 'Va alaykum salom');
  await expect(reply.getByTestId('chat-reply-quote')).toContainText('Salom, hamkasb!');
  await reply.getByTestId('chat-reply-quote').click();
  await expect(bubble(op, 'Salom, hamkasb!').locator('[data-highlighted]')).toBeVisible();
  // Klaviatura: xabarga fokus + Enter → amallar oynasi
  await bubble(op, 'Va alaykum salom').getByRole('article').focus();
  await op.keyboard.press('Enter');
  const sheet = op.getByTestId('chat-message-sheet');
  await expect(sheet.getByRole('button', { name: 'Javob berish' })).toBeVisible();
  await op.keyboard.press('Escape');
  await expect(sheet).toHaveCount(0);
});

test('so\'rovnoma: ovoz ikkinchi foydalanuvchida va muallifda yangilanadi, qaytarib olish', async () => {
  await composer(op).getByTestId('chat-poll-open').click();
  const modal = op.getByTestId('chat-poll-modal');
  await modal.getByLabel('Savol *').fill('Uchrashuv qachon?');
  await modal.getByRole('textbox', { name: '1-variant' }).fill('Dushanba');
  await modal.getByRole('textbox', { name: '2-variant' }).fill('Seshanba');
  await modal.getByRole('button', { name: "Variant qo'shish" }).click();
  await modal.getByRole('textbox', { name: '3-variant' }).fill('Chorshanba');
  await shot(op, 'poll-modal', op.getByRole('dialog', { name: "Yangi so'rovnoma" }));
  await modal.getByTestId('chat-poll-create').click();
  await expect(modal).toHaveCount(0);

  const pollOwner = op.getByTestId('chat-poll').filter({ hasText: 'Uchrashuv qachon?' });
  // Muallif ham avval ovoz beradi (UAT AA20)
  await expect(pollOwner.getByTestId('chat-poll-total')).toHaveText("Natijani ko'rish uchun ovoz bering");
  const pollMember = mp.getByTestId('chat-poll').filter({ hasText: 'Uchrashuv qachon?' });
  await expect(pollMember.getByTestId('chat-poll-total')).toHaveText("Natijani ko'rish uchun ovoz bering");
  await mp.bringToFront();
  await shot(mp, 'poll-before', pollMember);
  await pollMember.getByTestId('chat-poll-option').filter({ hasText: 'Seshanba' }).click();
  await expect(pollMember.getByTestId('chat-poll-total')).toHaveText('1 kishi ovoz berdi');
  await expect(pollMember.locator('[data-testid="chat-poll-result"][data-chosen]')).toContainText('Seshanba');
  await expect(pollMember.locator('[data-testid="chat-poll-result"][data-chosen]')).toContainText('100%');
  await shot(mp, 'poll-after', pollMember);
  await op.bringToFront();
  await expect(pollOwner.getByTestId('chat-poll-total')).toHaveText("Natijani ko'rish uchun ovoz bering");
  await expect(pollOwner.getByTestId('chat-poll-result')).toHaveCount(0);
  // Muallif ovoz beradi — natija va kim ovoz bergani ko'rinadi
  await pollOwner.getByTestId('chat-poll-option').filter({ hasText: 'Dushanba' }).click();
  await expect(pollOwner.getByTestId('chat-poll-total')).toHaveText('2 kishi ovoz berdi');
  await expect(pollMember.getByTestId('chat-poll-total')).toHaveText('2 kishi ovoz berdi');
  await pollOwner.getByTestId('chat-poll-result').filter({ hasText: 'Seshanba' }).getByRole('button', { name: /Ovoz berganlar: 1/ }).click();
  await expect(pollOwner.getByTestId('chat-poll-voters')).toContainText(memberName);
  // Qaytarib olish → yana tanlash
  await mp.bringToFront();
  await pollMember.getByTestId('chat-poll-retract').click();
  await expect(pollMember.getByTestId('chat-poll-option').first()).toBeVisible();
  await expect(pollOwner.getByTestId('chat-poll-total')).toHaveText('1 kishi ovoz berdi');
  // Muallif yopadi
  await op.bringToFront();
  await pollOwner.getByTestId('chat-poll-close').click();
  await op.getByTestId('confirm-ok').click();
  await expect(pollMember.getByTestId('chat-poll-closed')).toBeVisible();
  await expect(pollMember.getByTestId('chat-poll-option')).toHaveCount(0);
  // Ro'yxatdagi ko'rinish
  await expect(mp.getByTestId('chat-conv-preview').first()).toContainText('📊 Uchrashuv qachon?');
});

test('viktorina: javobdan keyin to\'g\'ri javob va izoh ko\'rinadi', async () => {
  await composer(op).getByTestId('chat-poll-open').click();
  const modal = op.getByTestId('chat-poll-modal');
  await modal.getByRole('radio', { name: 'Viktorina' }).click();
  await modal.getByLabel('Savol *').fill('2 + 2 = ?');
  await modal.getByRole('textbox', { name: '1-variant' }).fill('3');
  await modal.getByRole('textbox', { name: '2-variant' }).fill('4');
  await modal.getByTestId('chat-poll-create').click();
  await expect(modal.getByRole('alert')).toHaveText("To'g'ri javobni belgilang");
  await modal.getByRole('radio', { name: "2-variant to'g'ri javob" }).check();
  await modal.getByLabel('Izoh (ixtiyoriy)').fill('Ikki karra ikki — to\'rt.');
  await modal.getByTestId('chat-poll-create').click();
  await expect(modal).toHaveCount(0);

  await mp.bringToFront();
  const quiz = mp.getByTestId('chat-poll').filter({ hasText: '2 + 2 = ?' });
  await expect(quiz).toHaveAttribute('data-kind', 'quiz');
  await quiz.getByTestId('chat-poll-option').filter({ hasText: /^3$/ }).click();
  await expect(quiz.locator('[data-testid="chat-poll-result"][data-wrong]')).toContainText('3');
  await expect(quiz.locator('[data-testid="chat-poll-result"][data-correct]')).toContainText('4');
  await expect(quiz.getByTestId('chat-poll-explanation')).toContainText('Ikki karra ikki');
  await expect(quiz.getByTestId('chat-poll-retract')).toHaveCount(0); // viktorinada qaytarib bo'lmaydi
  await shot(mp, 'quiz-after', quiz);
});

test('tahrirlash: so\'rovnomada tahrir yo\'q, matnda bor', async () => {
  await op.bringToFront();
  const poll = op.getByTestId('chat-message').filter({ has: op.getByTestId('chat-poll').filter({ hasText: '2 + 2 = ?' }) });
  await poll.getByRole('article').first().hover();
  await expect(poll.getByTestId('chat-hover-bar').getByRole('button', { name: 'Tahrirlash' })).toHaveCount(0);
  const text = bubble(op, 'Salom, hamkasb!');
  await text.getByRole('article').first().hover();
  await text.getByTestId('chat-hover-bar').getByRole('button', { name: 'Tahrirlash' }).click();
  await input(op).fill('Salom, hamkasb! (tahrir)');
  await composer(op).getByTestId('chat-send').click();
  await bubble(mp, 'Salom, hamkasb! (tahrir)').waitFor();
  // Iqtibos ham yangilangan matnni ko'rsatadi (asl xabar keshda)
  await expect(bubble(mp, 'Va alaykum salom').getByTestId('chat-reply-quote')).toContainText('(tahrir)');
});

// ---- Fayllar (backend'da yuklash endpointlari bo'lsa) ----
/** Haqiqiy (dekodlanadigan) 64×48 PNG — server rasmni qayta kodlaydi, buzuq rasm "fayl" bo'lib qoladi. */
function makePng(w: number, h: number): Buffer {
  const crcTable = Array.from({ length: 256 }, (_, n) => { let c = n; for (let k = 0; k < 8; k++) c = c & 1 ? 0xedb88320 ^ (c >>> 1) : c >>> 1; return c >>> 0; });
  const crc = (b: Buffer) => { let c = 0xffffffff; for (const x of b) c = crcTable[(c ^ x) & 0xff] ^ (c >>> 8); return (c ^ 0xffffffff) >>> 0; };
  const chunk = (type: string, data: Buffer) => {
    const t = Buffer.from(type, 'ascii');
    const len = Buffer.alloc(4); len.writeUInt32BE(data.length);
    const sum = Buffer.alloc(4); sum.writeUInt32BE(crc(Buffer.concat([t, data])));
    return Buffer.concat([len, t, data, sum]);
  };
  const ihdr = Buffer.alloc(13); ihdr.writeUInt32BE(w, 0); ihdr.writeUInt32BE(h, 4); ihdr.set([8, 2, 0, 0, 0], 8);
  const raw = Buffer.alloc(h * (1 + w * 3));
  for (let y = 0; y < h; y++) for (let x = 0; x < w; x++) raw.set([x * 4, y * 5, 180], y * (1 + w * 3) + 1 + x * 3);
  return Buffer.concat([Buffer.from([0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a]), chunk('IHDR', ihdr), chunk('IDAT', deflateSync(raw)), chunk('IEND', Buffer.alloc(0))]);
}
const PNG = makePng(64, 48);

test('fayllar: rasmlar + fayl + izoh, lightbox, yuklab olish havolasi', async () => {
  await composer(op).getByTestId('chat-file-input').setInputFiles([
    { name: 'rasm-1.png', mimeType: 'image/png', buffer: PNG },
    { name: 'rasm-2.png', mimeType: 'image/png', buffer: PNG },
    { name: 'hisobot-2026-yil-dekabr-oyi-uchun-juda-uzun-nom.txt', mimeType: 'text/plain', buffer: Buffer.from('salom dunyo\n') },
  ]);
  const tray = composer(op).getByTestId('chat-tray');
  await expect(tray.getByTestId('chat-tray-item')).toHaveCount(3);
  await expect(tray.locator('[data-status="done"]')).toHaveCount(3, { timeout: 30_000 });
  await shot(op, 'composer-tray', composer(op));
  await input(op).fill('Hisobot va rasmlar');
  await composer(op).getByTestId('chat-send').click();
  const msg = bubble(op, 'Hisobot va rasmlar');
  await msg.waitFor();
  await expect(tray).toHaveCount(0);
  await expect(msg.getByTestId('chat-image')).toHaveCount(2);
  const file = msg.getByTestId('chat-file');
  await expect(file).toHaveAttribute('download', 'hisobot-2026-yil-dekabr-oyi-uchun-juda-uzun-nom.txt');
  await expect(file).toHaveAttribute('href', /\/api\/v1\/chat\/attachments\/[^/]+\?download=1$/);

  // Ikkinchi foydalanuvchida: rasm to'ri, lightbox, strelkalar, Esc
  await mp.bringToFront();
  const theirs = bubble(mp, 'Hisobot va rasmlar');
  await expect(theirs.getByTestId('chat-image')).toHaveCount(2);
  await expect(theirs.locator('img').first()).toHaveJSProperty('complete', true);
  await shot(mp, 'image-grid', theirs);
  await shot(mp, 'file-row', theirs.getByTestId('chat-file'));
  await theirs.getByTestId('chat-image').first().click();
  const lb = mp.getByTestId('chat-lightbox');
  await expect(lb).toContainText('1 / 2');
  await mp.keyboard.press('ArrowRight');
  await expect(lb).toContainText('2 / 2');
  await expect(lb.getByTestId('chat-lightbox-download')).toHaveAttribute('download', 'rasm-2.webp'); // server rasmni WebP ga qayta kodlaydi
  await shot(mp, 'lightbox');
  await mp.keyboard.press('Escape');
  await expect(lb).toHaveCount(0);
  await expect(mp.getByTestId('chat-conv-preview').first()).toContainText('Hisobot va rasmlar');
});

test('fayllar: taqiqlangan .exe — xato belgisi server matni bilan, yuborishga to\'sqinlik qilmaydi', async () => {
  await composer(op).getByTestId('chat-file-input').setInputFiles([
    { name: 'setup.exe', mimeType: 'application/octet-stream', buffer: Buffer.from('MZ\x90\x00\x03\x00\x00\x00') },
    // kengaytma yolg'on: ichi EXE (MZ) — mazmun tekshiruvi (executable_blocked)
    { name: 'shartnoma.pdf', mimeType: 'application/pdf', buffer: Buffer.concat([Buffer.from('MZ'), Buffer.alloc(510, 0x90)]) },
    { name: 'izoh.txt', mimeType: 'text/plain', buffer: Buffer.from('ok') },
  ]);
  const tray = composer(op).getByTestId('chat-tray');
  const bad = tray.locator('[data-status="error"]');
  await expect(bad).toHaveCount(2, { timeout: 30_000 });
  for (const i of [0, 1]) {
    const text = (await bad.nth(i).getByTestId('chat-tray-error').textContent())!.trim();
    expect(text.length).toBeGreaterThan(3);
  }
  await expect(tray.getByTestId('chat-tray-excluded')).toBeVisible();
  await expect(tray.locator('[data-status="done"]')).toHaveCount(1);
  await expect(composer(op).getByTestId('chat-send')).toBeEnabled();
  await shot(op, 'composer-tray-error', composer(op));
  await composer(op).getByTestId('chat-send').click();
  await expect(tray).toHaveCount(0);
  await expect(op.getByTestId('chat-file').filter({ hasText: 'izoh.txt' }).last()).toBeVisible();
});

test('fayllar: 25 MB dan katta fayl serverga yuborilmaydi, sababi aytiladi (UAT AA7)', async () => {
  const uploads: string[] = [];
  const onReq = (r: import('@playwright/test').Request) => { if (r.method() === 'POST' && r.url().includes('/attachments')) uploads.push(r.url()); };
  op.on('request', onReq);
  // Diskdagi fayl: 26 MB ni bufer sifatida uzatish band mashinada daqiqadan oshadi
  const big = test.info().outputPath('katta.pdf');
  fs.writeFileSync(big, Buffer.alloc(26 * 1024 * 1024, 0x20));
  await composer(op).getByTestId('chat-file-input').setInputFiles(big);
  const tray = composer(op).getByTestId('chat-tray');
  const bad = tray.locator('[data-status="error"]');
  await expect(bad).toHaveCount(1);
  await expect(bad.getByTestId('chat-tray-error')).toContainText('25 MB');
  await op.waitForTimeout(500);
  op.off('request', onReq);
  expect(uploads, 'katta fayl yuborilmasligi kerak').toEqual([]);
  await bad.getByTestId('chat-tray-remove').click();
  await expect(tray).toHaveCount(0);
});

/** Boshqa varaq: AuthContext'ni chetlab, faqat cookie'ni almashtiradi (BroadcastChannel xabari yo'q). */
async function cookieSession(p: Page, as: { email: string; password: string } | null) {
  await p.evaluate(async (as) => {
    const csrf = async () => ((await (await fetch('/api/v1/auth/csrf')).json()) as { token: string }).token;
    // Hisob almashtirishda oraliq "chiqish" yo'q: aks holda 1-varaqning fon so'rovlari shu millisekundlarda 401 olib,
    // varaq qayta yuklanish o'rniga kirish sahifasiga o'tib qolardi (poyga). Kirish eski sessiya cookie'sini o'zi almashtiradi.
    if (!as) { await fetch('/api/v1/auth/logout', { method: 'POST', headers: { 'X-CSRF-Token': await csrf() } }); return; }
    const r = await fetch('/api/v1/auth/login', { method: 'POST', headers: { 'X-CSRF-Token': await csrf(), 'Content-Type': 'application/json' }, body: JSON.stringify(as) });
    if (!r.ok) throw new Error(`login ${r.status}`);
  }, as);
}

test('ikki varaq: boshqa varaqda boshqa hisobga kirilsa, eski varaq yangilanadi va eski nom bilan yozmaydi (UAT)', async () => {
  const ownerInfo = JSON.parse(fs.readFileSync(OWNER_FILE, 'utf8')) as { email: string; password: string };
  await mp.bringToFront();
  await mp.goto('/chat');
  await mp.getByRole('button', { name: /E2E Owner/ }).first().click();
  const tab2 = await member.newPage();
  await tab2.goto('/');

  // 1) Odatiy yo'l: 2-varaqda chiqib, Ega bilan kirildi — 1-varaq o'zi yangilanadi va endi Ega nomidan ko'rinadi
  await cookieSession(tab2, null);
  const reloaded = mp.waitForEvent('load');
  await login(tab2, ownerInfo.email, ownerInfo.password);
  await reloaded;
  await expect(mp.getByRole('button', { name: new RegExp(memberName) }).first()).toBeVisible();

  // 2) Xabar kelmagan holat (BroadcastChannel'siz): cookie jimgina a'zoga qaytdi. 1-varaq hali "Ega" —
  //    yozgan xabari server tomonidan rad etiladi (409), varaq yangilanadi, xabar a'zo nomidan ketmaydi.
  //    (Varaq orqa fondagi so'rovi orqali undan oldinroq ham yangilanishi mumkin — bu ham to'g'ri: xabar baribir ketmaydi.)
  await mp.getByRole('button', { name: new RegExp(memberName) }).first().click();
  await input(mp).fill('eski varaqdan');
  const again = mp.waitForEvent('load');
  await cookieSession(tab2, { email: memberEmail, password: memberPw });
  await composer(mp).getByTestId('chat-send').click({ timeout: 3000 }).catch(() => { /* allaqachon yangilangan */ });
  await again;
  await mp.getByRole('button', { name: /E2E Owner/ }).first().click();
  await expect(mp.getByTestId('chat-file').filter({ hasText: 'izoh.txt' }).last()).toBeVisible();
  await expect(mp.locator('[data-testid="chat-conversation"] header').getByText('E2E Owner')).toBeVisible();
  await expect(mp.getByTestId('chat-message-body').getByText('eski varaqdan', { exact: true })).toHaveCount(0);

  // 3) 1-varaq kirish sahifasida turibdi (boshqa varaqda chiqilgan), 2-varaqda kirildi — 1-varaq o'zi ichkariga o'tadi (UAT AA32)
  await cookieSession(tab2, null);
  await mp.reload();
  await expect(mp).toHaveURL(/\/auth\/login/);
  const inside = mp.waitForEvent('load');
  await login(tab2, memberEmail, memberPw);
  await inside;
  await expect(mp).not.toHaveURL(/\/auth\/login/);
  await expect(mp.getByRole('button', { name: /E2E Media/ }).or(mp.getByText(memberName)).first()).toBeVisible();
  await tab2.close();
});
