# CRM — UAT ssenariysi

**Manzil:** ofisda `https://192.168.0.118` · Tailscale orqali `https://fedora.tail8a8e0c.ts.net`
**Sinov pochtasi:** `http://127.0.0.1:8026` (faqat server kompyuterida). Barcha xatlar shu yerga tushadi.
**Natija belgisi:** ✅ o'tdi · ❌ xato · ⏭ o'tkazildi

## 0. Boshlashdan oldin o'qing

Quyidagilar hozircha yo'q, xato sifatida yozilmaydi: hujjat faylini yuklash (hujjat faqat nom bilan, mijoz yoki bitim ichidan), "Tez orada" bo'limlari, haqiqiy email, AI uchun Gemini kaliti.

## 1. Tayyorgarlik

Ishtirokchilar (har biriga alohida brauzer profili yoki qurilma):

| Belgi | Rol | Jamoa |
|---|---|---|
| OWN | Owner (ro'yxatdan o'tgan odam) | — |
| MEN | Manager | Savdo |
| S1 | Sotuvchi | Savdo |
| S2 | Sotuvchi | jamoasiz |
| BUX | Buxgalter | — |
| KUZ | Kuzatuvchi | — |

Birinchi kirishda brauzer sertifikat haqida ogohlantiradi — davom eting.

## A. Ro'yxatdan o'tish va kirish

| ID | Qadam | Kutilgan natija | Natija |
|---|---|---|---|
| A1 | OWN: "Ro'yxatdan o'tish", korxona nomi, parol 10+ belgi | "Emailni tasdiqlang" xabari; sinov pochtasida xat | |
| A2 | Tasdiqlashdan oldin kirib ko'ring | Kirish rad etiladi | |
| A3 | Xatdagi havolani oching, keyin kiring | Boshqaruv paneli ochiladi | |
| A4 | 9 belgili parol bilan ro'yxatdan o'ting | Rad etiladi | |
| A5 | "Parolni unutdingizmi?" → xatdagi havola → yangi parol | Yangi parol ishlaydi, eskisi ishlamaydi | |
| A6 | KUZ hisobida 5 marta noto'g'ri parol, keyin to'g'risi | 15 daqiqaga kirib bo'lmaydi | |
| A7 | Sozlamalar → Xavfsizlik: ikki bosqichli kirishni yoqing | Chiqib kirganda 6 xonali kod so'raladi | |
| A8 | Boshqa qurilmadan kiring, keyin shu sessiyani bekor qiling | O'sha qurilma tizimdan chiqadi | |

## B. Korxona sozlamalari (OWN, Sozlamalar → Korxona va Savdo varonkalari)

| ID | Qadam | Kutilgan natija | Natija |
|---|---|---|---|
| B1 | Asosiy valyuta: UZS | Summalar "so'm" bilan | |
| B2 | Sozlamalar → Jamoalar: "Savdo" jamoasi | Ro'yxatda ko'rinadi | |
| B3 | Savdo varonkalari: yangi bosqich qo'shing, tartibini o'zgartiring | Savdo doskasida shu tartibda | |
| B4 | Yangi yo'qotish sababi qo'shing | Bitim yo'qotilganda tanlash mumkin | |

## C. A'zolar va rollar

