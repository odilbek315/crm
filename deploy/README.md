# CRM — UAT / prod o'rnatish

Talab: Linux server, Docker + Compose 2.24+, 6 GB+ RAM (shundan ~1,2–1,6 GB antivirus — ClamAV, pastga qarang). UAT: 80 va 443 portlar ochiq (prod: pastda, mavjud proksi ortida ham bo'ladi).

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
| `Auth__RateLimitPerMinute` | 10 | Kirish/ro'yxatdan o'tish/tiklash/taklif so'rovlari chegarasi (IP bo'yicha, daqiqada) |
| `Auth__RefreshRateLimitPerMinute` | 120 | Sessiya yangilash (`/auth/refresh`) chegarasi — ofis NAT orqasidagi ko'p xodim uchun alohida |
| `ApiKeys__FailedPerMinutePerIp` | 20 | Noto'g'ri API kalit urinishlari (IP bo'yicha) — 429 |
| `Ai__PlatformHourlyLimitPerUser` / `Ai__PlatformHourlyLimitPerOrg` | 30 / 200 | Platforma (umumiy) AI kaliti soatlik kvotasi; o'z kalitini ulagan korxonaga ta'sir qilmaydi |

## Yangilash (UAT)
`git pull` → `docker compose -f compose.uat.yml up -d --build` (migratsiyalar avtomatik, faqat oldinga). Avval zaxira borligini tekshiring
(`docker compose -f compose.uat.yml exec backup bash /usr/local/bin/backup-loop.sh health && echo bor`).

### Mavjud UAT'ni 2026-12-23 versiyasiga o'tkazish (bir marta)
Yangi compose Redis parolini **talab qiladi** — `.env` ga qo'shilmasa `docker compose` darhol xato beradi (hech narsa to'xtatilmaydi).
`.env` ga qo'shing:

| O'zgaruvchi | Majburiy | Ma'nosi |
|---|---|---|
| `REDIS_PASSWORD` | **ha** | Redis paroli (faqat harf/raqam; `head -c 64 /dev/urandom \| base64 \| tr -dc A-Za-z0-9 \| head -c 32`) |
| `BACKUP_HOUR` | yo'q (02:00) | kunlik zaxira vaqti, `TIME_ZONE` bo'yicha (`2`, `02:00`, `03:30`) |
| `BACKUP_ALERT_URL` | yo'q | healthchecks.io uslubidagi ping: muvaffaqiyatda URL, xatoda `URL/fail` |
| `BACKUP_AGE_RECIPIENT` | yo'q | age ochiq kaliti (`age1...`); berilsa zaxiralar `.dump.age` bo'lib shifrlanadi |
| `RCLONE_REMOTE` | yo'q | boshqa joyga nusxa, masalan `s3uz:crm-backups`; ulanish `deploy/backup-offsite.env` da |
| `SENTRY_DSN` | yo'q | xato kuzatuvi (Sentry/GlitchTip); bo'sh — o'chiq |

So'ng: `docker compose -f compose.uat.yml --profile mailpit up -d --build`. Nima o'zgaradi:
- image'lar qotirilgan versiyaga o'tadi (`postgres:16` → `postgres:16.16` — bir xil Debian asosi, ma'lumot o'zgarmaydi);
- Redis parol bilan va diskka (`redisdata` volume) — API ulanish satri avtomatik yangilanadi;
- `backup` endi alohida image (`crm-uat-backup`, `Dockerfile.backup`), ishga tushishi bilan PostgreSQL'ni kutadi va 2026-11-28 dan
  beri zaxira yo'qligi uchun **darhol** bitta zaxira oladi; keyin har kuni `BACKUP_HOUR` da;
- barcha konteyner loglari aylanadi (5 × 10 MB); `web`, `redis`, `backup` da healthcheck bor.
- Tekshirish: `./smoke.sh https://192.168.0.118` (oxirgi qatorda "zaxira: oxirgisi 26 soatdan yangi").

