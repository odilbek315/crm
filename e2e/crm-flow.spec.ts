import { expect, test } from '@playwright/test';
import { selectByText, pickRemote, STATE, uniqueEmail } from './helpers';

test.use({ storageState: STATE });

test('mijoz: yaratish, takroriy email xatosi oynada, nom orqali kartochkaga o\'tish', async ({ page }) => {
  const name = `E2E Mijoz ${Date.now()}`;
  const email = uniqueEmail('mijoz');
  await page.goto('/customers');
  await page.getByRole('button', { name: 'Yangi mijoz' }).click();
  const dlg = page.getByRole('dialog', { name: 'Yangi mijoz' });
  await dlg.getByLabel('Ism').fill(name);
  await dlg.getByLabel('Email').fill(email);
  await dlg.getByLabel('Kompaniya').fill('E2E MChJ');
  await dlg.getByRole('button', { name: 'Mijozni saqlash' }).click();
  await expect(dlg).toBeHidden();
  await expect(page.getByRole('link', { name })).toBeVisible();

  // takroriy email: xato oyna ichida, oyna yopilmaydi
  await page.getByRole('button', { name: 'Yangi mijoz' }).click();
  await dlg.getByLabel('Ism').fill(name + ' 2');
  await dlg.getByLabel('Email').fill(email);
  await dlg.getByRole('button', { name: 'Mijozni saqlash' }).click();
  await expect(dlg.getByRole('alert')).toContainText('allaqachon mavjud');
  await dlg.getByRole('button', { name: 'Bekor qilish' }).click();

  await page.getByRole('link', { name }).click();
  await expect(page).toHaveURL(/\/customers\/[0-9a-f-]{36}$/);
  await expect(page.getByRole('heading', { name })).toBeVisible();

  // kartochkadan tahrirlash: nom va kompaniya saqlanadi, tarixda eski → yangi
  await page.getByTestId('customer-edit').click();
  const ed = page.getByRole('dialog', { name: 'Mijozni tahrirlash' });
  await ed.getByLabel('Ism').fill(name + ' (yangi)');
  await ed.getByLabel('Kompaniya').fill('E2E Yangi MChJ');
  await ed.getByRole('button', { name: 'Saqlash' }).click();
  await expect(ed).toBeHidden();
  await expect(page.getByRole('heading', { name: name + ' (yangi)' })).toBeVisible();
  await expect(page.getByText('E2E Yangi MChJ').first()).toBeVisible();
});

test('lid: yaratish va bitim bilan mijozga aylantirish', async ({ page }) => {
  const name = `E2E Lid ${Date.now()}`;
  await page.goto('/leads');
  await page.getByRole('button', { name: "Lid qo'shish" }).click();
  const dlg = page.getByRole('dialog', { name: "Lid qo'shish" });
  await dlg.getByLabel("To'liq ism").fill(name);
  await dlg.getByLabel('Email').fill(uniqueEmail('lid'));
  await dlg.getByLabel('Kompaniya nomi').fill('Lid MChJ');
  await dlg.getByLabel('Manba').selectOption({ label: 'Telegram' }); // manba endi kanallar ro'yxatidan
  await dlg.getByRole('button', { name: 'Saqlash' }).click();
  await expect(dlg).toBeHidden();

  await page.getByRole('link', { name: new RegExp(name) }).first().click();
  await expect(page).toHaveURL(/\/leads\/[0-9a-f-]{36}$/);
  await page.getByRole('button', { name: 'Mijozga aylantirish' }).click();
  const conv = page.getByRole('dialog', { name: 'Mijozga aylantirish' });
  await conv.getByLabel(/Bitim nomi/).fill(`${name} bitimi`);
  await conv.getByLabel('Summa').fill('1500000');
  await conv.getByRole('button', { name: 'Mijozga aylantirish' }).click();
  await expect(page).toHaveURL(/\/deals\/[0-9a-f-]{36}$/);
  await expect(page.getByText(`${name} bitimi`).first()).toBeVisible();
});