| ID | Qadam | Kutilgan natija | Natija |
|---|---|---|---|
| C1 | A'zolar: MEN, S1, S2, BUX, KUZ ni taklif qiling | Har biriga xat (sinov pochtasida) | |
| C2 | Har biri havola orqali qo'shiladi (havolani OWN yuboradi) | A'zolar ro'yxatida to'g'ri rol bilan | |
| C3 | MEN va S1 ni "Savdo" jamoasiga biriktiring | Jamoa ustunida ko'rinadi | |
| C4 | Ishlatilgan taklif havolasini qayta oching | Rad etiladi | |
| C5 | Rollar: maxsus rol (faqat mijozlarni ko'rish, "O'ziniki") yarating, KUZ ga bering, keyin qaytaring | KUZ menyuda faqat ruxsat etilganini ko'radi/ocha oladi | |

## D. Mijozlar

| ID | Kim | Qadam | Kutilgan natija | Natija |
|---|---|---|---|---|
| D1 | S1 | Mijoz "Alfa" qo'shing (qiymat 5 000 000 UZS) | Ro'yxatda | |
| D2 | S1 | Xuddi shu email bilan yana mijoz | "Allaqachon mavjud" xatosi | |
| D3 | S1 | "Alfa" ni tahrirlang | O'zgarish saqlanadi, "Faoliyat va tarix" da yoziladi | |
| D4 | S1 | Izoh, qo'ng'iroq, uchrashuv qo'shing; izohni tahrirlang | Lentada ko'rinadi, "tahrirlangan" belgisi, eski matnni ko'rish mumkin | |
| D5 | S1 | Mijoz ichida vazifa va hujjat (nomi bilan) qo'shing | Tegishli tab'da | |
| D6 | S2 | "Beta" mijozini qo'shing; Mijozlar ro'yxatini oching | Faqat "Beta" ko'rinadi, "Alfa" yo'q | |
| D7 | MEN | Mijozlar ro'yxati | "Alfa" ko'rinadi, "Beta" ko'rinmaydi (jamoasida emas) | |
| D8 | S2 | "Alfa" sahifasi manzilini (S1 dan nusxalab) oching | Ochilmaydi ("topilmadi") | |
| D9 | MEN | "Alfa" mas'ulini o'ziga o'tkazing | S1 endi ko'rmaydi; tarixda ismlar bilan | |
| D10 | S1 | O'z mijozining mas'ulini almashtirishga urining | Rad etiladi | |
| D11 | OWN | Mijozni o'chiring | Ro'yxatdan yo'qoladi | |

## E. Bitimlar

| ID | Kim | Qadam | Kutilgan natija | Natija |
|---|---|---|---|---|
| E1 | S1 | Bitim: 2 000 000 UZS, mijoz va yopilish sanasi bilan | Birinchi bosqichda, ustun jami oshadi | |
| E2 | S1 | Kartani keyingi bosqichlarga suring, izoh yozing | Tarixda bosqich, vaqt, ism, izoh | |
| E3 | S1 | "Yo'qotildi" ga sababsiz o'tkazishga urining | Sabab talab qilinadi | |
| E4 | S1 | Boshqa bitimni "Yutildi" ga o'tkazing | Boshqaruv panelida yutuq va eng yaxshi xodim yangilanadi | |
| E5 | MEN | Bitim mas'ulini S1 ga o'tkazing | S1 da qo'ng'iroqcha va sinov pochtasida xat | |
| E6 | S1 | Qo'ng'iroqchadagi bildirishnomani bosing | Bitim ochiladi, "o'qildi" bo'ladi | |
| E7 | MEN | Savdo → Hisobot (varonka) | Sonlar doskaga mos | |
| E8 | S1 | Bitim ichida "AI" tab | Bal ko'rinadi; AI xulosa so'ralsa "kalit sozlanmagan" xabari | |

## F. Vazifalar

| ID | Qadam | Kutilgan natija | Natija |
|---|---|---|---|
| F1 | S1: muddati bugun bo'lgan vazifa yarating | Panelda "bugungi vazifalar" da | |
| F2 | Holatini "Jarayonda" → "Bajarildi" qiling | Doskada ko'chadi, panel foizi o'zgaradi | |
| F3 | Doska/ro'yxat ko'rinishi va qidiruv | To'g'ri filtrlaydi | |

## G. Valyuta va kurslar (OWN)

Asosiy valyuta UZS. Tartib bilan bajaring.

| ID | Qadam | Kutilgan natija | Natija |
|---|---|---|---|
| G1 | Hozirgi ochiq bitimlar jamini yozib oling (**J**) | — | |
| G2 | 1 000 **USD** bitim yarating | Kartada "$"; tepada "kurs kiritilmagan" ogohlantirishi; jami **J** o'zgarmaydi | |
| G3 | Ogohlantirishdagi havola → kurs: 1 USD = 12 000, bugun | Ogohlantirish yo'qoladi; jami **J + 12 000 000** | |
| G4 | Shu kursni 12 100 ga o'zgartiring, keyin 12 000 ga qaytaring | Bugungi kursni tuzatish mumkin | |
| G5 | Kechagi sanaga EUR kursi kiriting, keyin uni o'zgartirishga urining | Birinchi kiritish mumkin; o'zgartirish rad etiladi, o'chirish tugmasi yo'q | |
| G6 | USD bitimni "Yutildi" qiling, so'ng bugungi USD kursini 13 000 qiling | Yutilgan summa 12 000 000 bo'lib qoladi | |
| G7 | "Markaziy bank kursi" ni yoqing, 2 daqiqa kutib sahifani yangilang | "MB" belgili kurslar paydo bo'ladi; qo'lda kiritilgani o'zgarmaydi (internet kerak) | |
| G8 | S1: Sozlamalarda kurs kiritishga urining | Forma yo'q yoki rad etiladi | |

## H. QQS va hisob-faktura

Oldin OWN Ombor bo'limida narxi 100 000 UZS mahsulot qo'shsin (N1).

| ID | Kim | Qadam | Kutilgan natija | Natija |
|---|---|---|---|---|
| H1 | OWN | QQS: "Narx ustiga", 12% | Saqlanadi | |
| H2 | BUX | Narxi 100 000 UZS mahsulotdan 1 dona faktura | QQS 12 000, jami 112 000 | |
| H3 | OWN, BUX | QQS: "Narx ichida"; yangi faktura | Jami 100 000, shu jumladan QQS 10 714,29 | |
| H4 | BUX | Bitta fakturada "QQSsiz" tanlang | Jami 100 000, QQS qatori yo'q | |
| H5 | BUX | H2 fakturasini oching | Sozlama o'zgargan bo'lsa ham 112 000 | |
| H6 | BUX | Fakturani "to'langan" qiling | Jami daromad va panel yangilanadi | |
| H7 | S1 | Moliya sahifasida faktura yaratishga urining | Yaratish tugmasi yo'q | |

## I. Huquqlar (salbiy sinovlar)

| ID | Kim | Qadam | Kutilgan natija | Natija |
|---|---|---|---|---|
| I1 | KUZ | Mijoz yoki bitim yaratishga urining | Yaratish tugmasi yo'q | |
| I2 | KUZ | Bitimni boshqa bosqichga suring | Karta surilmaydi | |
| I3 | BUX | Lidlar va Vazifalarni oching | Ma'lumot ko'rinmaydi | |
| I4 | S1 | Sozlamalarda a'zo taklif qilish, rol o'zgartirish | Imkon yo'q | |
| I5 | OWN | S2 ni korxonadan chiqaring | S2 sahifani yangilaganda "Siz bu korxonaga a'zo emassiz" xabari | |

## J. Chat

| ID | Qadam | Kutilgan natija | Natija |
|---|---|---|---|
| J1 | S1 → MEN shaxsiy xabar | MEN sahifani yangilamasdan oladi | |
| J2 | MEN ochadi | S1 da "O'qildi" | |
| J3 | Guruh yarating (S1, MEN, BUX) | Uchalasi ko'radi, boshqalar yo'q | |
| J4 | Xabarni tahrirlang va o'chiring | "tahrirlangan" / "Xabar o'chirildi" | |
| J5 | OWN (suhbatda yo'q) chatni oching | S1–MEN suhbati ko'rinmaydi | |

## K. Hisobot, panel, audit

| ID | Qadam | Kutilgan natija | Natija |
|---|---|---|---|
| K1 | Hisobotlar: joriy oyga savdo rejasi kiriting (OWN) | Grafikda reja chiziladi | |
| K2 | CSV yuklab oling va Excelda oching | Ustunlar va o'zbekcha harflar to'g'ri | |
| K3 | "PDF" (chop etish) | Chop etish oynasi, sahifa o'qiladi | |
| K4 | S1 hisobot va panelni ochadi | Faqat o'z raqamlari; korxona rejasi yo'q | |
| K5 | BI analitika va prognoz | Raqamlar kiritilgan ma'lumotga mos | |
| K6 | Audit jurnali (OWN) | Yuqoridagi amallar ism va vaqt bilan | |

## L. Til, ko'rinish, qurilma

| ID | Qadam | Kutilgan natija | Natija |
|---|---|---|---|
| L1 | Tilni ЎЗ, RU, EN ga almashtiring, asosiy sahifalarni aylaning | Tarjimasiz yoki buzilgan matn yo'q | |
| L2 | Yorug'/qorong'i mavzu | Matn o'qiladi | |
| L3 | Telefondan kiring | Menyu va jadvallar ishlatsa bo'ladi | |

## M. Server (faqat OWN/administrator, `deploy/` papkasida)

| ID | Qadam | Kutilgan natija | Natija |
|---|---|---|---|
| M1 | Kompyuterni qayta yoqing | Sayt o'zi ochiladi (bo'lmasa `docker compose -f compose.uat.yml --profile mailpit up -d`) | |
| M2 | `./smoke.sh https://192.168.0.118` | Hammasi OK | |
| M3 | `backups/` ni tekshiring | Bugungi zaxira bor | |
| M4 | Sinov oxirida: yozuv qo'shing, `./restore.sh backups/<fayl> --yes` (**joriy ma'lumot o'rniga zaxira keladi**) | Zaxiradan keyingi yozuv yo'q, qolgani joyida | |

## N. Mahsulot, lid, tasdiqlash, xodim

| ID | Kim | Qadam | Kutilgan natija | Natija |
|---|---|---|---|---|
| N1 | OWN | Ombor → "Mahsulot qo'shish" (narx 100 000 UZS) | Ro'yxatda; tahrirlash mumkin | |
| N2 | OWN | Xuddi shu SKU bilan yana mahsulot | "Allaqachon mavjud" xatosi | |
| N3 | S1 | Lidlar → "Lid qo'shish" | "Yangi" ustunida | |
| N4 | S1 | Lidni tahrirlang: holat "Taklif yuborildi", ball 60 | Doskada ko'chadi | |
| N5 | S1 | "Mijozga aylantirish", bitim nomi va summa bilan | Bitim ochiladi; Mijozlarda yangi mijoz; lid "Mijozga aylangan" | |
| N6 | S1 | Bitimni tahrirlang (nom, summa, mijoz, sana) | Saqlanadi, tarixda yoziladi | |
| N7 | OWN | Bitimni o'chiring | Doskadan yo'qoladi | |
| N8 | MEN | Vazifa yarating, ijrochi S1; keyin sarlavhani bosib tahrirlang | S1 da ko'rinadi, bildirishnoma keladi | |
| N9 | S1 | Tasdiqlar → "Yangi so'rov" | "Kutilmoqda" holatida; o'zida tasdiqlash tugmasi yo'q | |
| N10 | MEN | Shu so'rovni tasdiqlang | Holat "Tasdiqlandi" | |
| N11 | OWN | HR → "Xodim qo'shish", keyin tahrirlang | Ro'yxatda | |
| N12 | OWN | Moliya va Audit sahifalarida "Eksport" | CSV fayl yuklanadi | |

## Xato yozish tartibi

Har ❌ uchun: **ID**, kim (rol), nima qildingiz, nima kutdingiz, nima bo'ldi, vaqt, skrinshot.

| Daraja | Ma'nosi |
|---|---|
| 1 — to'suvchi | Ish davom etmaydi, ma'lumot yo'qoladi yoki begona ma'lumot ko'rinadi |
| 2 — jiddiy | Funksiya noto'g'ri ishlaydi, aylanma yo'l bor |
| 3 — mayda | Ko'rinish, matn, qulaylik |

## Qabul qilish sharti

- 1-darajali xato yo'q; 2-darajalilar tuzatilgan yoki muddati kelishilgan.
- D, E, I, J bo'limlaridagi huquq sinovlari to'liq o'tgan.
- H va N bo'limlari o'tgan.

Sinovchi: ______________  Sana: ______________  Qaror: ☐ qabul qilindi ☐ qayta sinov
