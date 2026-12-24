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

## Hujjat fayllari va ma'lumotlar huquqlari (ixtiyoriy sozlamalar)
`.env` ga qo'shiladi; qo'shilmasa standart qiymat ishlaydi:
- `STORAGE_PROVIDER` — `local` (standart: `files` nomli docker volume, `/var/lib/crm/files`) yoki `s3`.
- `S3_ENDPOINT` (masalan `https://s3.example.uz` yoki `http://minio:9000`), `S3_BUCKET`, `S3_REGION` (standart `us-east-1`), `S3_ACCESS_KEY`, `S3_SECRET_KEY`, `S3_FORCE_PATH_STYLE` (standart `true`) — faqat `s3` uchun; endpoint HTTPS bo'lishi tavsiya etiladi. Bucket ochiq (public) bo'lmasin.
- `STORAGE_MAX_UPLOAD_MB` (standart 25) — bitta fayl chegarasi; `STORAGE_DEFAULT_QUOTA_MB` (standart 1024, `0` — cheksiz) — tarifda `storage_mb` limiti bo'lmasa korxona kvotasi. Tarif limiti platforma sahifasida ("Fayl joyi (MB)").
- Xavfli kengaytmalar ro'yxati kodda standart; o'zgartirish uchun `Storage__BlockedExtensions` / `Storage__ForceDownloadExtensions` (vergul bilan) ni `compose.uat.yml` ga qo'shing.
- `DATA_EXPORT_RETENTION_DAYS` (standart 7) — tayyor eksport arxivi necha kun turadi; `DATA_EXPORT_INCLUDE_CSV` (standart `false`).
- `ORG_DELETION_GRACE_DAYS` (standart 30) — korxonani o'chirish so'rovidan butunlay tozalashgacha; shu muddat ichida Owner bekor qila oladi.
- `AUDIT_RETENTION_OPTIONS` (standart `1,3,5`) — Sozlamalar → Ma'lumotlar'dagi audit saqlash muddati variantlari (yil). Standart — abadiy.
- Zaxira: `local` rejimda fayllar **baza zaxirasiga kirmaydi** — `files` volume'ni (`docker run --rm -v crm-uat_files:/f -v $PWD/backups:/b alpine tar czf /b/files-$(date +%F).tgz -C /f .`) alohida zaxiralang.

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
