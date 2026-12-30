# Chat: guruhni boshqarish, qadash, ovozsiz, media, taklif havolasi

Holat: ishlab chiqilgan (`feat/chat-groups`, migratsiyalar V0040–V0043). Bu hujjat — qoidalar va backend ↔ frontend shartnomasi.

## Qarorlar (2026-12-29)

- Guruh ma'lumotlari: nom (1–100), tavsif (≤500), rasm, a'zolar ro'yxati.
- Nom/tavsif/rasmni o'zgartirish va a'zo qo'shish — **standart: faqat adminlar**; har bir guruh sozlamasida a'zolarga ham ruxsat berish mumkin.
  A'zoni chiqarish va adminlik berish/olish — doim faqat adminlar.
- Yangi a'zoga tarix ko'rinishi — guruh sozlamasi (standart: ko'rinadi). Yopiq bo'lsa yangi a'zo qo'shilgandan keyingi xabarlarni ko'radi
  (`chat_members.history_from`); keyin sozlamani ochish allaqachon qo'shilganlarga ta'sir qilmaydi.
- Arxiv (faqat o'qish, qaytariladi) va butunlay o'chirish (tasdiq bilan) — ikkalasi ham bor, faqat admin.
- Oxirgi admin chiqsa (yoki korxonadan chiqarilsa) adminlik avtomatik eng oldin qo'shilgan a'zoga o'tadi; boshqa admin bo'lsa — o'tmaydi.
  Oxirgi a'zo chiqsa guruh o'chiriladi.
- Korxona Owner/admini o'zi a'zo bo'lmagan guruhda hech qanday huquqqa ega emas (hamma joyda 404).
- Ovozsiz (1 soat / 8 soat / 1 kun / 1 hafta / doimiy), qadash (≤10), media/fayllar ro'yxati — guruhda ham, shaxsiy suhbatda ham.
- Taklif havolasi — faqat shu korxonaning faol a'zolari uchun; havolani ochish qo'shmaydi, «Qo'shilish» tugmasi kerak.

## Xavfsizlik

- Har bir qoida bazada majburlanadi: `security definer` funksiyalar (`chat_add_members`, `chat_member_remove`, `chat_set_role`,
  `chat_update_info`, `chat_update_settings`, `chat_set_photo`, `chat_set_archived`, `chat_delete_group`, `chat_set_invite`,
  `chat_join_by_invite`, `chat_pin`); `crm_app` roli `chat_conversations.title` ni to'g'ridan-to'g'ri yangilay olmaydi.
- RLS: xabar, biriktirma, reaksiya, so'rovnoma va qadalgan xabar faqat `id > history_from` bo'lsa ko'rinadi. Arxivda yozish,
  tahrirlash, reaksiya, ovoz berish va qadash bazada rad etiladi (tizim xabaridan tashqari).
- Real vaqt (WS): tahrir, reaksiya va so'rovnoma hodisalari faqat shu xabarni ko'ra oladigan a'zolarga yuboriladi; eski xabarga javob
  tarixi yopiq a'zoga iqtibossiz nusxada boradi.
- Guruh rasmi: hajm ≤5 MB, faqat JPEG/PNG/WebP (sehrli baytlar tekshiriladi), antivirus/tuzilma tekshiruvi, serverda qayta kodlash
  (480 px WebP, EXIF yo'q), diskda shifrlangan (AAD — suhbatga bog'langan), faqat a'zolarga, `CSP: sandbox`, `nosniff`.
  Og'ir ish (o'qish, skan, dekodlash) faqat huquqi bor a'zo uchun boshlanadi.
- Taklif tokeni: 32 tasodifiy bayt (base64url, 43 belgi). Bazada faqat SHA-256 xeshi (qidiruv) va shifrlangan nusxasi (adminga qayta
  ko'rsatish uchun). Arxivlash, yangilash, bekor qilish, **boshqa a'zoni chiqarish**, «a'zolar qo'sha oladi» sozlamasini o'chirish va
  (shu sozlama o'chiq bo'lsa) adminni adminlikdan olish, a'zoning korxonadan chiqarilishi havolani bekor qiladi — havolani ko'rgan, lekin endi huquqi yo'q odam uni tarqata olmaydi (V0041, V0042). A'zosi qolmagan guruhga havola bilan kirib bo'lmaydi.
  Havolani yaratish, yangilash va bekor qilish — faqat admin; «a'zolar qo'sha oladi» yoqiq bo'lsa oddiy a'zo uni faqat ko'radi va nusxa oladi (V0043).
- Boshqa korxonasini faol qilgan a'zo uchun guruh «topilmadi» (404): suhbat qatori RLS bilan faol korxonaga cheklangan.
- Frontend tokenni URL'dan darhol o'chiradi; tizimga kirmagan bo'lsa token faqat `sessionStorage` da (faqat token shakli) saqlanadi.
- Xato kuzatuvi (Sentry) yo'lidagi `/chat/invites/<token>` qismini yashiradi.
- Audit: `chat.group_deleted` (faqat a'zolar soni, nom yo'q), `chat.upload_rejected` (rasm rad etilsa).
- Poyga holatlari: qo'shish/qo'shilish va 200 a'zo chegarasi suhbat qatori qulfi bilan; adminni avtomatik o'tkazuvchi trigger suhbatni
  qulflaydi (ikki admin bir vaqtda chiqsa ham adminsiz qolmaydi); arxivlash yozuvlar bilan ketma-ket (`for share`); oxirgi a'zo chiqib
  o'chirishda qulf ostida qayta tekshiriladi.
- Ma'lumot eksporti `chat_pins` ni ham chiqarib tashlaydi (boshqa chat jadvallari kabi).

## API (`/api/v1/chat`, hammasi `chat.use` huquqi bilan)

| Usul | Yo'l | Tana / javob |
|---|---|---|
| POST | `/conversations/{id}/members` | `{userId}` yoki `{userIds:[…]}` (1–199) → 204 |
| DELETE | `/conversations/{id}/members/{userId}` | o'zim — chiqish (oxirgi a'zo bo'lsam guruh o'chadi); boshqa — chiqarish (admin) |
| PUT | `/conversations/{id}/members/{userId}/role` | `{admin: bool}`; oxirgi adminni olib bo'lmaydi → 409 `last_admin` |
| PATCH | `/conversations/{id}` | `{title?, description?}` |
| PATCH | `/conversations/{id}/settings` | `{membersCanEdit?, membersCanAdd?, membersCanPin?, historyVisible?}` |
| PUT / DELETE / GET | `/conversations/{id}/photo` | xom tana (image/jpeg, png, webp ≤5 MB) / olib tashlash / `image/webp` |
| POST / DELETE | `/conversations/{id}/archive` | arxivlash / qaytarish |
| DELETE | `/conversations/{id}` | butunlay o'chirish (admin) |
| GET / POST / DELETE | `/conversations/{id}/invite` | `{token}` (yo'q — null) / yangi token / bekor qilish |
| GET | `/invites/{token}` | `{id, title, members, isMember, photoV}` |
| POST | `/invites/{token}/join` | `{conversationId}` (takroriy — yangi tizim xabarisiz) |
| POST | `/messages/{id}/pin` | `{pinned: bool}`; 10 dan oshsa eng eskisi olinadi |
| GET | `/conversations/{id}/pins` | `[{message, pinnedBy, pinnedAt}]` |
| PUT | `/conversations/{id}/mute` | `{duration: 1h\|8h\|1d\|1w\|forever\|off}` → `{mutedUntil}` |
| GET | `/conversations/{id}/media?type=media\|files&before&limit` | `[{messageId, senderId, createdAt, attachment}]` |

Xatolar: 403 `forbidden` (sozlama ruxsat bermaydi), 404 (a'zo emas / topilmadi), 409 `archived`, 409 `last_admin`, 409 `limit`, 400.

`ConversationView` ga qo'shilgan maydonlar: `description, photoV, settings, archivedAt, mutedUntil, myRole, can{edit,add,pin,admin}, hasInvite`.
`MessageView.kind = 'system'` bo'lsa `body` bo'sh, `system = {type, users[], text?, ref?}`; turlar: created, added, removed, left, joined,
admin, unadmin, promoted, title, description, photo, photo_removed, settings, archived, unarchived, pinned.

WS hodisalari (yangi va tahrirlangan xabar iqtibosi ham ko'rinish chegarasi bo'yicha filtrlanadi): `message.new` (tizim xabarlari ham), `conversation.updated`, `conversation.deleted {conversationId}`, `pins.updated {conversationId}`.

## Frontend

- Sarlavha (yoki ⓘ) → «Guruh/Suhbat ma'lumotlari» oynasi: Ma'lumot (rasm, nom, tavsif, ovozsiz, chiqish), A'zolar, Rasmlar, Fayllar,
  Qadalganlar, Sozlamalar (huquqlar, havola, arxiv, o'chirish). Tugmalar `can` ga qarab ko'rinadi; baribir server tekshiradi.
- Sarlavha ostida qadalgan xabar paneli; xabar menyusida «Qadab qo'yish / Qadashni olish».
- Arxivda yozish maydoni o'rniga eslatma (adminga «Arxivdan chiqarish»).
- Ro'yxatda ovozsiz suhbat — 🔕 belgisi va kulrang o'qilmaganlar soni.
- `/chat?join=TOKEN` → oldindan ko'rish oynasi → «Qo'shilish».
