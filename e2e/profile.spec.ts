import { deflateSync, crc32 } from 'node:zlib';
import { expect, test } from '@playwright/test';
import { login, mailToken, randomPassword, registerAndVerify, uniqueEmail } from './helpers';

/** Haqiqiy PNG (w×h, RGB gradient) — brauzer ochishi va qayta kodlashi uchun. */
function png(w: number, h: number) {
  const chunk = (type: string, data: Buffer) => {
    const len = Buffer.alloc(4); len.writeUInt32BE(data.length);
    const td = Buffer.concat([Buffer.from(type, 'ascii'), data]);
    const crc = Buffer.alloc(4); crc.writeUInt32BE(crc32(td) >>> 0);
    return Buffer.concat([len, td, crc]);
  };
  const ihdr = Buffer.alloc(13);
  ihdr.writeUInt32BE(w, 0); ihdr.writeUInt32BE(h, 4); ihdr[8] = 8; ihdr[9] = 2;
  const raw = Buffer.alloc((w * 3 + 1) * h);
  for (let y = 0; y < h; y++) for (let x = 0; x < w; x++) {
    const o = y * (w * 3 + 1) + 1 + x * 3;
    raw[o] = (x * 255) / w; raw[o + 1] = (y * 255) / h; raw[o + 2] = 128;
  }
  return Buffer.concat([Buffer.from([137, 80, 78, 71, 13, 10, 26, 10]), chunk('IHDR', ihdr), chunk('IDAT', deflateSync(raw)), chunk('IEND', Buffer.alloc(0))]);
}

// Har test o'z hisobini ochadi: umumiy egasining emaili/ismi boshqa testlar uchun o'zgarmasin
test('Profil: rasm, lavozim/telefon, email almashtirish va kartochka', async ({ page }) => {
  const email = uniqueEmail('profile');
  const password = randomPassword();
  await registerAndVerify(page, `Profil ${Date.now()}`, 'Profil Egasi', email, password);
  await expect(page.getByText('Email tasdiqlandi')).toBeVisible();
  await login(page, email, password);

  // Menyu → Profil
  await page.getByRole('button', { name: /Profil menyusi|Profile menu|profil/i }).first().click();
  await page.getByTestId('menu-profile').click();
  await expect(page).toHaveURL(/\/profile$/);
  await expect(page.getByTestId('profile-page')).toBeVisible();

  // Rasm: tanlash → kesish oynasi → saqlash → sarlavhada rasm chiqadi
  await page.getByTestId('avatar-file').setInputFiles({ name: 'me.png', mimeType: 'image/png', buffer: png(600, 400) });
  await expect(page.getByTestId('crop-area')).toBeVisible();
  // Oyna foni butun ekranni yopadi (karta ichiga qamalib qolmaydi)
  const backdrop = await page.getByRole('dialog').evaluate((d) => { const r = d.parentElement!.getBoundingClientRect(); return { w: r.width, h: r.height, vw: innerWidth, vh: innerHeight }; });
  expect(backdrop.w).toBe(backdrop.vw); expect(backdrop.h).toBe(backdrop.vh);
  await page.getByTestId('crop-area').focus();
  await page.keyboard.press('+');
  await page.getByTestId('crop-save').click();
  await expect(page.getByText('Rasm yangilandi')).toBeVisible();
  const headerImg = page.locator('header img[src*="/avatar?v="]').first();
  await expect(headerImg).toBeVisible();
  const src = await headerImg.getAttribute('src');
  const res = await page.request.get(src!);
  expect(res.status()).toBe(200);
  expect(['image/webp', 'image/jpeg']).toContain(res.headers()['content-type']);
  expect(res.headers()['content-security-policy']).toContain("default-src 'none'");

  // Korxonadagi ma'lumot: noto'g'ri telefon → xato; to'g'ri → saqlandi
  const org = page.getByTestId('profile-org');
  await org.getByLabel('Lavozim').fill('Bosh menejer');
  await org.getByRole('textbox', { name: 'Telefon' }).fill('abc');
  await org.getByRole('textbox', { name: 'Telefon' }).blur();
  await expect(org.getByText("Telefon raqami noto'g'ri", { exact: false })).toBeVisible();
  await org.getByRole('textbox', { name: 'Telefon' }).fill('+998 90 123 45 67');
  await page.getByTestId('phone-visible').check();
  await org.getByRole('button', { name: 'Saqlash' }).click();
  await expect(org.getByText('Saqlandi')).toBeVisible();
  await page.reload();
  await expect(page.getByTestId('profile-org').getByLabel('Lavozim')).toHaveValue('Bosh menejer');

  // A'zolar ro'yxatida o'z ismini bosish → kartochka (lavozim, telefon, "Profilimni tahrirlash")
  await page.goto('/settings?tab=members');
  await page.getByRole('button', { name: /Profil Egasi/ }).first().click();
  const card = page.getByTestId('person-card');
  await expect(card).toBeVisible();
  await expect(card.getByText('Bosh menejer')).toBeVisible();
  await expect(card.getByRole('link', { name: '+998 90 123 45 67' })).toHaveAttribute('href', 'tel:+998901234567');
  await card.getByRole('button', { name: 'Profilimni tahrirlash' }).click();
  await expect(page).toHaveURL(/\/profile$/);

  // Email almashtirish: noto'g'ri parol → rad; to'g'ri → kutilmoqda; havola tugma bosilgandagina ishlaydi
  const newEmail = uniqueEmail('profile-new');
  const form = page.getByTestId('email-change');
  await form.getByLabel('Yangi email').fill(newEmail);
  await form.getByLabel('Joriy parol').fill('wrong-password-123');
  await form.getByRole('button', { name: 'Tasdiqlash havolasini yuborish' }).click();
  await expect(form.getByRole('alert')).toBeVisible();
  await form.getByLabel('Joriy parol').fill(password);
  await form.getByRole('button', { name: 'Tasdiqlash havolasini yuborish' }).click();
  await expect(page.getByTestId('pending-email')).toContainText(newEmail);

  const token = await mailToken(newEmail);
  await page.goto(`/auth/confirm-email?token=${token}`);
  await expect(page.getByTestId('confirm-email')).toBeVisible(); // avtomatik yuborilmaydi
  await page.getByTestId('confirm-email').click();
  await expect(page.getByText(newEmail, { exact: false })).toBeVisible();
  await expect(page.getByText('qayta kiring', { exact: false })).toBeVisible();

  // Bir martalik: qayta ishlatib bo'lmaydi
  await page.goto(`/auth/confirm-email?token=${token}`);
  await page.getByTestId('confirm-email').click();
  await expect(page.getByRole('alert')).toBeVisible();

  // Hamma qurilmada chiqildi: himoyalangan sahifa kirishga yuboradi; yangi email bilan kiriladi
  await page.goto('/profile');
  await expect(page).toHaveURL(/\/auth\/login/);
  await login(page, newEmail, password);
  await page.goto('/profile');
  await expect(page.getByTestId('current-email')).toHaveText(newEmail);
});
