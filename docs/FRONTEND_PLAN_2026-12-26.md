# Frontend ishlari rejasi — 2026-12-26

Manba: `docs/FRONTEND_AUDIT_2026-12-26.md` (raqamlar shu ro'yxatdan). Qaror: bir foydalanuvchi ochadigan korxonalar
soni — standart 3 ta, platforma sozlamasida o'zgartiriladi; yangi korxona bepul tarifdan boshlaydi.

Ish tartibi: alohida shox `feat/frontend-polish` (`main` = 4b0ac58 dan) → har bosqich alohida commit → oxirida UAT
(foydalanuvchi) → `main` va prod faqat foydalanuvchi ruxsati bilan.

## F1. Yorug' mavzuni tuzatish (1, 2, 3, A7) — eng muhim
- `src/index.css` `@theme` ranglari CSS o'zgaruvchilarga bog'lanadi; `themes.css` yorug' rejimda ularni almashtiradi.
- Qotirilgan qora fonlar (`bg-[#0a0a0a]` va h.k., 23 fayl) umumiy yuza ranglariga o'tkaziladi (modal, AI panel, menyular).
- Yorug' fonda o'qilmaydigan och ranglar (`yellow-200`, `purple-300` …) uchun yorug' rejim qiymatlari.
- Tekshiruv: avtomatik audit skripti qayta yuriladi, past kontrastli joylar soni nolga yaqinlashishi kerak.

## F2. Kirish va ro'yxatdan o'tish (A1–A6)
- "Parolni takrorlang" maydoni va parolni ko'rsatish tugmasi: ro'yxatdan o'tish, taklifni qabul qilish, yangi parol,
  Sozlamalar → Xavfsizlik (parol almashtirish).
- Brauzer xabarlari o'rniga o'zimizning o'zbekcha/ru/en tekshiruv xabarlari; server xatolari (429 va h.k.) tarjima qilinadi.
- Namuna matnlar o'zbekcha ("Ism Familiya", "ism@kompaniya.uz"); "Moliya va Invoicing" → "Moliya va hisob-fakturalar".
- Taklif sahifasi: qaysi korxona taklif qilgani va email (yashirilgan holda) ko'rsatiladi — token bo'yicha xavfsiz ko'rish endpointi.
- Dastur nomi bir xil qilinadi (A5) — qaysi nom: foydalanuvchidan so'raladi.

## F3. O'z korxonasini ochish (B1)
- Backend: `POST /api/v1/orgs` — tizimga kirgan foydalanuvchi yangi korxona ochadi, egasi (Owner) bo'ladi, bepul tarif,
  audit yozuvi; cheklov `Orgs:MaxPerUser` (standart 3); ro'yxatdan o'tish "yopiq" rejimda bloklanadi.
- Frontend: foydalanuvchi menyusida korxonalar ro'yxati + "Yangi korxona yaratish" oynasi; a'zoligi yo'q sahifasida ham shu tugma.
- Testlar: cheklov, egalik, korxonalar orasida ma'lumot ajratilganligi (RLS), almashish, E2E oqim.

## F4. Mazmun (4, 5, 12, 13)
- Faollik va Audit jurnalida tafsilot odam o'qiydigan matnga aylanadi ("Maydonlar: sarlavha, muhimlik, muddat").
- Bosh sahifadagi "AI yordamchi · NAMUNA" kartasi haqiqiy AI chatni ochadigan kartaga almashtiriladi.
- AI imkoniyatlari nomlari va standart bosqich nomlari tarjima qilinadi; "Lead" → "Lid".

## F5. Telefon (6–10)
- Valyuta ogohlantirishi: yopish tugmasi (eslab qoladi), faqat pul ko'rsatiladigan sahifalarda.
- Bosqichlar chizig'i: telefonda faqat joriy bosqich nomi yoki gorizontal aylantirish.
- Sozlamalar menyusi telefonda ochiladigan ro'yxat.
- Mijoz/bitim sarlavhasi ixcham (ID nusxalash tugmasi ortida), tablar gorizontal aylanadi.
- Bildirishnomalar oynasi to'q fonli.

## F6. Uslub va kichik ishlar (11, 14–17)
- "Liquid" uslubda tugmalar va bo'sh ustunlar uchun to'qroq fon; ikkinchi darajali matn kontrasti 4.5:1 ga.
- 10px shriftlar 11–12px ga; sana tanlagich dd.mm.yyyy; "改善" bezagi — foydalanuvchi qaroriga ko'ra.

## F7. Tekshiruv va chiqarish
- tsc, vitest, build; backend o'zgarsa to'liq CI; E2E; audit skripti barcha 7 variantda.
- `docs/UAT_SSENARIY.md` ga yangi bo'limlar → foydalanuvchi UAT → ruxsat bilan `main` va prod.

Taxminiy hajm: F1 — yarim kun, F2 — yarim kun, F3 — 1 kun, F4–F6 — 1 kun, F7 — yarim kun.
