# CRM backend (.NET 10) — implementatsiya rejasi

## Holat (2026-11-16 tun)
| Bosqich | Holat |
|---|---|
| 1 Poydevor | ✅ tayyor |
| 2 Identifikatsiya | ✅ tayyor (CAPTCHA provayderi savol sifatida ochiq) |
| 3 Ruxsat va audit | ✅ tayyor |
| 4 Asosiy domen | ✅ tayyor (hujjat fayl yuklash va hisob-faktura→ombor yozuvi keyinga) |
| 5 Frontend ulash | ✅ tayyor, eski server olib tashlangan; bitta commit `6799706` |
| Settings UI (xavfsizlik, a'zolar, rollar, jamoalar, korxona) | ✅ commitdan keyin, lokal |
| 6 Chat | ✅ backend + interfeys (Telegram uslubi); fayl biriktirish va E2E ochiq |
| 7 Integratsiya API / platforma / obuna | ⏸ ERP savdo qismi tugagach (foydalanuvchi qarori 2026-11-16); platforma admin va tarif alohida |
| 8 Xavfsizlik testi, yuklama, ishga tushirish | ⏳ |

Eslatma: Access moduli poydevor moduli sifatida boshqa modullar (Business, Chat) tomonidan `RequirePermission` uchun ishlatiladi; Identity va Access o'zaro bog'lanmaydi (arxitektura testi bilan majburlanadi).

Manba: `docs/ARCHITECTURE.md`. Reja `ecc:planner` yordamida tuzilgan va tahrirlangan.

## 0. Ish qoidalari
- Hamma ish lokal `feat/dotnet-backend` shoxida. UAT o'tib, foydalanuvchi tasdiqlamaguncha `main` ga push/merge YO'Q.
- Oraliq commit yo'q. **Bitta commit** backend almashinuvi tugaganda (1–4-bosqich + 5-bosqichning almashtiruvchi minimumi: frontend yangi API'da, eski server olib tashlangan). Keyin lokal davom etiladi.
- Toolchain: `~/.local/bench-tools/dotnet/dotnet` (PATHda yo'q; `backend/scripts/dotnet.sh` orqali). Docker: PostgreSQL 16, Redis 7, MinIO, Mailpit.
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
- [ ] `global.json`, solution, loyihalar, markaziy paketlar, nullable + warnings-as-errors
- [ ] `docker-compose.dev.yml` (postgres:16 :5440, redis, minio, mailpit)
- [ ] DbUp migrator; V0001 kengaytmalar (citext, ltree, pgcrypto); V0002 rollar/GRANT, `app_org_id()`, `tenant_ping` sinov jadvali
- [ ] `NpgsqlDataSource`, `ITenantContext`, `OrgScopedConnection`
- [ ] Middleware: ProblemDetails, noma'lum JSON maydon → 400, body limit, timeout, xavfsizlik sarlavhalari, CORS allowlist, `/health/live|ready`
- [ ] Serilog (sirlar maskalanadi), OpenTelemetry; sirlar faqat env, kalitsiz ishga tushmaydi
- [ ] OpenAPI skeleti + Spectral; test loyihalari + birinchi RLS testlari; CI skripti
- **Qabul:** `ci.sh` toza klonda yashil; `app.org_id`siz 0 qator; org A org B'ni ko'rmaydi/yozolmaydi; `crm_app` RLS'ni o'chira olmaydi; noma'lum maydon 400; 1 MB+ body 413.

## Bosqich 2 — Identifikatsiya
- [ ] users, organizations, memberships, sessions, email_tokens, invites migratsiyalari
- [ ] Ro'yxatdan o'tish (CAPTCHA interfeysi, tezlik cheklovi, email tasdiqlash), yaratuvchi = Owner
- [ ] Argon2id, vaqtdan mustaqil javob
- [ ] Login: access 5–10 daq (ruxsat tokenda YO'Q) + aylanuvchi refresh (HttpOnly cookie + CSRF), qayta ishlatilsa butun family bekor
- [ ] Korxona almashtirish (`switch-org`, a'zolik tekshiriladi), `me/organizations`
- [ ] Parol tiklash, sessiyalar ro'yxati/bekor qilish, Redis qora ro'yxat, bloklash
- [ ] TOTP + tiklash kodlari; org siyosati `mfa_required` faqat shu orgga kirishda
- [ ] Taklif (bir martalik token, muddat, rol/jamoa oldindan)
- **Qabul:** to'liq oqim testi; enumeration, brute-force, refresh reuse, boshqa orgga switch 403, alg=none 401, CSRF'siz 403; Owner yagonaligi DB'da.

## Bosqich 3 — Ruxsat va audit
- [ ] Permission katalogi + 6 tizim roli; maxsus rollar (tarif ilgagi)
- [ ] Teams daraxti (ltree), `team_scope_includes_children`
- [ ] `IPermissionChecker` (Redis kesh + pub/sub bekor qilish → o'zgarish darhol)
- [ ] `ScopeFilter` + `RequirePermission`
- [ ] Qoidalar: Admin Ownerga tegolmaydi; o'zidan yuqori bera olmaydi; Ownerlikni faqat Owner topshiradi
- [ ] Audit (hash zanjiri, UPDATE/DELETE taqiq)
- **Qabul:** ruxsat matritsasi jadval testi; privilege escalation 403; rol olingach keyingi so'rov darhol 403; audit buzilishi aniqlanadi.

## Bosqich 4 — Asosiy domen
- [ ] customers, leads, deals(+history), tasks, products, invoices(+items, pay), employees, documents (S3), approvals — `/api/v1`, contract-first
- [ ] Keyset pagination, qidiruv, `row_version` (409)
- [ ] Analytics dashboard-summary (SQL agregat); workflow qoidalari, AI copilot, process-mining keyinga
- [ ] "Mening vazifalarim (barcha korxonalar)": har a'zolik alohida tranzaksiya, xotirada birlashtirish, org sozlamasi bilan o'chiriladi
- [ ] Har yozish: audit + outbox
- **Qabul:** har endpointga avtomatik IDOR va ko'lam testi; cross-org aralashmaydi; pul testlari.

## Bosqich 5 — Frontend
- [ ] OpenAPI → TS klient (`gen-client.sh`); `src/lib/api.ts` almashtiriladi (cookie+CSRF, 401→refresh); `localStorage`da token yo'q
- [ ] Login/Register/Forgot/Verify/TOTP/Taklif sahifalari; korxona almashtirgich; 17 API sahifasi; Settings (a'zolar, rollar, jamoalar, sessiyalar)
- [ ] 19 demo sahifa marshrutdan chiqariladi (fayllar qoladi)
- [ ] Eski `server.ts`, `src/server`, `prisma`, express/prisma/bcrypt/jwt paketlari olib tashlanadi
- [ ] **BITTA COMMIT** — "feat: .NET backend almashinuvi"
- **Qabul:** `tsc --noEmit` yashil; Playwright E2E (register → CRUD → org almashtirish → logout); eski server repoda yo'q.

## Bosqich 6 — Chat
- [ ] SignalR + Redis backplane (taklif); server tomonda shifrlash (E2E ochiq qaror)
- [ ] 1:1 + guruh, o'qildi/yozmoqda, fayl; WS: Origin allowlist, auth ticket, hajm/tezlik cheklovi, org almashganda qayta auth
- [ ] Telegram uslubidagi UI
- **Qabul:** begona suhbatga kirish yo'q; flood throttle; 5k ulanishda p95 < 150 ms.

## Bosqich 7 — Integratsiya, platforma, obuna
- [ ] `/integration/v1`: API kalit (hash, scope, aylantirish), kontragent + sotuv hujjatlari, idempotency, HMAC webhook
- [ ] `/platform/v1`: platforma admini (majburiy MFA, `crm_platform`), landing ro'yxatdan o'tish
- [ ] `IBillingProvider`, tarif limitlari
- **Qabul:** scope'siz kalit 403; kalit faqat o'z orgini ko'radi; webhook imzosi tekshiriladi.

## Bosqich 8 — Xavfsizlik, yuklama, ishga tushirish
- [ ] ASVS L2, ZAP, tashqi pen-test; k6 (o'qish p95 < 50 ms, yozish < 100 ms)
- [ ] Docker image (non-root), zaxira nusxa + tiklash mashqi, monitoring
- [ ] UAT muhiti → foydalanuvchi UAT → tasdiqdan keyingina push/merge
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
