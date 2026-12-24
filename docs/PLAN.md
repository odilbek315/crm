# CRM backend (.NET 10) — implementatsiya rejasi

## Holat (2026-12-23)
| Bosqich | Holat |
|---|---|
| 1 Poydevor | ✅ tayyor |
| 2 Identifikatsiya | ✅ tayyor (CAPTCHA provayderi savol sifatida ochiq) |
| 3 Ruxsat va audit | ✅ tayyor |
| 4 Asosiy domen | ✅ tayyor (hujjat fayl yuklash va hisob-faktura→ombor yozuvi keyinga) |
| 5 Frontend ulash | ✅ tayyor, eski server olib tashlangan; bitta commit `6799706` |
| Settings UI (xavfsizlik, a'zolar, rollar, jamoalar, korxona) | ✅ commitdan keyin, lokal |
| 6 Chat | ✅ backend + interfeys (Telegram uslubi); fayl biriktirish va E2E ochiq |
| 7 Integratsiya API / platforma / obuna | ✅ CRM tomoni tayyor (API kalit, kontragent + sotuv hujjatlari, webhook, platforma admini, tarif/to'lov); ERP tomoni ulanishi keyinga (ERP savdo qismi tugagach) |
| 8 Xavfsizlik testi, yuklama, ishga tushirish | ⏳ UAT ishlayapti; zaxira/tiklash mashqi, prod compose, CI tayyor; k6/ZAP o'tkazilmagan, tashqi pen-test yo'q |

Eslatma: Access moduli poydevor moduli sifatida boshqa modullar (Business, Chat) tomonidan `RequirePermission` uchun ishlatiladi; Identity va Access o'zaro bog'lanmaydi (arxitektura testi bilan majburlanadi).

Manba: `docs/ARCHITECTURE.md`. Reja `ecc:planner` yordamida tuzilgan va tahrirlangan.

## 0. Ish qoidalari
- Hamma ish lokal `feat/dotnet-backend` shoxida. UAT o'tib, foydalanuvchi tasdiqlamaguncha `main` ga push/merge YO'Q.
- Oraliq commit yo'q. **Bitta commit** backend almashinuvi tugaganda (1–4-bosqich + 5-bosqichning almashtiruvchi minimumi: frontend yangi API'da, eski server olib tashlangan). Keyin lokal davom etiladi.
- Toolchain: `~/.local/bench-tools/dotnet/dotnet` (PATHda yo'q; `backend/scripts/dotnet.sh` orqali). Docker: PostgreSQL 16, Redis 7, Mailpit (MinIO qo'shilmagan — fayl saqlash hali yo'q).
- Eski server (`server.ts`, `src/server`, `prisma`) almashinuv commitigacha parallel qoladi.

## 1. Repo tuzilishi (`backend/`)
```
backend/
  Crm.sln  global.json  Directory.Build.props  Directory.Packages.props  .editorconfig
  docker-compose.dev.yml  scripts/ (dotnet.sh, db-reset.sh, gen-client.sh, test.sh, ci.sh)
  contracts/ openapi.v1.yaml  integration.v1.yaml  platform.v1.yaml
  db/migrations/ V0001__*.sql  (DbUp, SQL-first, faqat oldinga)
  src/ Crm.Api  Crm.SharedKernel  Crm.Infrastructure  Modules/Crm.Modules.{Identity,Organizations,Access,Customers,Leads,Deals,Tasks,Finance,Hr,Documents,Approvals,Analytics,Chat,Integration,Platform,Billing}
  tests/ Crm.UnitTests  Crm.IntegrationTests  Crm.SecurityTests  Crm.ArchitectureTests  load/
```
Modullar faqat `Contracts` orqali muloqot qiladi (NetArchTest bilan majburlanadi). Persistence: EF Core + `NpgsqlDataSource`, og'ir so'rovlar Dapper (taklif).

## 2. Ma'lumot modeli
Umumiy: `id uuid v7`, `created_at/updated_at`, tenant jadvalda `org_id`, `deleted_at`, `row_version`. Pul: `numeric(18,2)`.
- **Global:** users, organizations, sessions, email_tokens, permissions (katalog), platform_admins, api_clients.
- **Tenant (RLS):** memberships (partial unique: `org_id where is_owner` → bitta Owner), roles, role_permissions(scope own|team|org), teams (ltree daraxti), invites, audit_log (faqat INSERT, hash zanjiri), domen jadvallari (customers, leads, deals, deal_stage_history, tasks, products, invoices, invoice_items, employees, documents, approvals — hammasida `owner_user_id`, `team_id`), outbox, chat_*.

## 3. RLS
- Rollar: `crm_migrator` (egasi), `crm_app` (NOBYPASSRLS), `crm_platform`.
- Har tenant jadval: ENABLE + FORCE RLS; `USING/WITH CHECK (org_id = app_org_id())`; `app_org_id()` o'rnatilmagan bo'lsa NULL (0 qator).
- Har so'rov tranzaksiyasida `set_config('app.org_id', …, true)`.
- Global oqimlar (login, invite, "barcha korxonalar") `SECURITY DEFINER` funksiyalar orqali.
- Ko'lam (own/team/org) ilovadagi markaziy `ScopeFilter`da.
- CI testi: `org_id` li barcha jadvalda FORCE RLS borligini tekshiradi.

## 4. Test va CI
- Unit (xUnit), Integration (Testcontainers PG/Redis, Respawn), Security (cross-tenant IDOR avtomatik, RLS chetlab o'tish, enumeration, brute-force, JWT, CSRF, 37 bench tekshiruvi), Contract (OpenAPI diff + Spectral), Architecture (NetArchTest). Domen/ruxsat qamrovi ≥ 80%.
- CI (`scripts/ci.sh`, GitHub Actions fayli lokal): build `-warnaserror`, format, test, contract, vulnerable packages, gitleaks, CodeQL, Trivy, migratsiya + RLS qamrov testi.

## Bosqich 1 — Poydevor
- [x] `global.json`, solution (`Crm.slnx`), loyihalar, nullable + warnings-as-errors (`ci.sh`: `build -warnaserror`); markaziy paketlar (Directory.Packages.props) qilinmagan
- [x] `docker-compose.dev.yml` (postgres:16 :5440, redis :6390, mailpit); MinIO yo'q
- [x] DbUp migrator (har skript o'z tranzaksiyasida); V0001 kengaytmalar (citext, ltree, pgcrypto); V0002 rollar/GRANT, `app_org_id()`, `tenant_ping` sinov jadvali
- [x] `NpgsqlDataSource`, `ITenantContext`, `OrgScopedConnection`
- [x] Middleware: ProblemDetails, noma'lum JSON maydon → 400, body limit, timeout, xavfsizlik sarlavhalari, CORS allowlist, `/health/live|ready`
- [x] Serilog (JSON, tana/sarlavha/token loglanmaydi); sirlar faqat env, kalitsiz ishga tushmaydi. OpenTelemetry **qilinmagan**; xato kuzatuvi ixtiyoriy (Sentry/GlitchTip, `Sentry__Dsn`)
- [x] OpenAPI (`contracts/openapi.v1.json`), test loyihalari, RLS testlari, CI skripti + GitHub Actions; Spectral **qilinmagan**
- **Qabul:** `ci.sh` toza klonda yashil; `app.org_id`siz 0 qator; org A org B'ni ko'rmaydi/yozolmaydi; `crm_app` RLS'ni o'chira olmaydi; noma'lum maydon 400; 1 MB+ body 413.

## Bosqich 2 — Identifikatsiya
- [x] users, organizations, memberships, sessions, email_tokens, invites migratsiyalari
- [x] Ro'yxatdan o'tish (tezlik cheklovi, email tasdiqlash), yaratuvchi = Owner; CAPTCHA va ro'yxatdan o'tishni yopish sozlamasi **yo'q**
- [x] Argon2id, vaqtdan mustaqil javob
- [x] Login: access 5–10 daq (ruxsat tokenda YO'Q) + aylanuvchi refresh (HttpOnly cookie + CSRF), qayta ishlatilsa butun family bekor
- [x] Korxona almashtirish (`switch-org`, a'zolik tekshiriladi), `me/organizations`
- [x] Parol tiklash, sessiyalar ro'yxati/bekor qilish, bloklash (bekor qilish bazada; Redis qora ro'yxat ishlatilmagan)
- [x] TOTP + tiklash kodlari; org siyosati `mfa_required` faqat shu orgga kirishda
- [x] Taklif (bir martalik token, muddat, rol/jamoa oldindan)
- **Qabul:** to'liq oqim testi; enumeration, brute-force, refresh reuse, boshqa orgga switch 403, alg=none 401, CSRF'siz 403; Owner yagonaligi DB'da.

## Bosqich 3 — Ruxsat va audit
- [x] Permission katalogi + 6 tizim roli; maxsus rollar (tarif ilgagi)
- [x] Teams daraxti (ltree), `team_scope_includes_children`
- [x] Ruxsat tekshiruvi (`AccessService`): xotira keshi + qisqa TTL, o'zgarishda bekor qilinadi. Redis pub/sub bilan ko'p nusxali bekor qilish **keyinga**
- [x] `ScopeFilter` + `RequirePermission`
- [x] Qoidalar: Admin Ownerga tegolmaydi; o'zidan yuqori bera olmaydi; Ownerlikni faqat Owner topshiradi
- [x] Audit (hash zanjiri, UPDATE/DELETE taqiq)
- **Qabul:** ruxsat matritsasi jadval testi; privilege escalation 403; rol olingach keyingi so'rov darhol 403; audit buzilishi aniqlanadi.

## Bosqich 4 — Asosiy domen
- [x] customers, leads, deals(+history), tasks, products, invoices(+items, pay), employees, documents, approvals — `/api/v1`; hujjat **fayl yuklash (S3/MinIO) yo'q**
- [x] Keyset pagination (cursor), qidiruv, `row_version` (409)
- [x] Analytics dashboard-summary (SQL agregat); workflow qoidalari, AI copilot, process-mining keyinga
- [x] "Mening vazifalarim (barcha korxonalar)": har a'zolik alohida tranzaksiya, xotirada birlashtirish, org sozlamasi bilan o'chiriladi
- [x] Har yozish: audit (outbox jadvali **yo'q**; webhooklar to'g'ridan-to'g'ri navbat bilan)
- **Qabul:** har endpointga avtomatik IDOR va ko'lam testi; cross-org aralashmaydi; pul testlari.

## Bosqich 5 — Frontend
- [x] `src/lib/api.ts` almashtirildi (cookie+CSRF, 401→refresh); `localStorage`da token yo'q. OpenAPI'dan TS klient generatsiyasi (`gen-client.sh`) **qilinmagan** — klient qo'lda
- [x] Login/Register/Forgot/Verify/TOTP/Taklif sahifalari; korxona almashtirgich; 17 API sahifasi; Settings (a'zolar, rollar, jamoalar, sessiyalar)
- [x] 19 demo sahifa marshrutdan chiqariladi (fayllar qoladi)
- [x] Eski `server.ts`, `src/server`, `prisma`, express/prisma/bcrypt/jwt paketlari olib tashlanadi
- [x] **BITTA COMMIT** — "feat: .NET backend almashinuvi" (`6799706`)
- **Qabul:** `tsc --noEmit` yashil; Playwright E2E (register → CRUD → org almashtirish → logout); eski server repoda yo'q.

## Bosqich 6 — Chat
- [x] Oddiy WebSocket (`/api/v1/chat/ws`) + Redis pub/sub (SignalR ishlatilmadi); server tomonda shifrlash (`DATA_KEY`). E2E shifrlash ochiq qaror
- [x] 1:1 + guruh, o'qildi/yozmoqda; WS: Origin allowlist, auth ticket, hajm/tezlik cheklovi, org almashganda qayta auth. **Fayl biriktirish yo'q**
- [x] Telegram uslubidagi UI
- **Qabul:** begona suhbatga kirish yo'q; flood throttle; 5k ulanishda p95 < 150 ms.

## Bosqich 7 — Integratsiya, platforma, obuna
- [x] Integratsiya API: API kalit (hash, scope, aylantirish), kontragent + sotuv hujjatlari, HMAC webhook. ERP tomoni ulanmagan (keyinga)
- [x] Platforma admini (majburiy MFA, `PLATFORM_ADMIN_EMAILS`); alohida `crm_platform` DB roli **yo'q**
- [x] Tariflar, obuna to'lovi (Payme/Click), tarif tushganda cheklovlar
- **Qabul:** scope'siz kalit 403; kalit faqat o'z orgini ko'radi; webhook imzosi tekshiriladi.

## Bosqich 8 — Xavfsizlik, yuklama, ishga tushirish
- [ ] ASVS L2, ZAP, tashqi pen-test; k6 (o'qish p95 < 50 ms, yozish < 100 ms) — skript bor (`deploy/k6`), o'tkazilmagan
- [x] Docker image (non-root, versiyalar qotirilgan), kunlik zaxira (shifrlash/boshqa joyga nusxa ixtiyoriy) + tiklash mashqi (`deploy/restore-drill.sh`), prod compose + deploy/rollback (`deploy/compose.prod.yml`, `deploy-prod.sh`). Monitoring: healthcheck'lar bor; uptime tekshiruvi va xato kuzatuvi hisob ochilgach
- [x] UAT muhiti → foydalanuvchi UAT → tasdiqdan keyingina push (shoxga; `main` ga hali yo'q)
- **Qabul:** High/Critical topilma yo'q; yuklama maqsadlari bajarilgan; UAT tasdiqlangan.

## Keyingi reja (2026-12-18, foydalanuvchi javoblari asosida)

Bajarildi (lokal): 0–9-bosqichlar, xizmat turi (V0026), real vaqt qo'ng'iroq oynasi, tarif tushganda webhooklar to'xtashi,
Payme/Click IP ro'yxati (V0027). GitHub'da: faqat UAT'dan o'tgan `e02a132` (`origin/feat/dotnet-backend`).

**A. Hozir o'zimiz qila olamiz**
1. ✅ 3CX ulagichi (CRM shabloni: kontakt qidirish + qo'ng'iroq jurnali; haqiqiy 3CX'da sinov kerak). Keyin Asterisk (AMI/ARI) va OnlinePBX; umumiy webhook qoladi.
2. E-IMZO bilan brauzerda imzolash tayyorgarligi (Didox/Faktura.uz API ruxsati kelguncha — imzolash oqimi va sinov).
3. ✅ UAT ssenariysi to'ldirildi (`docs/UAT_SSENARIY.md`, O–W bo'limlari).
4. Ro'yxatdan o'tishni yopish sozlamasi, yuklama (k6) va xavfsizlik (ZAP) sinovi.
5. Tarif taklifi: raqobatchilar narxlarini o'rganib, tuzilma va narx varianti (qaror — dastur tugagach).

6. **AI agentlar (sotiladigan mahsulot)** — matnli agent → ovoz sinovi → telefon → agent studiyasi va shablonlar.
   Batafsil: `docs/AI_AGENTS.md`.
7. *Uzoq muddatli g'oya:* shaxsiy ovozli yordamchi "Jarvis" (kompyuter, telefon, kamera) — AI agentlardan keyin
   (`docs/AI_AGENTS.md` oxirida).

**B. Birga qilamiz**
- Telegram bot yaratish (BotFather), Eskiz hisobi, AI kalitini tanlash (narx/sifat taqqoslash).

**C. Tashqi javob kutilmoqda**
- Platforma admini uchun yangi email (eslatib turiladi) · domen (sotuvdan oldin) · Payme/Click/Uzum/Paynet shartnomalari ·
  Didox API ruxsati · Meta ilovasi (direktor orqali).

**D. UAT** — foydalanuvchi "UAT qilamiz" deganda: UAT bazasi zaxirasi → yangi image → migratsiyalar V0017–V0027 → smoke →
yangi ssenariy bo'limlari. O'tgan qism GitHub'dagi shoxga push qilinadi (main emas).

## Ochiq qarorlar
- [ ] Token saqlash: cookie + CSRF double-submit (taklif)
- [ ] ORM: EF Core + Dapper (taklif)
- [ ] Chat E2E, to'lov provayderi, hosting
- [ ] Tashlanadigan: workflows, AI copilot, process-mining — keyinga yoki butunlay
