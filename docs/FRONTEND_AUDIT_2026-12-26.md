# Frontend tekshiruvi — 2026-12-26

Qamrov: 36 sahifa (Sozlamalarning 11 bo'limi va mijoz/bitim/lid kartochkalari bilan) × 7 variant:
uz qorong'i/yorug' (kompyuter + telefon 390px), ru, en, kirill. Qo'shimcha: yangi mijoz/bitim/vazifa oynalari,
AI chat paneli, Ctrl+K, bildirishnomalar, foydalanuvchi menyusi, mobil menyu. Lokal UAT, alohida test korxona.

Yaxshi: konsol xatosi yo'q, API xatosi yo'q, telefonda gorizontal siljish yo'q, tarjima deyarli to'liq.

## 🔴 Muhim — ishlatishga xalaqit beradi (yorug' mavzu)
1. **Oq fonda oq matn.** `src/index.css` dagi `@theme` ichida `--color-foreground`, `--color-muted-foreground`,
   `--color-border` va boshqalar qorong'i qiymatda qotirilgan, `themes.css` ularni yorug' rejimda almashtirmaydi.
   Natija: Lidlar doskasi (karta va ustun nomlari), Mijozlar jadvali sarlavhalari, Vazifalar izohi,
   qidiruv maydonidagi yozuv, "Ro'yxat" tugmasi ko'rinmaydi.
2. **Qora oynalar.** "Yangi bitim" oynasi va AI chat paneli yorug' rejimda qora bo'lib qoladi, ichidagi matn ko'rinmaydi.
   Sabab: `bg-[#0a0a0a]` kabi qotirilgan ranglar (44+ joy, 23 fayl).
3. **Och rangli matnlar.** Valyuta kursi ogohlantirishi (sariq ustida sariq), "Xodim qo'shish" tugmasi,
   "AI yordamchi yoqilgan" holati, hisobot grafik izohi — `text-yellow-200`, `purple-300` kabi ranglar yorug' rejimga moslanmagan.

## 🟠 O'rta
4. Faollik markazi va Audit jurnalida tafsilot xom JSON ko'rinishida (`{"fields":["title","priority",...]}`).
5. Bosh sahifadagi "AI yordamchi · NAMUNA" kartasi eskirgan namuna; haqiqiy AI tugmasi bilan ustma-ust tushadi, pastdan qirqiladi.
6. Telefon: valyuta kursi ogohlantirishi har sahifada 3 qator joy oladi (yopish tugmasi yoki faqat tegishli sahifalarda).
7. Telefon: lid/bitim bosqichlar chizig'ida nomlar yopishib ketadi ("YangiBog'lanildiSaralangan").
8. Telefon: Sozlamalar menyusi butun ekranni egallaydi, tanlangan bo'lim pastda qoladi.
9. Telefon: mijoz/bitim sarlavhasida uzun ID va meta 5–6 qatorga sinadi; tablar ikki qatorga bo'linadi.
10. Telefon: bildirishnomalar ro'yxati shaffof — orqadagi matn ko'rinadi.
11. Qorong'i "liquid" uslub: shaffof tugmalar orqasidan fon rasmidagi neon yozuvlar ko'rinadi; yorqin oy ustidagi
    matn qiyin o'qiladi; bo'sh kanban ustunlari rangli dog'ga o'xshaydi, "Lidlar yo'q" deyarli ko'rinmaydi.

## 🟡 Kichik
12. Tarjima: AI markazidagi "Nimalar qila oladi" ro'yxati (14 nom, backenddan) va standart bosqich nomlari ("Yo'qotildi")
    ru/en/kirillda o'zbekcha qoladi.
13. Atama: Ctrl+K oynasida "Lead qo'shish" (`search.addLead`), boshqa joylarda "Lid".
14. Ikkinchi darajali matn kontrasti past: qorong'ida ~3.7:1 (sana, ID, "10% ehtimol", bo'sh holat), yorug'da menyu 3.3:1 (me'yor 4.5:1).
15. 10px va kichik shriftlar (menyu guruh nomlari, "Enterprise", bitim kartochkasi) telefonda o'qilishi qiyin.
16. Yon menyu tepasidagi "改善" bezagi va bo'sh joy — qoldirish/olib tashlash qaror talab qiladi.
17. Sana maydonlari brauzer formatida ("mm/dd/yyyy"); o'zimizning dd.mm.yyyy tanlagich qo'yish mumkin.

## Kirish va ro'yxatdan o'tish sahifalari (login, register, parolni tiklash, yangi parol, email tasdiqlash, taklif)
A1. Parol bir marta so'raladi — "Parolni takrorlang" maydoni yo'q (ro'yxatdan o'tish, taklifni qabul qilish, yangi parol);
    parolni ko'rsatish (ko'z) tugmasi yo'q. *(foydalanuvchi talabi)*
A2. Bo'sh maydonda brauzerning o'z xabari chiqadi ("Please fill out this field.") — brauzer tiliga bog'liq; o'zimizning o'zbekcha xabar kerak.
A3. Server xatosi xom inglizcha chiqadi: "Too Many Requests" (email tasdiqlash).
A4. Namuna matnlar inglizcha: "Alex Thompson", "alex@b2b-crm.uz"; "Moliya va Invoicing" — aralash til.
A5. Nom bir xil emas: "B2B CRM OS", "B2B CRM Tizimi", ichkarida "B2B CRM Enterprise".
A6. Taklif sahifasi qaysi korxona taklif qilganini va qaysi email uchunligini ko'rsatmaydi.
A7. Yorug' mavzuda asosiy tugma (och ko'k ustida och yozuv) kontrasti past.
A8. Kirmagan holatda ortiqcha 401 so'rovlar (zararsiz).
Telefon ko'rinishi yaxshi.

## Yangi imkoniyat (foydalanuvchi talabi)
B1. Taklif orqali kirgan foydalanuvchi faqat o'sha korxonaning xodimi bo'lib qoladi, o'z korxonasini ocha olmaydi.
    Backend'da bir nechta korxona a'zoligi va almashtirish (`/auth/switch-org`) bor, lekin mavjud foydalanuvchi uchun
    yangi korxona yaratish yo'q (`/auth/register` faqat yangi email bilan ishlaydi).
    Kerak: foydalanuvchi menyusida "Yangi korxona yaratish" → u yangi korxonaning egasi (Owner) bo'ladi, korxonalar orasida almashadi.

## Tekshirilmagan
"Tez orada" ostidagi 13 namuna sahifa, platforma admin paneli, drag-and-drop.