test('ombor va moliya: mahsulot, faktura chiqarish va to\'lash', async ({ page }) => {
  const stamp = Date.now();
  const product = `E2E Mahsulot ${stamp}`;
  const customer = `E2E Xaridor ${stamp}`;

  await page.goto('/customers');
  await page.getByRole('button', { name: 'Yangi mijoz' }).click();
  const cd = page.getByRole('dialog', { name: 'Yangi mijoz' });
  await cd.getByLabel('Ism').fill(customer);
  await cd.getByLabel('Email').fill(uniqueEmail('xaridor'));
  await cd.getByRole('button', { name: 'Mijozni saqlash' }).click();
  await expect(cd).toBeHidden();

  await page.goto('/warehouse');
  await page.getByRole('button', { name: "Mahsulot qo'shish" }).click();
  const pd = page.getByRole('dialog', { name: "Mahsulot qo'shish" });
  await pd.getByLabel('Mahsulot nomi').fill(product);
  await pd.getByLabel('SKU').fill(`SKU-${stamp}`);
  await pd.getByLabel('Toifa').fill('Sinov');
  await pd.getByLabel('Birlik narxi').fill('100000');
  await pd.getByLabel('Qoldiq').fill('10');
  await pd.getByRole('button', { name: 'Saqlash' }).click();
  await expect(pd).toBeHidden();
  await expect(page.getByText(product)).toBeVisible();

  await page.goto('/finance');
  await page.getByRole('button', { name: 'Faktura chiqarish' }).click();
  const inv = page.getByRole('dialog', { name: 'Yangi hisob-faktura yaratish' });
  await pickRemote(inv.getByLabel('Mijoz'), customer);
  await inv.getByLabel("To'lov muddati").fill('31.01.2030');
  await selectByText(inv.getByLabel('Mahsulotni tanlang... 1'), product);
  await inv.getByLabel('Soni 1').fill('2');
  await inv.getByRole('button', { name: 'Faktura chiqarish' }).click();
  await expect(inv).toBeHidden();

  // Ombor (yangi korxona: qoldiq CRM'da, faktura chiqarilganda kamayadi): 10 → 8
  await page.goto('/warehouse');
  await expect(page.getByTestId('stock-mode')).toContainText('faktura chiqarilganda');
  const prow = page.getByRole('row').filter({ hasText: product });
  await expect(prow.getByText('8', { exact: true })).toBeVisible();
  await prow.getByRole('button', { name: `Qoldiq harakati: ${product}` }).click();
  const mv = page.getByRole('dialog', { name: `Qoldiq harakati: ${product}` });
  await expect(mv.getByText('Faktura (chiqim)')).toBeVisible();
  await expect(mv.getByText("Boshlang'ich qoldiq")).toBeVisible();
  await mv.getByRole('button', { name: 'Yopish' }).click();

  // Qoldiqdan ko'p — faktura oynasida aniq xato, faktura yaratilmaydi
  await page.goto('/finance');
  await page.getByRole('button', { name: 'Faktura chiqarish' }).click();
  await pickRemote(inv.getByLabel('Mijoz'), customer);
  await inv.getByLabel("To'lov muddati").fill('2030-01-31');
  await selectByText(inv.getByLabel('Mahsulotni tanlang... 1'), product);
  await inv.getByLabel('Soni 1').fill('50');
  await inv.getByRole('button', { name: 'Faktura chiqarish' }).click();
  await expect(inv.getByRole('alert')).toContainText('Omborda yetarli emas');
  await inv.getByRole('button', { name: 'Bekor qilish' }).first().click();

  const row = page.locator('div,tr').filter({ hasText: customer }).filter({ has: page.getByRole('button', { name: "To'landi" }) }).last();
  await expect(row).toBeVisible();
  await row.getByRole('button', { name: "To'landi" }).click();
  await page.getByTestId('confirm-ok').click(); // tasdiq oynasi (window.confirm o'rniga)
  await expect(page.locator('div,tr').filter({ hasText: customer }).getByText("To'langan").first()).toBeVisible();
});
