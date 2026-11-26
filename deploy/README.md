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

## Valyutalar
Asosiy valyuta va kurslar: Sozlamalar → Korxona. Kurslar qo'lda kiritiladi.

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
