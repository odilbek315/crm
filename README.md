# B2B CRM

SaaS CRM: ko'p korxonali (multi-tenant), xavfsiz chat (reja), ERP va boshqa dasturlar bilan REST API orqali integratsiya (reja).

- **Backend:** ASP.NET Core (.NET 10), PostgreSQL 16 (Row-Level Security), Redis — `backend/`
- **Frontend:** React 19, Vite, Tailwind 4, TanStack Query — `src/`
- Arxitektura: `docs/ARCHITECTURE.md`, reja: `docs/PLAN.md`, ochiq savollar: `docs/QUESTIONS.md`

## Lokal ishga tushirish

Talab: Docker, .NET 10 SDK (yoki `~/.local/bench-tools/dotnet`), Node 20+.

```bash
# 1) Backend (PostgreSQL, Redis, Mailpit konteynerlari + migratsiya + API: http://127.0.0.1:5000)
backend/scripts/dev.sh

# 2) Frontend (http://localhost:5173, /api ni backendga proksi qiladi)
npm install
npm run dev
```

Brauzerda **http://localhost:5173** (aynan `localhost`) oching: cookie'lar `Secure`/`__Host-` bo'lgani uchun.
Yuborilgan xatlar (tasdiqlash, parol tiklash, taklif) Mailpit'da: http://localhost:8025

## Tekshiruvlar

```bash
backend/scripts/ci.sh      # build (ogohlantirishlar xato), format, barcha testlar (haqiqiy PostgreSQL bilan), zaif paketlar
npm run lint               # frontend: turlar (tsc) + ESLint (hook qoidalari)
npm test                   # frontend birlik testlari (Vitest)
```

### E2E (Playwright)

Dev muhit ishlab turgan bo'lishi kerak. Auth so'rovlari IP bo'yicha cheklangani uchun backendni yuqoriroq chegara bilan ishga tushiring:

```bash
Auth__RateLimitPerMinute=300 backend/scripts/dev.sh   # 1-terminal
npm run dev                                            # 2-terminal
npm run test:e2e                                       # tizimdagi Google Chrome bilan, xatlar Mailpit'dan o'qiladi
```

Har ishga tushirishda yangi korxona va foydalanuvchilar yaratiladi (dev bazasi tozalanmaydi).

## Xavfsizlik asoslari
Tokenlar HttpOnly cookie'larda (JavaScript ko'rmaydi), CSRF (double-submit + Origin allowlist), aylanuvchi refresh token va qayta ishlatishni aniqlash,
Argon2id, TOTP, bazadagi RLS (tenant izolyatsiyasi), markaziy ko'lam filtri (own/team/org), hash zanjirli o'zgarmas audit.
