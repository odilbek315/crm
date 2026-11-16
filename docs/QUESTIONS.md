# Foydalanuvchi hal qilishi kerak bo'lgan savollar (tunda yig'ilgan)

Har bandda: savol, mening hozirgi tanlovim (o'sha bilan davom etaman) va qaytarish oson-qiyinligi.

| # | Savol | Hozirgi tanlov | Eslatma |
|---|---|---|---|
| 1 | Ma'lumotlarga kirish: EF Core yoki to'g'ridan-to'g'ri SQL (Npgsql)? | SQL-first (Npgsql), ingichka yordamchilar. RLS va tezlik uchun eng oddiy va tez. | Keyin EF qo'shish mumkin |
| 2 | Chatda end-to-end shifrlash kerakmi? | Hozircha serverda shifrlangan saqlash (6-bosqichgacha hal qilinadi) | E2E qidiruv va moderatsiyani cheklaydi |
| 3 | To'lov/obuna provayderi (Payme, Click, Stripe…)? | `IBillingProvider` abstraksiyasi, provayder keyin | 7-bosqich |
| 4 | Hosting (o'z serveri/bulut, Docker)? | Docker image tayyorlanadi, joy keyin | 8-bosqich |
| 5 | Eski funksiyalar: workflow qoidalari, AI copilot, process-mining — saqlansinmi? | Hozircha tashlangan (yangi dizaynda qayta quriladi) | |
| 6 | Hamkoringizning Vercel demosi (crm-silk-two.vercel.app) `main` yangilangandan keyin ishlamay qolgan bo'lishi mumkin | Tegilmagan | Siz hal qilasiz |
| 7 | GitHub plugin ulanishi (gh auth login) tuzatilmagan | Tegilmagan | Ixtiyoriy |
| 8 | Email yuborish provayderi (SMTP: Mailgun/SendGrid/o'z serveringiz)? | Dev'da Mailpit, prod'da SMTP sozlamalari muhitdan | |
| 9 | CAPTCHA provayderi (Cloudflare Turnstile / hCaptcha)? | Interfeys tayyor, provayder keyin | Ro'yxatdan o'tish himoyasi |
| 10 | Commitdan keyingi ishlar (Settings UI, Chat, tuzatishlar) hali **commit qilinmagan** (ishchi katalogda). Ularni ham lokal commitlarga bo'lamanmi yoki UAT gacha shunday qoldiramanmi? | Hozircha commit qilmadim | "Bitta commit" qoidasiga mos |
| 11 | Frontenddagi ~19 demo sahifa (Intelligence, War Room, Digital Twin, Marketplace, ... ) hali sidebarda va soxta ma'lumot ko'rsatadi. Yashiraymi / o'chiraymi? | Tegilmagan | Haqiqiy mahsulotda soxta raqamlar chalg'itadi |
| 12 | Chat: fayl/rasm biriktirish (obyekt saqlash: MinIO/S3 kerak) va end-to-end shifrlash kerakmi? | Hozir: matn, serverda shifrlangan saqlash | #2 bilan bog'liq |
| 13 | REST API / integratsiya qatlami (`/integration/v1`, `/platform/v1`, ERP kaliti) | Muhokamani keyinga qoldirgan edingiz; kod yozilmagan | 7-bosqich |
| 14 | OpenAPI hujjatida umumiy resurs endpointlarining so'rov/javob sxemalari yo'q (dinamik qatlam). Qo'lda tavsiflaymanmi yoki TS turlarini qo'lda yuritamanmi? | Qo'lda TS turlari | Integratorlar uchun hujjat kerak bo'ladi |
| 15 | Eski lokal `prisma/dev.db` (SQLite, eski demo ma'lumotlar) diskda qoldi (gitga tushmaydi). O'chiraymi? | Tegilmagan | |
| 16 | Dev serverlar (API :5000, Vite :5173, Docker: PG/Redis/Mailpit) hozir ishlab turibdi | To'xtatmadim | `backend/scripts/dev.sh` bilan qayta ishga tushadi |

