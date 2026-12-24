# CRM — UAT / prod o'rnatish

Talab: Linux server, Docker + Compose, 4 GB+ RAM. 80 va 443 portlar ochiq.

## O'rnatish
```bash
cd deploy
./init-env.sh crm.example.uz admin@example.uz   # domen bo'lsa (Let's Encrypt)
./init-env.sh 192.168.1.10                       # IP/lokal tarmoq (o'z sertifikati, brauzer ogohlantiradi)
docker compose -f compose.uat.yml up -d --build                     # haqiqiy SMTP bilan
docker compose -f compose.uat.yml --profile mailpit up -d --build   # sinov pochtasi bilan (http://127.0.0.1:8025)
./smoke.sh https://crm.example.uz
```
Birinchi foydalanuvchi: saytda "Ro'yxatdan o'tish" → emaildagi havola bilan tasdiqlash. Haqiqiy pochta uchun `.env` dagi `SMTP_*` ni to'ldiring.
Eslatma: UAT ochiq internetda bo'lsa ro'yxatdan o'tish hammaga ochiq (hozircha uni yopadigan sozlama yo'q).

## Faqat shu kompyuterda sinash (80/443 siz)
`./init-env.sh localhost` dan keyin `.env` da: `PUBLIC_URL=https://localhost:8443`, `HTTP_PORT=127.0.0.1:8080`, `HTTPS_PORT=127.0.0.1:8443`, `MAILPIT_PORT=8026` (dev Mailpit bilan to'qnashmasin). Tarmoqdagi boshqa kompyuterlar kira olmaydi.
To'xtatish: `docker compose -f compose.uat.yml --profile mailpit stop` · qayta yoqish: shu buyruqda `start`.

## Ofis tarmog'ida ochish (boshqa kompyuterlar ham kirsin)
`.env` da (IP — server kompyuteriniki): `SITE_ADDRESS=192.168.0.10`, `PUBLIC_URL=https://192.168.0.10`, `HTTP_PORT=192.168.0.10:80`, `HTTPS_PORT=192.168.0.10:443`, so'ng `docker compose -f compose.uat.yml --profile mailpit up -d`.
- IP o'zgarmasligi kerak: routerda shu kompyuterga doimiy IP biriktiring.
- Sertifikat o'zimizniki: har qurilmada birinchi kirishda ogohlantirish chiqadi.
- Sinov pochtasi faqat server kompyuterida ochiladi (unda parol tiklash havolalari bor — tarmoqqa ochmang). Taklif havolasini hodimga o'zingiz yuboring yoki haqiqiy SMTP ulang.

## Ikkinchi manzil (masalan Tailscale)
`.env` ga: `EXTRA_HOST=server.tailnet.ts.net`, `EXTRA_ORIGIN=https://server.tailnet.ts.net`, `EXTRA_HTTP_PORT=100.x.y.z:80`, `EXTRA_HTTPS_PORT=100.x.y.z:443`, so'ng `up -d --build`. Faqat NOM bilan oching (IP bilan emas).
- Emaildagi havolalar asosiy manzilga (`PUBLIC_URL`) olib boradi.
- Kompyuter yonganda Tailscale yoki tarmoq kech ko'tarilsa `web` ishga tushmasligi mumkin: shu `up -d` ni qayta bajaring.

## Valyutalar va QQS
Sozlamalar → Korxona: asosiy valyuta, QQS (o'chiq / narx ichida / narx ustiga, stavka), kurslar (qo'lda yoki Markaziy bankdan avtomatik). O'tgan kun kursi o'zgartirilmaydi.

## Platforma admini va to'lovlar (ixtiyoriy)
`.env` ga qo'shiladi (bo'sh qolsa — o'chiq):
- `PLATFORM_ADMIN_EMAILS` — platforma admini emaillari (vergul bilan). Kirish uchun shu foydalanuvchida 2FA yoqilgan bo'lishi shart; menyuda "Platforma boshqaruvi" chiqadi.
- `PAYME_MERCHANT_ID`, `PAYME_KEY` (sinov uchun `PAYME_CHECKOUT_BASE=https://test.paycom.uz`) — Payme kabinetida endpoint: `https://<domen>/api/v1/public/payments/payme`, hisob maydoni `invoice_id`.
- `CLICK_SERVICE_ID`, `CLICK_MERCHANT_ID`, `CLICK_SECRET_KEY` — Click kabinetida Prepare: `.../api/v1/public/payments/click/prepare`, Complete: `.../click/complete`.
- `PAYME_ALLOWED_IPS`, `CLICK_ALLOWED_IPS` — provayder so'rovlari keladigan IP/CIDR ro'yxati (vergul bilan), shartnoma vaqtida provayderdan olinadi. Ishga tushirishda **albatta** to'ldiring: berilsa, boshqa manzildan kelgan to'lov so'rovi rad etiladi. Holati platforma sahifasida ("To'lov IP himoyasi") ko'rinadi.
- Tarif narxlari platforma admini sahifasida belgilanadi; narxsiz tarifni onlayn to'lab bo'lmaydi.
- **Production'da IP ro'yxati bo'sh bo'lsa, to'lov callbacklari rad etiladi** (logda aniq xato). Ataylab ochiq qoldirish kerak bo'lsa (tavsiya etilmaydi): `PAYMENTS_ALLOW_ANY_IP=true`.

## Ro'yxatdan o'tish, CAPTCHA va suiiste'moldan himoya (ixtiyoriy)
`.env` ga (bo'sh qolsa — standart qiymat):
- `REGISTRATION_MODE` — `open` (standart, har kim korxona ochadi) | `invite` (faqat taklif orqali; o'zi ro'yxatdan o'tish yopiq) | `closed` (yangi hisob umuman yaratilmaydi, taklifni faqat mavjud foydalanuvchi qabul qiladi). Kirish sahifasidagi "Ro'yxatdan o'tish" havolasi shunga qarab yashiriladi.
- `TURNSTILE_SITE_KEY`, `TURNSTILE_SECRET` — Cloudflare Turnstile kalitlari (dash.cloudflare.com → Turnstile → Add site, domeningizni kiriting). **Ikkalasi berilgandagina** ro'yxatdan o'tish va parol tiklash sahifalarida tekshiruv chiqadi; aks holda o'chiq. `TURNSTILE_WEB_FORMS=true` — mijoz saytlaridagi formalarda ham talab qilinadi (o'sha sayt domeni Turnstile'da ro'yxatda bo'lishi va formaga vidjet qo'shilishi kerak: `cf-turnstile-response` maydoni).
  Yoqishdan oldin `Caddyfile`dagi CSP'ga qo'shing: `script-src 'self' https://challenges.cloudflare.com; frame-src https://challenges.cloudflare.com` (aks holda brauzer vidjetni bloklaydi).
- `SMS_DAILY_LIMIT_PER_ORG` (500), `SMS_DAILY_LIMIT_PER_NUMBER` (3) — avtomatika SMS'ining kunlik chegaralari (SMS-spam/hisobni tugatishdan himoya). Korxona o'z chegarasini Sozlamalar → Korxona'da belgilaydi. Sayt formasi/Telegram/qo'ng'iroqdan kelgan lidlarning erkin matni (ism va h.k.) SMS shabloniga standart bo'yicha **qo'yilmaydi** (`Sms__PublicPlaceholders`: `strip` | `sanitize` | `allow`).

Qo'shimcha (kerak bo'lsa `compose.uat.yml` ning `x-api-env` bo'limiga `Bo'lim__Kalit` ko'rinishida qo'shiladi):
| Kalit | Standart | Ma'nosi |
|---|---|---|
| `Auth__LoginFailuresPerIp` / `Auth__LoginFailuresPerAccount` / `Auth__LoginThrottleMinutes` | 30 / 10 / 15 | Kirishda xato urinishlar chegarasi (IP va hisob bo'yicha, daqiqa oynasi) — 429 |
| `Auth__MaxFailedLogins` / `Auth__LockMinutes` | 5 / 15 | Hisobni vaqtincha bloklash (muddat o'tgach hisoblagich noldan) |
| `Auth__BackgroundMail` | true | Tasdiqlash/tiklash xatlari fonda yuboriladi (javob vaqti email mavjudligini oshkor qilmaydi) |
| `Auth__MailCooldownSeconds` | 60 | Bir emailga bir turdagi autentifikatsiya xati orasidagi eng kam vaqt |
| `Captcha__Register` / `Captcha__ForgotPassword` | true / true | Kalitlar berilganda qaysi sahifalarda talab qilinadi |
| `PublicWebhooks__RateLimitPerMinute` | 300 | Telegram webhooki chegarasi — har bir bot (hook) alohida |
| `PublicForms__RateLimitPerMinute` | 30 | Sayt formalari chegarasi (IP bo'yicha) |
| `ApiKeys__FailedPerMinutePerIp` | 20 | Noto'g'ri API kalit urinishlari (IP bo'yicha) — 429 |
| `Ai__PlatformHourlyLimitPerUser` / `Ai__PlatformHourlyLimitPerOrg` | 30 / 200 | Platforma (umumiy) AI kaliti soatlik kvotasi; o'z kalitini ulagan korxonaga ta'sir qilmaydi |

## Yangilash
`git pull` → `docker compose -f compose.uat.yml up -d --build` (migratsiyalar avtomatik, faqat oldinga). Avval zaxira borligini tekshiring.

## Zaxira va tiklash
- Kunlik zaxira `deploy/backups/` ga (14 kun). **Shu server diski buzilsa yo'qoladi** — nusxasini boshqa joyga ko'chiring.
- `.env` (ayniqsa `DATA_KEY`) ni alohida saqlang: usiz MFA va chat xabarlari tiklanmaydi.
- Tiklash: `./restore.sh backups/crm-....dump --yes` (avval joriy holatdan nusxa oladi).

## Xavfsizlik va yuklama
- Migratsiyalar `postgres` superuser bilan ishlaydi (RLS'li jadvallarga yozadigan funksiyalar shunga tayanadi). Boshqariladigan (managed) bazada superuser bo'lmasa, alohida tekshirish shart.
- ZAP: `docker run --rm --network host ghcr.io/zaproxy/zaproxy:stable zap-baseline.py -t https://host -I`
- Yuklama: `k6/load.js` boshidagi izohga qarang.