## Production (`compose.prod.yml`)
UAT'dan alohida: project `crm-prod`, alohida volume va tarmoq (`CRM_EDGE_SUBNET`, standart `172.31.78.0/24`), mailpit yo'q,
haqiqiy SMTP majburiy, `ASPNETCORE_ENVIRONMENT=Production`, majburiy sirlar bo'lmasa compose ishga tushmaydi.
Boshqa dasturlar bor serverda: portlar standart holda faqat `127.0.0.1` da (`CRM_BIND`, `CRM_HTTP_PORT`, `CRM_HTTPS_PORT`),
oldidagi nginx/Caddy shu portga yo'naltiradi; serverdagi boshqa konteynerlarga tegilmaydi (faqat `crm-prod` project).

```bash
cd deploy
cp env.prod.example .env.prod && chmod 600 .env.prod   # to'ldiring (sirlar, SMTP, portlar)
./deploy-prod.sh "$(git rev-parse --short=12 HEAD)" --build
```
Mavjud proksi ortida (TLS'ni u tugatadi): `SITE_ADDRESS=http://crm.example.uz`, `CADDY_TRUSTED_PROXIES=<edge gateway>/32`
(odatda `172.31.78.1/32`), proksi `http://127.0.0.1:$CRM_HTTP_PORT` ga `Host` va `X-Forwarded-For` bilan yuboradi. Shunda API
so'rov chegaralari haqiqiy mijoz IP'si bo'yicha ishlaydi (soxta `X-Forwarded-For` faqat ishonchli proksidan qabul qilinadi).
**Muhim:** oldidagi proksi `X-Forwarded-For` ni mijozdan kelgan qiymatga *qo'shmasdan*, **ustidan yozishi** kerak
(nginx: `$remote_addr`, `$proxy_add_x_forwarded_for` EMAS; Caddy: `header_up X-Forwarded-For {remote_host}`). Caddy
`trusted_proxies_strict` bilan sarlavhani o'ngdan chapga o'qiydi, lekin proksi zanjirida faqat bitta ishonchli bo'g'in bor.
nginx namunasi:
```nginx
location / {
    proxy_pass http://127.0.0.1:18080;
    proxy_set_header Host $host;
    proxy_set_header X-Forwarded-For $remote_addr;
    proxy_http_version 1.1;                       # chat WebSocket
    proxy_set_header Upgrade $http_upgrade;
    proxy_set_header Connection "upgrade";
    proxy_next_upstream error timeout;             # web almashinuvidagi ~1 s uzilishni yashiradi
}
```

### Deploy va orqaga qaytish (runbook)
`./deploy-prod.sh <teg> [--build]` quyidagilarni bajaradi (har biri xatoda to'xtaydi):
1. **Image** — git SHA bilan teglanadi (`crm-api:<sha>`, `crm-web:<sha>`, `crm-backup:<sha>`); `--build` shu checkout'dan quradi,
   aks holda image oldindan bo'lishi kerak (CI/registry: `CRM_IMAGE_PREFIX`).
2. **Zaxira** — `backup once` (deploydan oldingi nusxa, odatdagi `BACKUP_HOUR` jadvalidan tashqari).
   Shu yerda `clamav` ham ko'tariladi (sog'lomligi kutilmaydi: imzolar yuklanguncha fayl yuklashlar 503 qaytaradi).
3. **Migratsiya** — bir martalik konteyner `run --rm migrate` (yangi image bilan). Eski API ishlashda davom etadi.
4. **Yangi API** — eskisi yonida ko'tariladi (`--scale api=2`), `/health/ready` sog'lom bo'lgach eskisi to'xtatiladi.
   Yangisi sog'lom bo'lmasa — u o'chiriladi, eskisi qoladi. Sinovda bu bosqichda 0 ta so'rov yo'qoldi.
5. **web + backup** almashtiriladi (web ~1 s qayta yaratiladi; oldidagi proksi retry bilan yashiradi).
6. **Smoke** — `smoke.sh` (frontend, sog'liq, TLS, sarlavhalar, CSRF, root emas, Redis paroli, zaxira holati, antivirus —
   3 daqiqagacha kutadi).
Joriy teg `deploy/.prod-release`, oldingisi `.prod-release.prev` da.

**Orqaga qaytish:** `./deploy-prod.sh "$(cat .prod-release.prev)"` — oldingi image'lar bilan xuddi shu tartib. Migratsiyalar
orqaga qaytarilmaydi: eski kod yangi sxema bilan ishlashi **shart** (quyidagi qoida). Ma'lumot buzilgan bo'lsa —
`restore.sh` (deploydan oldingi zaxira `backups-prod/` da).

### Migratsiya qoidalari (expand/contract)
- Faqat oldinga; qo'llangan migratsiya fayli **o'zgartirilmaydi** (yangi `V00NN__*.sql` qo'shiladi).
- Har skript o'z tranzaksiyasida (`Migrator.cs`: `WithTransactionPerScript`): xato bo'lsa skript to'liq bekor qilinadi va keyingi
  deployda qayta uriniladi. Shuning uchun tranzaksiya ichida ishlamaydigan buyruqlar (`CREATE INDEX CONCURRENTLY`, `VACUUM`,
  `ALTER SYSTEM`, `CREATE DATABASE`) migratsiyada **ishlatilmaydi**; katta jadvalga indeks kerak bo'lsa — alohida qo'lda.
  (2026-12-23 holatida V0001–V0027 hammasi tranzaksiyada xavfsiz; `MigratorTests` buni tekshiradi.)
- **Expand/contract:** ustun/jadvalni o'chirish yoki nomini o'zgartirish unga tayanadigan kod o'zgarishi bilan **bitta relizda
  bo'lmaydi**. Tartib: (1) reliz N — yangi ustun qo'shiladi (nullable yoki default bilan), kod ikkalasini ham tushunadi/yozadi;
  (2) reliz N+1 — kod eski ustunni ishlatmaydi; (3) reliz N+2 — eski ustun o'chiriladi. Shunda har reliz oldingi teg bilan
  orqaga qaytarilishi mumkin va deploy paytida eski + yangi API bir vaqtda ishlay oladi.
- `NOT NULL` qo'shish, tur o'zgartirish — avval ma'lumot to'ldiriladi, keyingi relizda cheklov qo'yiladi.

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

## Yuklanadigan fayllar xavfsizligi (antivirus)
Har yuklangan hujjat saqlashdan **oldin** tekshiriladi: (1) nom — taqiqlangan tur (`.xlsm`, `.docm`, `.iso`, `.vhd`, `.reg`,
`.chm` ...) rad; (2) mazmun — dastur (MZ/ELF/Mach-O/skript/.lnk/MSI), makrosli Office (VBA, XLM, ODF Basic), parolli
arxiv/hujjat, arxiv bombasi, ichida dastur yoki taqiqlangan tur bo'lgan ZIP (bir daraja ichki ZIP ham ochiladi), oldiga boshqa
ma'lumot qo'shilgan ZIP (poliglot) rad; (3) ClamAV (`clamav` konteyneri, faqat ichki tarmoqda, port tashqariga ochilmaydi).
Rad etilsa 422 (o'zbekcha sabab) va auditda `document.upload_rejected`. **Antivirus ishlamasa — 503, fayl qabul qilinmaydi**
(fail-closed); boshqa funksiyalar ishlayveradi.
- `ANTIVIRUS_MODE` (standart `required`) — `off` faqat sinov uchun: unda ClamAV ishlatilmaydi, RAR/7z/gz/xz/bz2/tar/cab
  arxivlar (ichini tekshirib bo'lmaydi) rad etiladi; production'da `off` loglarda Error bo'lib chiqadi.
- `ANTIVIRUS_TIMEOUT_SECONDS` (standart 60) — bitta faylni tekshirish chegarasi.
- `CLAMAV_MEM_LIMIT` (standart `1600m`) — ClamAV imzolar bazasi ~1 GB RAM oladi, baza yangilanishida qisqa vaqt ko'proq.
  1,2 GB dan kam qilmang (OOM bo'lsa yuklashlar 503).
- `CLAMAV_FRESHCLAM_CHECKS` (standart 1) — sutkada necha marta imzolar yangilanadi. ClamAV konteyneriga `database.clamav.net`
  ga chiquvchi internet kerak (alohida `av_egress` tarmog'i); internet yo'q bo'lsa image ichidagi (eskirgan) baza ishlaydi.
- `UploadSafety__ArchiveBlockedExtensions` (vergul bilan) — nom va arxiv ichi uchun taqiqlangan kengaytmalar; standart ro'yxat kodda.
- Sozlama: `clamav/clamd.conf` (StreamMaxLength 30M — `STORAGE_MAX_UPLOAD_MB` dan katta bo'lishi **shart**, aks holda katta
  fayllar 503; ScanArchive yes, MaxRecursion 10, MaxFiles 10000; AlertEncrypted/AlertOLE2Macros yoqilgan — parolli PDF ham rad).
- Birinchi ishga tushish: ClamAV ~1–3 daqiqada tayyor (`docker compose ... ps` → `clamav` `healthy`). Holat: `docker compose ... exec clamav clamdcheck.sh`.
- Lokal ishlab chiqishda antivirus o'chiq (`ANTIVIRUS_MODE=off`); yoqish: `docker compose -f docker-compose.dev.yml --profile av up -d clamav`
  va `ANTIVIRUS_MODE=required ./scripts/dev.sh`.

## Zaxira va tiklash
- Kunlik zaxira `deploy/backups/` ga (prod: `CRM_BACKUP_DIR`, standart `backups-prod/`), `BACKUP_HOUR` da (standart 02:00
  Toshkent), `BACKUP_KEEP_DAYS` (14) kun saqlanadi. PostgreSQL tayyor bo'lmasa kutadi; xatoda **1 soatdan keyin** qayta uriniladi.
  Konteyner qayta ishga tushganda so'nggi 20 soatda zaxira bo'lsa yangisi olinmaydi, bo'lmasa darhol olinadi.
- Holat: `backups/.status/last_success`. Oxirgi muvaffaqiyat 26 soatdan eski bo'lsa `backup` konteyneri **unhealthy** va
  `smoke.sh` XATO beradi. `BACKUP_ALERT_URL` berilsa har natijada ping (healthchecks.io'da "period 1 day, grace 2 hours" qo'ying —
  ping kelmay qolsa ham xabar beradi). URL foydalanuvchi hisob ochgach qo'shiladi.
- **Shifrlash (ixtiyoriy):** `age-keygen -o crm-backup.key` (shaxsiy kompyuterda, serverda EMAS) → chiqqan `age1...` ochiq kalitni
  `BACKUP_AGE_RECIPIENT` ga. Yopiq kalitni parol menejerida/seyfda saqlang: usiz shifrlangan zaxiralar ochilmaydi.
- **Boshqa joyga nusxa (ixtiyoriy):** `RCLONE_REMOTE=s3uz:crm-backups` va `deploy/backup-offsite.env` (git'da yo'q, `chmod 600`):
  `RCLONE_CONFIG_S3UZ_TYPE=s3`, `RCLONE_CONFIG_S3UZ_PROVIDER=Other`, `RCLONE_CONFIG_S3UZ_ENDPOINT=...`,
  `RCLONE_CONFIG_S3UZ_ACCESS_KEY_ID=...`, `RCLONE_CONFIG_S3UZ_SECRET_ACCESS_KEY=...`. Nusxa xatosi zaxirani buzmaydi, lekin ping `fail`.
  Shifrlashni ham yoqing (bulutga ochiq dump chiqmasin). Bucket'da versiyalash/o'chirishdan himoya (object lock) tavsiya etiladi.
- `.env` (ayniqsa `DATA_KEY`) ni alohida saqlang: usiz MFA va chat xabarlari tiklanmaydi.
- **Tiklash:** `./restore.sh backups/crm-....dump --yes` (avval joriy holatdan nusxa oladi). Shifrlangan:
  `BACKUP_AGE_IDENTITY=~/crm-backup.key ./restore.sh backups/crm-....dump.age --yes`. Prod: `CRM_COMPOSE=compose.prod.yml CRM_ENV_FILE=.env.prod`.
- **Oylik tiklash mashqi** (har oy 1-sanasi, natijani yozib qo'ying): `./restore-drill.sh` — eng so'nggi zaxirani tarmoqsiz
  vaqtinchalik konteynerga tiklaydi, jadvallar bo'yicha qatorlar sonini, migratsiyalar sonini va audit zanjirini tekshiradi,
  keyin o'chiradi. Ishlayotgan tizimga tegmaydi. "MASHQ OK" chiqmasa — zaxira yaroqsiz, darhol tekshiring.
- Zaxira tizimining o'z sinovi: `./test-backup.sh` (CI'da ham).
- Hali yo'q: WAL arxivi / PITR (kunlik dump = 24 soatgacha yo'qotish) — sotuvdan oldin qaror.

## Monitoring
- **Uptime:** tashqi xizmat (UptimeRobot, healthchecks.io, Uptime Kuma) `https://<domen>/health/ready` ni 1–5 daqiqada tekshirsin:
  200 + `{"status":"ready"}` = baza va Redis ishlayapti; 503 = ulardan biri yo'q. `/health/live` — faqat jarayon tirikligi.
  Hisob foydalanuvchi tomonidan ochiladi.
- **Xato kuzatuvi (ixtiyoriy):** `.env` / `.env.prod` da `SENTRY_DSN` — Sentry yoki
  o'zimizda GlitchTip. Bo'sh bo'lsa o'chiq. IP, cookie, sarlavhalar, query va so'rov tanasi yuborilmaydi; mijoz xatolari (400/413) yuborilmaydi.
- **Loglar:** `docker compose ... logs api` (JSON). Har konteyner 5 × 10 MB bilan cheklangan. Markaziy log yig'ish — keyinga.
- Konteyner holati: `docker compose ... ps` (hammasi `healthy` bo'lishi kerak).

## Image versiyalari
Hammasi qotirilgan (`postgres:16.16`, `redis:7.4.12`, `caddy:2.11.9-alpine`, `node:24.22.3-alpine`, `dotnet/sdk:10.0.404`,
`dotnet/aspnet:10.0.15`, `mailpit:v1.33.1`, `clamav/clamav:1.4.7`). Yangilash — ataylab: tegni o'zgartirib UAT'da sinash. PostgreSQL Debian
image'ida qoladi (alpine'ga o'tish matn tartibini — collation — o'zgartirib indekslarni buzishi mumkin); major versiya
(17) = alohida dump/restore rejasi.

## Xavfsizlik va yuklama
- **Migratsiyalar `postgres` superuser bilan ishlaydi** (`ConnectionStrings__Migrator`). Sabab: V0001 rol yaratadi va `crm_app`
  parolini o'rnatadi (CREATEROLE), jadvallarda `FORCE ROW LEVEL SECURITY` bor va `SECURITY DEFINER` funksiyalar (login,
  takliflar, email navbati, audit) barcha korxonalar qatorini ko'rishi kerak — buni migrator egasi superuser bo'lgani
  ta'minlaydi (faqat ayrim jadvallarda `owner_all ... to current_user` siyosati bor). Ilova esa `crm_app` (NOSUPERUSER,
  NOBYPASSRLS) bilan ishlaydi. Superuser'siz (managed baza) ishlatish — **keyingi ish**: `crm_owner` roli (LOGIN CREATEROLE
  BYPASSRLS), barcha obyektlar egaligini unga o'tkazish va har definer funksiyani shu rol bilan sinash. Hozircha
  boshqariladigan bazaga ko'chirishdan oldin bu bajarilishi shart.
- ZAP: `docker run --rm --network host ghcr.io/zaproxy/zaproxy:stable zap-baseline.py -t https://host -I`
- Yuklama: `k6/load.js` boshidagi izohga qarang.
