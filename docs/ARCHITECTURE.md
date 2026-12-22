# CRM — arxitektura hujjati (qoralama v0.1)

Holat: login va ruxsat qismi kelishilgan. REST API (integratsiya) tafsilotlari keyingi bosqichda.

## 1. Maqsadlar
- Alohida sotiladigan B2B CRM, SaaS (keyin PaaS narxlash mumkin), ommaviy foydalanish.
- Eng past kechikish va ko'p bir vaqtdagi foydalanuvchi.
- Kiberhujumlarga chidamlilik (OWASP ASVS L2 maqsad, pen-test).
- O'zining xavfsiz chati (Telegram ko'rinishida, asosan foydalanuvchilar o'rtasida).
- ERP (module4erp) va boshqa dasturlar bilan REST API orqali ulanish.

## 2. Texnologiya (benchmark va xavfsizlik testi asosida tanlangan)
| Qatlam | Tanlov |
|---|---|
| Backend | ASP.NET Core, .NET 10 LTS, modulli monolit |
| Baza | PostgreSQL 16, tenant ajratish: Row-Level Security |
| Kesh / navbat | Redis (tezlik cheklovi, pub/sub, sessiya qora ro'yxati) |
| Fayllar | S3-mos obyekt saqlash |
| Real vaqt | WebSocket (SignalR yoki xom WS), Origin allowlist |
| Frontend | React 19 + Vite + TanStack Query (mavjud), OpenAPI'dan generatsiya qilingan TS klient |

## 3. Tenant modeli
- Bir umumiy baza, har jadvalda `org_id`, PostgreSQL RLS siyosati. Ilova ulanishida `SET app.org_id` o'rnatiladi, shuning uchun ilovadagi xato boshqa korxona ma'lumotini ochib yubormaydi.
- Katta mijozlar uchun keyinroq alohida baza ko'rsatish imkoniyati.

## 4. Shaxs, a'zolik, korxona
- `users` — shaxs (bitta email, bitta parol).
- `organizations` — korxona; obuna holati (sinov, tarif, to'lov) shunga bog'lanadi.
- `memberships` — user ↔ organization ↔ role. Bir odam bir nechta korxonada turli rolda bo'lishi mumkin.
- Korxona yaratish: ochiq ro'yxatdan o'tish (email tasdiqlash, CAPTCHA, tezlik cheklovi). Yaratuvchi shu korxonaning **Owner**i. Owner har korxonada **bitta**.
- Boshqa foydalanuvchilar faqat taklif (invite) orqali qo'shiladi. Taklif: bir martalik token, muddat, rol oldindan belgilangan.
- Owner qo'shimcha **Admin**larni tayinlaydi. Ownerlikni faqat Owner topshira oladi.
- Korxonalar ro'yxati hammaga ochiq emas.

## 5. Ruxsat tizimi
- **Permission** = nima + ko'lam: `customers.read:own|team|org`.
- **Rol** = permissionlar to'plami. Tizim rollari: Owner, Admin, Manager, Sotuvchi, Buxgalter, Kuzatuvchi. Korxona maxsus rol yarata oladi (tarif bo'yicha cheklanishi mumkin).
- **Jamoa daraxti:** filial → bo'lim → guruh. Har yozuvda `owner_user_id`, `team_id`. `team` ko'lami quyi jamoalarni ham qamrab oladi (sozlanadi).
- Ko'lam filtri bitta markaziy qatlamda qo'llanadi (so'rov quruvchi), endpointlar o'zicha yozmaydi.
- Qoidalar: Admin Ownerga tegolmaydi; hech kim o'zidan yuqori ruxsat bera olmaydi; rol o'zgarishi darhol kuchga kiradi (tokenda ruxsat saqlanmaydi, kesh bilan tekshiriladi); hammasi auditga yoziladi.

## 6. Autentifikatsiya va sessiya
- Parol: Argon2id; tiklash va email tasdiqlash; vaqtdan mustaqil taqqoslash (user enumeration yo'q).
- Token: qisqa muddatli access token + aylanuvchi refresh token. `localStorage`da saqlanmaydi (aniq mexanizm — CSRF bilan birga — alohida qaror).
- Ikki bosqichli kirish: TOTP, keyin passkey; korxona uchun SSO (OIDC/SAML) keyin.
- Sessiyalar: qurilmalar ro'yxati, bekor qilish, "hamma qurilmalardan chiqish".
- Login va API uchun tezlik cheklovi (IP + email), bloklash.
- Korxona siyosati (masalan, majburiy MFA) faqat shu korxonaga kirishda qo'llanadi.

## 7. Korxona almashtirish va umumiy ko'rinish
- Bitta sessiya. Almashtirishda server a'zolikni tekshirib, shu korxona va rol uchun yangi qisqa token beradi.
- Havola boshqa korxonaniki bo'lsa, avtomatik o'sha korxonaga o'tiladi.
- **"Mening vazifalarim (barcha korxonalar)"**: server har a'zolik bo'yicha alohida, shu korxonaning ruxsati bilan so'rov qiladi va ko'rsatishda birlashtiradi. Ma'lumot ko'chirilmaydi. Korxona buni o'chira oladi (odatda yoqilgan).

## 8. Chat
- Foydalanuvchi ↔ foydalanuvchi asosiy, guruhlar ikkinchi darajada. Telegram ko'rinishiga yaqin interfeys.
- Xabarlar korxona ichida (RLS), ko'lam qoidalari qo'llanadi. WebSocket: Origin allowlist, xabar hajmi cheklovi, tezlik cheklovi, ulanish autentifikatsiyasi.
- Birinchi bosqich: serverda shifrlangan saqlash. End-to-end shifrlash alohida qaror (qidiruv va moderatsiyaga ta'siri bor).

## 9. API qatlamlari (tafsilot keyin)
`/api/v1` (frontend), `/integration/v1` (ERP va boshqa dasturlar, API kalit + scope), `/platform/v1` (sizning admin paneli va landing). Contract-first OpenAPI.

## 10. Xavfsizlik bazaviy talablari
Sarlavhalar (CSP, HSTS…), so'rov hajmi va vaqt cheklovlari, JSON'da noma'lum maydonlarni rad etish, markazlashgan xato formati (ma'lumot sizmaydi), o'zgarmas audit jurnali, sirlar muhit/vaultda (kodda zaxira kalit yo'q), bog'liqliklarni skanerlash, CI'da xavfsizlik testlari (backend-bench dagi 37 tekshiruv asos bo'ladi).

### 10.1 Migratsiyalar va reliz
- DbUp, SQL-first, faqat oldinga; har skript o'z tranzaksiyasida (yarim qo'llanmaydi). Tranzaksiyada ishlamaydigan buyruqlar
  (`CREATE INDEX CONCURRENTLY`, `VACUUM`, `ALTER SYSTEM`) migratsiyada ishlatilmaydi.
- **Expand/contract:** ustun/jadvalni o'chirish yoki qayta nomlash unga tayanadigan kod bilan bitta relizda bo'lmaydi
  (qo'shish → kod o'tadi → keyingi relizda o'chirish). Sabab: deployda eski va yangi API bir vaqtda ishlaydi va orqaga
  qaytish = oldingi image tegi (migratsiya orqaga qaytarilmaydi). Batafsil: `deploy/README.md` "Migratsiya qoidalari".

## 11. Mavjud CRM'dan ko'chirish
- **Ko'chadi (qayta yoziladi):** domen modellari (mijoz, lid, bitim, vazifa, hisob-faktura, hujjat, xodim), UI sahifalari (API'ga ulangan 17 tasi), React komponentlari.
- **Tashlanadi:** Express/Prisma/SQLite server, xotiradagi workflow qoidalari, auth (zaxira JWT kaliti, `switch-tenant`), demo (API'siz) 19 sahifa — kerak bo'lsa keyin qayta quriladi.

## 12. Bosqichlar
1. **Poydevor:** .NET loyihasi, PostgreSQL + RLS, migratsiyalar, CI, OpenAPI skeleti.
2. **Identifikatsiya:** user/organization/membership, ro'yxatdan o'tish, taklif, login, refresh, sessiyalar, TOTP.
3. **Ruxsat:** permission/rol/jamoa daraxti/ko'lam qatlami, audit.
4. **Asosiy domen:** mijoz, lid, bitim, vazifa (+ "barcha korxonalar" vazifalari).
5. **Frontend'ni yangi API'ga ulash** (generatsiya qilingan klient, korxona almashtirgich).
6. **Chat.**
7. **Integratsiya API** (ERP, platform), obuna/to'lov.
8. **Xavfsizlik testi (pen-test), yuklama testi, ishga tushirish.**

## 13. Ochiq savollar
- Token saqlash mexanizmi (cookie + CSRF) va refresh aylanish qoidalari.
- Chat: E2E shifrlash kerakmi.
- Obuna/to'lov provayderi.
- Hosting va muhit (Docker, o'z serveri yoki bulut).
