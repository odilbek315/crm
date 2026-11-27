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


## 2026-11-16 kechki qarorlar va yangi ochiq masalalar

**Qaror qilindi:** bir nechta savdo varonkasi (tayyor), yo'qotish sababi majburiy (tayyor), AI majburiy (rejada), interfeys o'zbekcha, backendi yo'q frontend funksiyalar o'chirilmaydi — backendi yoziladi. ERP integratsiyasi ERP savdo qismi tugagach.

**Qaytarilishi kerak (men noto'g'ri o'chirgan):** Workflows, AI Copilot, Process Mining sahifalari (git: `6799706^`), bitim sahifasidagi Faoliyat / Vazifalar / Hujjatlar tablari, bildirishnomalar.

**Backendi nima qilishi kerakligi topilmagan sahifalar** (frontendda soxta ma'lumot; sidebardan yashirilgan, fayl va marshrut saqlangan). Har biri uchun: «nima ko'rsatsin va qaysi ma'lumotdan?» javobi kerak.
| Sahifa | Sahifadagi tavsif | Savol |
|---|---|---|
| Digital Twin | kompaniya bo'limlari/jarayonlari/resurslarining dinamik modeli, simulyatsiya | Qaysi jarayonlar? Haqiqiy ma'lumot manbasi (vazifalar, bitimlar, xodimlar)? |
| Tashkilot salomatligi | unumdorlik, mijoz muvaffaqiyati, xodimlar, samaradorlik bo'yicha ball | Ball formulasi qanday? Qaysi ko'rsatkichlar? |
| Qabul qilish analitikasi | funksiyalardan foydalanish, tashlab ketilgan jarayonlar | Foydalanish hodisalarini yig'ish (telemetriya) kerakmi? Maxfiylik chegarasi? |
| Qaror dvigateli | bashorat, stsenariy rejalash, tavsiyalar | AI bilan bog'liq: qaysi qarorlar? (narx, chegirma, kimga qo'ng'iroq...) |
| Biznes grafigi | korxona aloqalari (yetkazuvchi→mahsulot→mijoz) vizualizatsiyasi | Yetkazuvchi/ERP ma'lumoti kerak — ERP bilan birga hal bo'ladi |
| Mijoz muvaffaqiyati | mijoz sog'liq bali, saqlab qolish | Ball formulasi? (to'lovlar, faollik, shikoyatlar) |
| War Room | rahbar uchun umumiy ko'rinish | Dashboarddan farqi nima? Qaysi ko'rsatkichlar? |
| AI markaz | «simulyatsiya qilingan agentlar» | AI rejasi (quyida) |
| Bilimlar (Knowledge) | ichki hujjatlar, siyosatlar, AI RAG | Hujjat tizimi + AI qidiruv (quyida) |
| Tizim holati / DevOps (Observability) / Xavfsizlik markazi | platforma monitoringi | Bular mijoz korxonaga emas, platforma adminiga tegishli bo'lishi mumkin — `/platform` bilan birga? |
| Marketplace | plaginlar, konnektorlar | Haqiqiy plagin tizimi kerakmi yoki faqat integratsiyalar ro'yxati? |
| Developer SDK | API kalitlar, webhooklar | ERP integratsiya bilan birga (phase 7) |
| App Builder | no-code sahifa/forma/virtual jadval | Juda katta qism: hozirgi mahsulotga kerakmi? |
| BI analitika (Analytics) | ma'lumotlar ombori, maxsus dashboard | Qaysi hisobotlar birinchi navbatda kerak? |
| Hisobotlar (Reports) | tahlil va eksport | Eksport formatlari (Excel/PDF)? |

**Yangi dizayn masalalari:**
1. **Hujjatlar va o'zgarishlar tarixi (versiyalash).** Taklif: (a) har resurs o'zgarishi `audit_log` dan tashqari maydon darajasida `record_changes` (kim, qachon, eski→yangi); (b) hujjat fayllari versiyalanadi (v1, v2…, qaytarish mumkin), fayl saqlash S3/MinIO; (c) «Faoliyat» lentasi bitim/mijoz/lid ichida (qo'ng'iroq, uchrashuv, izoh, vazifa). Savollar: versiya nechtagacha saqlansin? Hujjatga kim kira oladi (bitim ko'lami bo'yicha)? Elektron imzo kerakmi?
2. **AI (majburiy).** Taklif ketma-ketligi: (1) bitim/lid ballari (yutish ehtimoli) — dastlab tushuntiriladigan qoidalar, keyin model; (2) bitim va mijoz bo'yicha AI xulosa va keyingi qadam tavsiyasi; (3) hujjat/bilimlar bo'yicha qidiruv (RAG); (4) chat va izohlarni xulosalash. Savollar: qaysi model/provayder (Claude API)? Mijoz ma'lumoti tashqi API'ga ketishi mumkinmi (maxfiylik, har korxona siyosati bilan o'chirish)? AI narxi tarifga qanday kiradi?
3. **Valyuta.** Hozir interfeysda hamma joyda «$». Har korxonada valyuta (UZS/USD) sozlamasi kerak.
4. **Bildirishnomalar** backendi (jadval + WebSocket orqali real vaqt + email).

## 2026-11-17 qarorlari
- AI: hozircha Gemini bepul API (test davri), sozlamalarda o'chirish mumkin, sukut bo'yicha YOQILGAN. Provayder keyin almashtirilishi mumkin (adapter orqali).
- Hujjat fayllarini saqlash (MinIO/S3) va elektron imzo: hozir shart emas, keyinroq.
- 15 ta backendi noaniq sahifa: oxirida hal qilinadi (hozircha yashirin).
- Qilindi: o'zgarishlar tarixi (DB trigger, `record_changes`), Faoliyat lentasi (`activities`, izoh versiyalari), bitim/mijoz/lid sahifalarida "Faoliyat va tarix".
- Keyin: vazifa/hujjat/hisob-fakturani mijoz va bitimga bog'lash (tab'lar uchun), bildirishnomalar, AI.

## 2026-11-17: Ko'rinish tizimi (theme + til)
- Theme: `data-theme` (light/dark/system), `data-preset` (7 rang), `data-style` (solid/liquid), `data-radius`, `data-scale` — ERP'dagi kabi data-atributlar (`src/lib/theme.tsx`, `src/themes.css`). Yengil rejimda Tailwind oq/qora ranglari almashtiriladi, shuning uchun mavjud sahifalar avtomatik moslashadi. Yangi rang: `PRESETS` + themes.css'ga qoida.
- Tillar: uz (lotin), uz-Cyrl (lotindan avtomatik: `src/lib/translit.ts`, tuzatishlar `uzCyrlOverrides`), ru, en. Yangi matnlar `src/lib/i18n-extra.ts` ga.
- QOLGAN ISH: ko'pchilik sahifalardagi qattiq yozilgan o'zbekcha matnlar (Savdo, Sozlamalar, Mijozlar, ...) hali `t()` kalitlariga ko'chirilmagan; faqat navigatsiya/chrome, faoliyat lentasi, AI paneli, bog'langan ro'yxatlar, Ko'rinish sahifasi to'liq 4 tilda.
- Yengil rejimda ba'zi sahifalarda kontrast qo'lda tekshirilishi kerak (faqat Bitim, Sozlamalar ko'rildi).

## 2026-11-18 — t() ko'chirish va bildirishnomalar
- Barcha ishlaydigan sahifalar `t()` ga ko'chirildi (`src/lib/i18n-pages.ts`: kalit → [uz, ru, en]; Kirill avtomatik). Sana/son formati tilga moslashadi (`src/lib/locale.ts`).
- Soxta narsalar olib tashlandi: Audit/Moliya "eksport muvaffaqiyatli" alerti, Kadrlar'dagi uydirma raqamlar.
- Hisobotlar sahifasi hali namuna ma'lumot (backendga ulanmagan); Dashboard prognoz bloklari bo'sh joy.
- Bildirishnomalar (V0012): vazifa ijrochisi tayinlanganda DB trigger yozadi; RLS faqat egasiga; 30 s polling. Egalikni o'zgartirish (reassign) endpointi hali yo'q — `owner_assigned` trigger tayyor, endpoint qo'shilganda ishlaydi.
- Keyingi: bildirishnoma email/WebSocket push, mention, muddat eslatmasi; rol ruxsat tavsiflarini (backend katalogi) tarjima qilish.

## 2026-11-26: egalikni o'zgartirish va email bildirishnomalar

Qilindi:
- `PUT /{customers|leads|deals}/{id}/owner`; batafsil sahifalarda "Mas'ul" tanlovi; tarixda UUID o'rniga ism.
- Bildirishnomalar email bilan ham ketadi (fon jarayoni, 15 s; `Notifications:PollSeconds`). O'qib bo'lingan va 1 kundan eskilari yuborilmaydi, 3 marta urinadi.

Qabul qilingan standartlar (o'zgartirish mumkin):
- Egalikni faqat jamoa/korxona ko'lamida yozish huquqi borlar o'zgartiradi ("own" ko'lamidagi sotuvchi o'zinikini ham bera olmaydi). Jamoa ko'lamida faqat o'z jamoasi a'zosiga.
- Email korxona bo'yicha standart holatda YOQIQ (Sozlamalar > Korxona). Shaxsiy o'chirish sozlamasi yo'q.
- Xat matni faqat o'zbekcha (foydalanuvchining tili serverda saqlanmaydi).

Phase 8 (UAT/prod muhiti) uchun tekshirish: eski definer funksiyalar (`notify_assignment`, `track_changes` va h.k.) FORCE RLS jadvallarga yozadi; migrator superuser/BYPASSRLS bo'lmasa shunday muhitda sinab ko'rish shart.

## 2026-11-26: haqiqiy hisobotlar

- Hisobotlar sahifasi namuna ma'lumot o'rniga `GET /analytics/reports?year=` dan oladi; oylik savdo rejasi (`PUT /analytics/targets/{yil}/{oy}`, `org.settings`); CSV yuklab olish; "PDF" = brauzer chop etishi.
- Standartlar: reja butun korxona uchun bitta (jamoa/xodim rejasi yo'q); valyuta hozircha `$` (korxona valyutasi sozlamasi hali yo'q); oy chegarasi `Reports:TimeZone` (Asia/Tashkent); CSV ko'pi bilan 1000 qator.
- Brauzerda tekshirildi (uz): mas'ul almashtirish, qo'ng'iroqcha, Mailpit xati, hisobot va reja, sotuvchi ko'lami, AI kalitsiz. CSV yuklab olish va ru/en ko'rinishi tekshirilmagan.

## 2026-11-26: boshqaruv paneli haqiqiy ma'lumotda

- Soxta qiymat va grafiklar (+12, +24.5%, 60%, chiziq/ustunlar) olib tashlanib, `/analytics/dashboard-summary` ga ulandi. Ma'lumot/huquq yo'q bo'lsa "—".
- Ta'riflar: Savdo = shu oyda to'langan fakturalar; Vazifalar = muddati bugun (halqa = bajarilgani); +N = 7 kunda qo'shilgan lid; o'sish = oy boshidan bugungacha, o'tgan oyning shu davriga nisbatan; eng yaxshi xodimlar = yutilgan bitim summasi (butun davr).
- Qolgan: "Daromad/Bitimlar prognozi" bo'limlari hali "tez orada"; BI analitika sahifasida (`AnalyticsPage`) soxta raqamlar bor.

## 2026-11-26: BI analitika haqiqiy ma'lumotda

- `GET /analytics/overview`. Soxta "Event Volume / Storage / Active Dashboards / Correlation Matrix / Sync Status" o'rniga: 30 kundagi o'zgarishlar, jami yozuvlar, faol xodimlar, xodimlar kesimi jadvali, modullar holati. "Create Custom Report" → Hisobotlar sahifasiga o'tish (alohida hisobot konstruktori yo'q — kerak bo'lsa keyin).

## 2026-11-26: prognoz va amal nomlari

- `GET /analytics/forecast`: keyingi 6 oy (ochiq bitim × bosqich ehtimoli, kutilayotgan yopilish oyi bo'yicha; to'lanmagan fakturalar muddati bo'yicha), bosqichma-bosqich kesim; sanasiz/muddati o'tganlar alohida ko'rsatiladi.
- Audit/Faollik/panelda amal kodlari tarjima qilindi, foydalanuvchi ID o'rniga ism. Audit "Tafsilot" ustuni hali xom JSON.

## 2026-11-26: "Tez orada" bo'limlari va korxona valyutasi

- 15 demo bo'lim "Tez orada" sahifasiga yo'naltirildi (menyuda yig'iladigan ro'yxat). Eski sahifa fayllari saqlangan, import qilinmaydi.
- Korxona valyutasi: istalgan ISO 4217 kodi (Sozlamalar > Korxona), standart USD. Summalar konvertatsiya qilinmaydi.
- OCHIQ SAVOL: har bitim/faktura o'z valyutasida bo'lishi (kurs jadvali, hujjatda kurs nusxasi) kerakmi?
- Lidlar ro'yxatidagi "qiymat" ustuni aslida balni `$` bilan ko'rsatayotgan edi — "Bal" qilindi.

## 2026-11-26: UAT tayyorgarligi (boshlandi)

- `deploy/`: Dockerfile'lar (root emas), compose.uat.yml, Caddy TLS, init-env, kunlik zaxira + restore, smoke, k6. `Proxy:TrustedNetwork` — proksi ortida haqiqiy IP.
- HALI TEKSHIRILMAGAN: image'lar qurilmagan va ishga tushirilmagan (faqat sintaksis va `compose config`). ZAP, k6, restore sinovi ham.
- Ochiq: UAT'da ro'yxatdan o'tishni yopish sozlamasi yo'q.

## 2026-11-26: ko'p valyuta (foydalanuvchi javobi: "barcha turdagi valyutalar bilan ishlay olishi kerak")

- Har yozuvda (mijoz qiymati, bitim, mahsulot, faktura, tasdiqlash, reja) o'z ISO 4217 valyutasi; summalar valyuta kasr xonasigacha (KWD 3, JPY 0).
- `exchange_rates`: sanali, qo'lda; jami/hisobotlar asosiy valyutaga o'giriladi. To'langan faktura / yopilgan bitim — o'sha kun kursi, ochiqlari — bugungi. Sanagacha kurs bo'lmasa eng birinchi kiritilgani.
- Kursi yo'q valyuta jamiga qo'shilmaydi va ogohlantirish chiqadi.
- Hujjatda kurs nusxasi SAQLANMAYDI: o'tgan sanadagi kursni tahrirlash eski hisobotlarni o'zgartiradi. OCHIQ: hujjatga kursni muzlatish kerakmi?
- OCHIQ: kursni Markaziy bankdan avtomatik olish (tashqi so'rov) — sozlama sifatida qo'shilsinmi?
- Kripto (4+ harfli kodlar) qo'llanmaydi.
- Topilgan, o'zgartirilmagan: faktura oynasi "QQS (10%)" ko'rsatadi, server esa soliq qo'shmaydi.

## 2026-11-26: UAT shu kompyuterda tekshirildi

- Image'lar qurildi, stack ishga tushdi, smoke 11/11, eski versiyadan yangilash (V0015) va zaxiradan tiklash sinovdan o'tdi.
- Tuzatildi: SELinux sababli zaxira ishlamayotgan edi; zaxira fayllari endi root egaligida emas.
- HALI QILINMAGAN: ZAP, k6 (alohida yuklab olish kerak), haqiqiy SMTP, Gemini.

## 2026-11-26: QQS, kurs muzlatish, Markaziy bank, tarmoqqa ochish (foydalanuvchi javoblari)

- QQS sozlamasi: standart o'chiq, stavka 12%; "narx ichida" yoki "narx ustiga"; har fakturada rejim/stavka/summa nusxasi; fakturada alohida o'chirish mumkin. `amount` = to'lanadigan jami, hisobotlar shu summani oladi (QQSsiz daromad ajratilmaydi).
- O'tgan kun kursi o'zgartirilmaydi/o'chirilmaydi; to'langan faktura va yopilgan bitimda kurs saqlanadi. O'tgan kunda xato kiritilgan kursni interfeysdan tuzatib bo'lmaydi.
- Markaziy bank (cbu.uz) kursi: sozlama, standart o'chiq.
- UAT ofis tarmog'iga ochildi. Ro'yxatdan o'tishni yopish sozlamasi hali yo'q (tasdiqlash xati faqat serverdagi sinov pochtasiga boradi).
- Foydalanuvchi so'rovi bilan UAT Tailscale'ga ham ochildi (ikkinchi manzil). Tailscale ruxsat qoidalari o'zgartirilmagan, hech kim taklif qilinmagan.

## 2026-11-28: UAT topilmalari va yetishmayotgan formalar

Qilindi: UAT hisobotidagi xatolar; mahsulot, lid (mijozga aylantirish bilan), bitim, vazifa ijrochisi, tasdiqlash so'rovi, xodim formalari; Moliya/Audit CSV; chiqarilgan a'zo xabari. UAT serveri yangilandi (oldin zaxira: `deploy/backups/crm-pre-upgrade-*.dump`).

Tanlovlar (kerak bo'lsa o'zgartiriladi):
- Lid aylantirilganda mijoz (va nom kiritilsa bitim) yaratiladi; egasi liddagidek. Shu email bilan mijoz bo'lsa rad etiladi (mavjud mijozga bog'lanmaydi).
- Xodim (HR) yozuvi tizim a'zosidan alohida.

Hali yo'q: hujjat faylini yuklash va e-imzo (keyinga qoldirilgan), ro'yxatdan o'tishni yopish sozlamasi, haqiqiy SMTP, Gemini kaliti, ZAP/k6, qayta yuklashda Tailscale portini band qilish (sysctl).
