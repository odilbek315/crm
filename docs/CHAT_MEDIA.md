# Chat: fayllar, emoji, reaksiya, javob, so'rovnoma/viktorina

Holat: ishlab chiqilmoqda (`feat/chat-media`, migratsiya V0039). Bu hujjat — backend ↔ frontend shartnomasi.

## Xavfsizlik tamoyillari

- Fayl/rasmni faqat suhbat a'zosi oladi (hatto Owner ham begona suhbatnikini ololmaydi) — bazada RLS bilan.
- Fayllar diskda shifrlangan (AES-GCM, 64 KiB bo'laklar, kalit korxonaga xos, AAD = biriktirma id). Diskdagi nom tasodifiy; foydalanuvchi nomi ham bazada shifrlangan.
- Yuklashda: hajm (Storage:MaxUploadMb, standart 25 MB), taqiqlangan kengaytmalar (Hujjatlar bilan bir xil ro'yxat),
  mazmun tekshiruvi (kengaytmadan qat'i nazar: EXE/ELF/Mach-O/skript/LNK, makrosli Office, arxiv ichidagi xavfli fayl,
  shifrlangan arxiv, zip-bomba) va ClamAV antivirus (Antivirus:Mode=required — skaner ishlamasa yuklash RAD etiladi).
- Rasmlar serverda qayta kodlanadi (WebP): EXIF/GPS o'chadi, rasm ichiga yashirilgan kod yo'qoladi. Piksel cheklovi (bomba).
- Yuklab olishda: `X-Content-Type-Options: nosniff`, `Content-Security-Policy: default-src 'none'; sandbox`; rasm bo'lmagan hamma narsa
  `Content-Disposition: attachment` (brauzerda ochilmaydi).
- Xabar o'chirilsa — fayllari, reaksiyalari va so'rovnomasi ham o'chadi.
- Anonim so'rovnomada kim nimaga ovoz bergani hech kimga (API orqali ham) ko'rsatilmaydi — bazada ham faqat o'z ovozi o'qiladi.

## Ma'lumot shakllari (JSON, camelCase)

```ts
type MessageView = {
  id: number; conversationId: string; senderId: string;
  body: string;                 // matn / rasm izohi / so'rovnoma savoli; o'chirilganda ""
  replyTo: number | null;
  createdAt: string; editedAt: string | null; deleted: boolean;
  kind: 'text' | 'poll';
  reply: ReplyPreview | null;   // replyTo bo'lsa (asl xabar o'chirilgan bo'lsa ham)
  attachments: AttachmentView[];  // har doim massiv (bo'sh bo'lishi mumkin), position tartibida
  reactions: ReactionView[];      // har doim massiv; birinchi qo'yilgan vaqt tartibida
  poll: PollView | null;          // kind === 'poll' bo'lsa
};
type ReplyPreview = { id: number; senderId: string; snippet: string /* ≤120 belgi */; deleted: boolean; kind: 'text'|'poll'; attachments: number; images: number /* attachments ichidan rasmlar */ };
type AttachmentView = {
  id: string; kind: 'image' | 'file';
  name: string; contentType: string; size: number;
  width: number | null; height: number | null;  // rasm uchun (asl rasmning qayta kodlangandan keyingi o'lchami)
  hasThumb: boolean;
};
type ReactionView = { emoji: string; userIds: string[] };  // "meniki" — userIds.includes(myId)
type PollView = {
  kind: 'poll' | 'quiz'; anonymous: boolean; multiple: boolean;
  options: { text: string; votes: number | null; voters: string[] | null }[];
  totalVoters: number | null;
  myVotes: number[];             // men bergan variant indekslari
  correctOption: number | null;  // faqat viktorina, men ovoz berganimdan yoki yopilgandan keyin
  explanation: string | null;    // xuddi shunday
  closesAt: string | null; closed: boolean;
  // "Yopish" tugmasi: message.senderId === myId && !closed (WS hammaga bir xil ko'rinish yuboradi, shuning uchun bu maydon yo'q)
};
```

WS `message.new`/`message.edited` dagi `poll` — hech kim ovoz bermagan holat (myVotes = []); har bir mijoz o'zinikini `GET /messages/{id}/poll` bilan oladi (`poll.updated` dan keyin).

Ko'rinish qoidalari: `votes`/`totalVoters` (va viktorinada `correctOption`/`explanation`) — men ovoz berganimdan keyin, so'rovnoma yopilgandan keyin
yoki men uning muallifi bo'lsam (aks holda null). Muallif WS `message.new` dagi neytral ko'rinishni olgach, `GET /messages/{id}/poll` bilan o'zinikini olsin.
`voters` — faqat ochiq (anonim emas) so'rovnomada va natijalar ko'rinadigan bo'lsa.

## Endpointlar (`/api/v1/chat`, hammasi `chat.use` huquqi bilan)

| Metod | Yo'l | Tana / javob |
|---|---|---|
| GET | `/limits` | → 200 `{ maxUploadBytes, maxAttachmentsPerMessage }` — brauzer faylni yuborishdan oldin hajmini tekshiradi (juda katta faylni proksi uzib qo'yadi, sabab ko'rinmay qoladi) |
| POST | `/conversations/{id}/attachments` | multipart, bitta `file` maydoni → 201 `AttachmentView` (hali xabarga bog'lanmagan, faqat yuklovchiga ko'rinadi, 24 soatda yuborilmasa o'chadi) |
| DELETE | `/attachments/{id}` | yuborilmagan biriktirmani bekor qilish → 204 |
| GET | `/attachments/{id}` | fayl (rasm — `inline`, boshqasi — `attachment`); `?download=1` — rasmni ham yuklab olish |
| GET | `/attachments/{id}/thumb` | kichik rasm (≤480px WebP), faqat `hasThumb` bo'lsa |
| POST | `/conversations/{id}/messages` | `{ body?: string, replyTo?: number, attachmentIds?: string[] /* ≤10 */ }` → 201 `MessageView`. Biriktirma bo'lsa body bo'sh bo'lishi mumkin |
| PATCH | `/messages/{id}` | `{ body }` — matn/izohni tahrirlash (so'rovnoma savolini tahrirlab bo'lmaydi) → 200 `MessageView` |
| DELETE | `/messages/{id}` | → 204 (fayllar ham o'chadi) |
| POST | `/conversations/{id}/polls` | `{ question, options: string[] /*2–10*/, kind: 'poll'|'quiz', anonymous: boolean, multiple?: boolean /*faqat poll*/, correctOption?: number /*quiz uchun majburiy*/, explanation?: string /*quiz, ≤500*/, closesAt?: string /*1 daqiqa–30 kun*/ }` → 201 `MessageView` |
| POST | `/messages/{id}/vote` | `{ options: number[] }` → 200 `PollView`. Poll: bo'sh massiv — ovozni qaytarib olish; multiple=false da bitta. Quiz: aniq bitta, o'zgartirib bo'lmaydi (409) |
| POST | `/messages/{id}/poll/close` | faqat yaratuvchi → 200 `PollView` |
| GET | `/messages/{id}/poll` | → 200 `PollView` (WS `poll.updated` dan keyin qayta olish uchun) |
| POST | `/messages/{id}/reactions` | `{ emoji: string, active: boolean }` → 200 `{ messageId, conversationId, reactions: ReactionView[] }`. Bitta foydalanuvchi bitta xabarga ≤10 xil emoji |

Xatolar: `{ title, status, code }`. Yuklash kodlari: `file_too_large` (413), `blocked_type` (400), `storage_quota` (402),
`malware_detected` / `executable_blocked` / `macro_blocked` / `archive_blocked` / `archive_bomb` / `archive_encrypted` (422),
`scan_unavailable` (503), `rate_limited` (429), `too_many_pending` (429). Foydalanuvchiga `title` ko'rsatiladi (o'zbekcha).

Cheklovlar: matn/izoh ≤4000, savol ≤300, variant ≤100, izoh (explanation) ≤500 belgi.

## WebSocket hodisalari (yangi/o'zgargan)

- `message.new` — to'liq `MessageView` (biriktirmalar, so'rovnoma bilan).
- `message.edited` — to'liq `MessageView`.
- `message.deleted` — `{ id, conversationId }` (o'zgarmagan).
- `message.reactions` — `{ messageId, conversationId, reactions: ReactionView[] }`.
- `poll.updated` — `{ messageId, conversationId }` → mijoz `GET /messages/{id}/poll` qiladi (natija har kimga har xil ko'rinadi).

## Bir brauzerda bir nechta varaq

Cookie butun brauzer uchun bitta. Frontend har API so'rovida `X-Session-User` / `X-Session-Org` (WebSocket'da `?su=&so=`)
yuboradi — sessiyadagi foydalanuvchi/korxona boshqa bo'lsa server **409 `session_changed`** qaytaradi va varaq yangilanadi.
Qo'shimcha: kirish/chiqish/korxona almashtirishda `BroadcastChannel('crm-session')` orqali boshqa varaqlar yangilanadi, varaqqa
qaytilganda `/auth/me` qayta tekshiriladi (`src/lib/sessionIdentity.ts`). Sarlavhasiz so'rovlar (API kalit, eski mijoz) avvalgidek ishlaydi.

