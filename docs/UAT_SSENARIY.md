# CRM — UAT ssenariysi

**Manzil:** ofisda `https://192.168.0.118` (yoki UAT kompyuterining o'zida `https://localhost`) · Tailscale orqali `https://fedora.tail8a8e0c.ts.net`
**Sinov pochtasi:** `http://127.0.0.1:8026` (faqat server kompyuterida). Barcha xatlar shu yerga tushadi.
**Natija belgisi:** ✅ o'tdi · ❌ xato · ⏭ o'tkazildi

## 0. Boshlashdan oldin o'qing

Quyidagilar hozircha yo'q, xato sifatida yozilmaydi: hujjat faylini yuklash (hujjat faqat nom bilan, mijoz yoki bitim ichidan), "Tez orada" bo'limlari, haqiqiy email, AI uchun Gemini kaliti.

O–W bo'limlari (2026-12 yangiliklari) uchun: tashqi hisob talab qiladigan qadamlar (Telegram bot, Eskiz SMS, AI kaliti, Payme/Click,
Didox, ochiq domen) hisob/kalit bo'lmasa **⏭** bilan belgilanadi — xato emas. Ular **[tashqi]** deb belgilangan.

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
| M2 | `./smoke.sh <sayt manzili>` (UAT'ning `PUBLIC_URL`'i, masalan `https://localhost:8453`) | Hammasi OK; "sertifikat ishonchli" OGOH bo'lishi normal (ichki sertifikat) | |
| M3 | `backups/` ni tekshiring, keyin `./restore-drill.sh backups/<bugungi fayl>` | Bugungi zaxira bor, fayllar faqat egasiga ochiq (`-rw-------`); mashq oxirida "MASHQ OK" (ishlayotgan bazaga tegmaydi) | |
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

## O. Ombor rejimi va xizmatlar (OWN, Sozlamalar → Korxona, Ombor)

| ID | Kim | Qadam | Kutilgan natija | Natija |
|---|---|---|---|---|
| O1 | OWN | Ombor rejimi: "CRM'da", qoldiq faktura chiqarilganda kamaysin, manfiyga ruxsat yo'q | Saqlanadi, tarixda yoziladi | |
| O2 | OWN | Qoldig'i 5 ta tovarga 6 ta bilan faktura | "Omborda yetarli emas" xabari, faktura yaratilmaydi | |
| O3 | OWN | Shu tovarga 2 ta bilan faktura, keyin fakturani o'chiring | Qoldiq 3 → yana 5; "Qoldiq harakati"da ikkala yozuv | |
| O4 | OWN | Ombor → mahsulot qo'shish, Turi "Xizmat" (qoldiqsiz) | Ro'yxatda "Xizmat" belgisi, qoldiq "—" | |
| O5 | OWN | Xizmatni 10 ta bilan fakturaga qo'shing | Faktura chiqadi, qoldiq so'ralmaydi | |
| O6 | OWN | Rejim "Tashqi tizim" → mahsulot oynasini oching | Qoldiq maydoni o'chiq, izoh ko'rinadi; keyin rejimni qaytaring | |

## P. Tarif (OWN, Sozlamalar → Tarif)

| ID | Kim | Qadam | Kutilgan natija | Natija |
|---|---|---|---|---|
| P1 | OWN | Yangi korxona oching (ro'yxatdan o'tish) | 14 kunlik sinov, Biznes imkoniyatlari | |
| P2 | OWN | Tarif bo'limini oching | Limitlar va ishlatilgani ko'rinadi; narx belgilanmagan bo'lsa "onlayn to'lov hali ulanmagan" | |
| P3 | OWN | (administrator sinov muddatini tugatadi) | "Bepul" tarif, banner; qulflangan bo'limlarda tushuntirish; ma'lumotlar saqlangan | |

## Q. Integratsiyalar, API va webhook (OWN, Integratsiyalar, Dasturchilar (API))

| ID | Kim | Qadam | Kutilgan natija | Natija |
|---|---|---|---|---|
| Q1 | OWN | Integratsiyalar sahifasi | Katalog: ulangan / mavjud / rejada; Marketplace bo'limi joyida | |
| Q2 | OWN | API kalit yarating | Kalit faqat bir marta ko'rinadi | |
| Q3 | OWN | Webhook qo'shing (masalan webhook.site manzili) [tashqi], "lead.created" | Yangi lid → manzilga imzolangan so'rov keladi | |
| Q4 | OWN | Webhook manzili sifatida `https://192.168.1.1/x` | Rad etiladi (ichki tarmoq) | |
| Q5 | S1 | Integratsiyalar sahifasini oching | Ulash/o'chirish tugmalari yo'q (huquq yo'q) | |

## R. AI — korxonaning o'z kaliti (OWN, Integratsiyalar → AI)

| ID | Kim | Qadam | Kutilgan natija | Natija |
|---|---|---|---|---|
| R1 | OWN | Gemini / OpenAI / Claude kalitini kiriting, "Tekshirish" [tashqi] | "Ishlayapti" yoki tushunarli xato | |
| R2 | OWN | Mijoz kartasida AI tahlili | Javob o'zbekcha; kalit noto'g'ri bo'lsa tushunarli xabar | |

## S. Lid manbalari (OWN, Lid manbalari)

| ID | Kim | Qadam | Kutilgan natija | Natija |
|---|---|---|---|---|
| S1 | OWN | Sayt formasi yarating, kodini oching | Joylashtirish kodi va manzil ko'rinadi | |
| S2 | — | Forma manziliga `?utm_source=google&utm_campaign=qish` bilan lid yuboring | Lid "Yangi", manba va UTM yozilgan; dublikat email qayta lid yaratmaydi | |
| S3 | OWN | Hisobot: shu oyga reklama xarajatini kiriting | Manba bo'yicha lidlar, konversiya, lid narxi | |
| S4 | OWN | Telegram bot ulang [tashqi, ochiq domen kerak] | Botga yozilgan xabar lidga aylanadi | |

## T. IP telefoniya (OWN, Integratsiyalar → IP telefoniya, Qo'ng'iroqlar)

| ID | Kim | Qadam | Kutilgan natija | Natija |
|---|---|---|---|---|
| T1 | OWN | Telefoniyani yoqing, saqlang, "Manzilni ko'rsatish"; o'zingizga ichki raqam 101 | Webhook manzili ko'rinadi, raqam saqlanadi | |
| T2 | OWN | Webhookga `ringing` hodisasi (mijozning raqami bilan) yuboring — administrator `curl` bilan | 1–2 soniyada o'ng pastda qo'ng'iroq oynasi, mijoz nomi va havola | |
| T3 | OWN | `missed` hodisasi | Oyna yo'qoladi; Qo'ng'iroqlarda "javobsiz"; "Qayta qo'ng'iroq qiling" vazifasi | |
| T4 | OWN | Notanish raqamdan `ringing` | "Yangi lid yaratildi" | |
| T5 | OWN | "3CX shablonini yuklab olish" | `crm-3cx-template.xml` yuklanadi | |
| T6 | OWN | 3CX: Integrations → CRM → shablonni yuklang; mijoz raqamidan qo'ng'iroq [tashqi, 3CX kerak] | 3CX oynasida mijoz nomi; havola CRM kartasini ochadi | |
| T7 | OWN | T6 qo'ng'irog'ini tugating | Qo'ng'iroqlar jurnalida va mijoz tarixida yozuv | |
| T8 | S1 | Qo'ng'iroqlar sahifasi | Faqat o'z qo'ng'iroqlari | |
| T9 | OWN | Soat 00:00–05:00 orasida qilingan qo'ng'iroq | Ro'yxatda "bugun" ichida ko'rinadi | |

## U. Import, avtomatika, bildirishnomalar

| ID | Kim | Qadam | Kutilgan natija | Natija |
|---|---|---|---|---|
| U1 | OWN | Mijozlar → "Fayldan import": Excel (10 qator, 2 tasi takror email) | Avval sinov natijasi: 8 yangi, 2 takror; tasdiqlagach qo'shiladi | |
| U2 | OWN | Noto'g'ri email bor qator | Qator raqami bilan xato ko'rsatiladi | |
| U3 | OWN | Sozlamalar → Avtomatika → "Yangi qoida": hodisa "yangi lid", amal "vazifa" | Yangi lid kelganda egasiga vazifa; qoidada bajarilish jurnali | |
| U4 | OWN | "Bitim yutildi → bildirishnoma" | Bildirishnoma keladi | |
| U5 | OWN | Sozlamalar → Bildirishnomalar → Telegram ulash [tashqi, bot kerak] | Shaxsiy Telegramga xabarlar | |
| U6 | OWN | Avtomatika: SMS amali [tashqi, Eskiz kerak] | SMS yuboriladi yoki tushunarli xato | |

## V. E-faktura (OWN, BUX)

| ID | Kim | Qadam | Kutilgan natija | Natija |
|---|---|---|---|---|
| V1 | OWN | Sozlamalar → Korxona → Rekvizitlar: STIR 5 raqam | "9 ta raqam bo'lishi kerak" | |
| V2 | OWN | To'g'ri rekvizitlar, mijozga STIR, mahsulotga MXIK kodi | Saqlanadi | |
| V3 | BUX | Moliya → faktura → "E-faktura" | Tekshiruv ro'yxati (nimasi yetishmaydi), QQS bilan qatorlar | |
| V4 | BUX | Hammasi to'liq bo'lsa: "Qoralama yaratish" → "Yuborildi deb belgilash" → "JSON yuklab olish" | Holat "Yuborilgan"; fayl yuklanadi | |
| V5 | S1 | E-faktura oynasi | Holatni o'zgartira olmaydi | |

## W. Obuna to'lovi va platforma (OWN, platforma administratori)

| ID | Kim | Qadam | Kutilgan natija | Natija |
|---|---|---|---|---|
| W1 | Admin | 2FA'siz platforma sahifasi (`/platform`) | "2FA majburiy" xabari | |
| W2 | Admin | 2FA bilan: Korxonalar, Tariflar, Tizim holati, Jurnal | Hisoblagichlar; korxona ichidagi ma'lumot ko'rinmaydi | |
| W3 | Admin | Tarifga narx qo'ying | Korxona Tarif bo'limida onlayn to'lov shakli chiqadi | |
| W4 | Admin | Korxona tarifini qo'lda o'zgartiring | Darhol amal qiladi; platforma jurnalida yozuv | |
| W5 | OWN | Payme/Click orqali to'lov [tashqi, merchant kerak] | To'lovdan keyin "To'langan muddat" uzayadi | |
| W6 | OWN | Biznes → Bepul (W4 orqali), webhook bor korxonada yangi lid | Webhook yuborilmaydi; qayta Biznes — yana yuboriladi | |
| W7 | S1 | `/platform` | "Ruxsat yo'q" | |

## X. Interfeys yangilanishi (2026-12-27, `feat/frontend-polish`)

Har bir qadamni **yorug'** va **qorong'i** mavzuda, kompyuterda va telefonda (yoki brauzer oynasini 390px gacha toraytirib) tekshiring.
Mavzu: Sozlamalar → Ko'rinish. Til: yuqoridagi UZ/RU/EN.

**Yorug' mavzu va o'qilishi**

| ID | Kim | Qadam | Kutilgan natija | Natija |
|---|---|---|---|---|
| X1 | OWN | Yorug' mavzuda barcha bo'limlarni aylanib chiqing (modal oynalar, AI paneli, menyular ham) | Qora "yamoqlar" yo'q; barcha matn o'qiladi | |
| X2 | OWN | Qorong'i mavzuda Faollik, Lidlar, Vazifalar (bo'sh ustun), Sozlamalar | Kulrang (ikkinchi darajali) matnlar ham aniq o'qiladi; 11px dan kichik yozuv yo'q | |
| X3 | OWN | Bitim sahifasi, rasmli fonda: tablar, "Tahrirlash"/"O'chirish", valyuta ogohlantirishi | Fon rasmi ustida ham o'qiladi | |

**Kirish va ro'yxatdan o'tish**

| ID | Kim | Qadam | Kutilgan natija | Natija |
|---|---|---|---|---|
| X4 | yangi | Ro'yxatdan o'tish: parol va "Parolni takrorlang" har xil | Shu maydon ostida o'zbekcha xato; forma yuborilmaydi | |
| X5 | yangi | Ko'z belgisi bilan parolni ko'rsating/yashiring | Ishlaydi; namuna matnlar o'zbekcha | |
| X6 | — | Taklif havolasini oching (hali kirmasdan) | Qaysi korxona taklif qilgani va email (yashirilgan) ko'rinadi | |
| X7 | OWN | Sozlamalar → Xavfsizlik: parolni almashtiring (2FA yoqilgan bo'lsa kod ham so'raladi) | Boshqa qurilmalardagi sessiyalar yopiladi, xat keladi | |
| X8 | — | Kirish sahifasida bir daqiqa ichida 11 marta urinish (har safar boshqa, mavjud bo'lmagan email bilan) | Tanlangan tilda "juda ko'p urinish" xabari (inglizcha "Too Many Requests" emas) | |

**O'z korxonasini ochish**

| ID | Kim | Qadam | Kutilgan natija | Natija |
|---|---|---|---|---|
| X9 | S1 | Foydalanuvchi menyusi → "Yangi korxona yaratish" | Yangi korxona ochiladi, S1 uning egasi; Bepul tarif | |
| X10 | S1 | Yangi korxonada mijoz qo'shing, keyin eski korxonaga o'ting | Eski korxonada bu mijoz ko'rinmaydi va aksincha | |
| X11 | S1 | Yana 2 ta korxona oching (jami o'zi egasi bo'lgan 3 ta), keyin 4-sini | 4-si: "Korxonalar soni chegarasi to'lgan" | |
| X12 | OWN | S1 ga korxona egaligini o'tkazishga urining (S1 da allaqachon 3 ta) | Rad etiladi: chegara to'lgan | |
| X13 | Admin | Platforma → Sozlamalar: chegarani 4 qiling | S1 endi 4-korxonani ocha oladi | |
| X14 | — | Korxona almashtirilganda ochiq sahifa | Eski korxona ma'lumoti bir lahza ham ko'rinmaydi | |

**Mazmun**

| ID | Kim | Qadam | Kutilgan natija | Natija |
|---|---|---|---|---|
| X15 | OWN | Faollik markazi va Audit jurnali | Tafsilot matn bilan: "Maydonlar: Sarlavha, Muhimlik…", "Muzokara → Yutildi"; xom JSON va ID yo'q | |
| X16 | KUZ | Menyu va `/activity` manzili (Kuzatuvchida audit huquqi yo'q) | "Faollik" menyuda yo'q; manzil bilan ochilsa — "Bu bo'limga ruxsatingiz yo'q" (xato xabari emas) | |
| X17 | OWN | Bosh sahifa: "AI yordamchi" kartasi → "AI bilan gaplashish" | AI oynasi ochiladi; karta o'ng pastdagi AI tugmasini to'smaydi; "NAMUNA" yozuvi yo'q | |
| X18 | OWN | Tilni RU/EN ga almashtiring: Savdo (bosqichlar), AI markazi (imkoniyatlar), Sozlamalar → A'zolar (rollar) | Standart nomlar shu tilda ("Переговоры", "Владелец"); o'zingiz o'zgartirgan nomlar o'zgarishsiz | |
| X19 | OWN | Ctrl+K | "Lid qo'shish" (Lead emas) | |

**Telefon**

| ID | Kim | Qadam | Kutilgan natija | Natija |
|---|---|---|---|---|
| X20 | OWN | Kursi kiritilmagan valyuta bor holatda Savdo va Faollik | Ogohlantirish faqat pul ko'rsatiladigan sahifalarda; ✕ bilan yopiladi va sahifa almashsa qaytib chiqmaydi | |
| X21 | OWN | Bitim sahifasi (telefon) | Sarlavha ixcham; bosqich nomlari ustma-ust tushmaydi; tablar bir qatorda, yon tomonga suriladi | |
| X22 | OWN | Mijoz sahifasi (telefon) | Uzun ID ko'rinmaydi | |
| X23 | OWN | Sozlamalar (telefon) | Uzun menyu o'rniga bitta tanlash ro'yxati; planshetda — ixcham tugmalar | |
| X24 | OWN | Bildirishnomalar (qo'ng'iroqcha) | Oyna to'q, orqasidagi matn ko'rinmaydi | |

**Sana**

| ID | Kim | Qadam | Kutilgan natija | Natija |
|---|---|---|---|---|
| X25 | OWN | Bitimni tahrirlash → sana maydoniga `15012027` yozing | O'zi `15.01.2027` bo'ladi; saqlangach sarlavhada 15.01.2027 | |
| X26 | OWN | Sana maydoniga `31.02.2027` | Qizil chegara, "Saqlash" rad etiladi va sabab ko'rsatiladi | |
| X27 | OWN | Kalendar belgisi | Brauzer kalendari ochiladi, tanlangan sana `kk.oo.yyyy` ko'rinishida tushadi | |
| X28 | OWN | EN tilida Faollik va Qo'ng'iroqlar filtri | Sanalar ham `dd.mm.yyyy` (masalan, 27.12.2026, 14:15) | |

**Egalikni topshirish (xavfsizlik)** — sinov uchun alohida korxona egasi bilan bajaring: X29 hisobni 15 daqiqaga qulflaydi

| ID | Kim | Qadam | Kutilgan natija | Natija |
|---|---|---|---|---|
| X29 | OWN | Sozlamalar → Korxona → "Egalikni topshirish": a'zoni tanlab, 5 marta noto'g'ri parol | Har safar "Parol yoki kod noto'g'ri"; 6-marta to'g'ri parol bilan ham rad etiladi, chiqib qayta kirib ham bo'lmaydi (15 daqiqa) | |
| X30 | OWN | 2FA yoqilgan egada shu oyna | Parol yonida kod maydoni chiqadi; kodsiz tugma faol emas, noto'g'ri kod rad etiladi, to'g'ri kod (yoki tiklash kodi) bilan topshiriladi | |

## Y. UAT hisoboti (2026-12-27) bo'yicha tuzatishlar — qayta sinov

Avvalgi hisobotdagi xatolar (N9, N10, I5, X3, X15, X16, C5, E8) yuqoridagi o'z qadamlarida qayta tekshiriladi. Quyida — hisobotdagi kuzatuvlar uchun qo'shimcha qadamlar.

| ID | Kim | Qadam | Kutilgan natija | Natija |
|---|---|---|---|---|
| Y1 | OWN | Mijoz kartasi → "Tahrirlash": nom, kompaniya, holat, summani o'zgartiring | Oyna ochiladi, saqlangach kartada yangi qiymatlar; "Faoliyat va tarix"da eski → yangi | |
| Y2 | S1 | Mijoz kartasi | "Tahrirlash" faqat o'z mijozida (yozish huquqi bor joyda) ko'rinadi | |
| Y3 | OWN | Bitimda mijozni boshqasiga almashtiring → "Faoliyat va tarix" | Mijoz ID emas, nomi chiqadi va bosilsa mijoz kartasi ochiladi | |
| Y4 | OWN | Avtomatika "lid yaratilganda vazifa" → lid yarating → Vazifalar | Tavsifda "/leads/…" emas, lid nomi (havola) chiqadi; RU tilida "Автоматизация" / "Лид" | |
| Y5 | OWN | Mijoz/lid/bitim kartasida "Mas'ul" ro'yxati | Buxgalter va Kuzatuvchi ro'yxatda yo'q; Sotuvchi/Menejer/Admin bor | |
| Y6 | OWN | Ombor → "Mahsulot qo'shish" → Turi: Xizmat | "Qoldiq" maydoni yo'qoladi, xizmat qoldiqsiz saqlanadi; Turi: Tovar — maydon qaytadi | |
| Y7 | OWN | Moliya → "Eksport qilish" (CSV), Hisobotlar → CSV eksportlar | Holat "To'langan/To'lanmagan" (tanlangan tilda), sana kk.oo.yyyy, vaqt kk.oo.yyyy, ss:dd — "Paid", "2026-12-27T…" yo'q | |
| Y8 | OWN | Muddati keyingi oyga to'lanmagan faktura yarating → Moliya → "Pul oqimi" | Grafikda 8 oy (5 o'tgan, joriy, keyingi 2); kutilayotgan (sariq) ustun faktura muddati oyida; muddati o'tganlar joriy oyda | |
| Y9 | OWN | UZ tilida mijoz/bitim oynasidagi valyuta ro'yxati | "USD — AQSH dollari", "RUB — Rossiya rubli" (ruscha nom yo'q); ЎЗ tilida kirillda | |
| Y10 | OWN | ЎЗ tilida yangi lid → Манба ro'yxati | "Телефон қўнғироғи" (lotinda qolmagan); RU — "Телефонный звонок" | |
| Y11 | OWN | RU tilida yon menyu (faol bo'lim qalin yoziladi) | Yozuvlar kesilmaydi ("Рабочий стол", "API и вебхуки") | |
| Y12 | OWN | Sozlamalar → Tarif (narxlar belgilanmagan yoki to'lov ulanmagan holat) | "Payme/Click orqali to'lang" izohi chiqmaydi, faqat "narx belgilanmagan / administratorga murojaat"; narxlar "50 000 so'm" ko'rinishida | |
| Y13 | OWN | Hisobotlar → "Reja" maydoni (reja kiritilgan oy) | Ichidagi ko'rsatma summa formatlangan ("20 000 000 so'm") | |
| Y14 | OWN | Mijozlar → Import → "UAT import U1.xlsx" | Sinov: 8 yaratiladi, 2 o'tkaziladi (takror email), hech narsa yozilmaydi; "Import qilish" → 8 ta qo'shiladi | |
| Y15 | OWN | Import → "UAT import U2.xlsx" | "3-qator: Email noto'g'ri: xato-email"; 1 yaratiladi, 1 xato | |

## Z. Profil (2026-12-27, `feat/profile`)

Profil: o'ng yuqoridagi ism → **Profil**. Rasm, ism va "O'zim haqimda" hamma korxonada bir xil; lavozim va telefon — har korxonada alohida.

| ID | Kim | Qadam | Kutilgan natija | ✅/❌ |
|---|---|---|---|---|
| Z1 | S1 | Menyu → Profil | `/profile` ochiladi: Asosiy, Shu korxonada, Email, Korxonalarim, Telegram, Xavfsizlik bo'limlari | |
| Z2 | S1 | "Rasm yuklash" → telefon/kompyuterdagi JPG yoki PNG | Kesish oynasi: surish, kattalashtirish (slayder, +/−, strelkalar); "Saqlash" → "Rasm yangilandi", sarlavhada rasm | |
| Z3 | S1 | 15 MB dan katta fayl yoki .txt / .pdf ni rasm deb tanlash | "Fayl juda katta" yoki "rasm emas" xabari; hech narsa yuklanmaydi | |
| Z4 | MEN | Sozlamalar → A'zolar, Vazifalar, Chat | S1 ning rasmi ko'rinadi (sahifa yangilangach) | |
| Z5 | S1 | "Olib tashlash" (rasm ostida) → tasdiqlash | Bosh harflarga qaytadi; MEN da ham rasm yo'qoladi | |
| Z6 | S1 | Ism va "O'zim haqimda" ni o'zgartirib saqlash | "Saqlandi"; sarlavhadagi ism yangilanadi; 500 belgidan ortig'ini yozib bo'lmaydi | |
| Z7 | S1 | "Shu korxonada": lavozim "Sotuv menejeri", telefon "abc" | Telefon xatosi ko'rinadi, saqlanmaydi | |
| Z8 | S1 | Telefon "+998 90 123 45 67" (yoki "(71) 200-00-00"), "ko'rsatish" belgisi **o'chiq**, saqlash | "Saqlandi" | |
| Z9 | S2 | A'zolar yoki vazifadagi S1 ismini bosish | Kartochka: rasm, ism, lavozim, rol, email; telefon o'rnida "Telefon yashirilgan"; "Qo'ng'iroq qilish" tugmasi yo'q | |
| Z10 | OWN | Xuddi shu kartochka | OWN telefonni ko'radi (Ega va Admin yashirilganini ham ko'radi) | |
| Z11 | S1 | "Telefonimni hamkasblarga ko'rsatish" ni yoqib saqlash; S2 kartochkani qayta ochadi | S2 telefonni ko'radi, "Qo'ng'iroq qilish" (tel:) tugmasi bor | |
| Z12 | S2 | Kartochkada "Chatda yozish" | Chat ochiladi, S1 bilan shaxsiy suhbat tanlangan (ikkinchi marta bosilsa yangi suhbat yaratilmaydi) | |
| Z13 | S1 | Ikkinchi korxonaga o'tib (agar a'zo bo'lsa) profilni ochish | Lavozim/telefon bo'sh yoki o'sha korxonaniki; rasm va ism o'sha | |
| Z14 | S1 | Email bo'limi: yangi email + **noto'g'ri** parol | "Parol yoki kod noto'g'ri"; xat ketmaydi | |
| Z15 | S1 | Yangi email + to'g'ri parol (2FA yoqilgan bo'lsa — kod ham) | Sariq "tasdiqlanishini kutmoqda" qatori; yangi manzilga havola, eski manzilga ogohlantirish xati keladi | |
| Z16 | S1 | Havolani ochish | Sahifa avtomatik o'zgartirmaydi — "Emailni tasdiqlash" tugmasi bosilgach "Email almashtirildi" | |
| Z17 | S1 | Chiqib, **yangi** email bilan kirish; eski email bilan kirishga urinish | Yangisi bilan kiradi; eskisi bilan kira olmaydi | |
| Z18 | S1 | Havolani qayta ochib tugmani bosish | "Havola yaroqsiz yoki muddati tugagan" | |
| Z19 | S1 | Yangi so'rov yuborib, havolani ochmasdan "Parolni unutdingizmi?" orqali parolni almashtirish, keyin havolani bosish | Havola yaroqsiz (parol almashgani uchun bekor bo'lgan) | |
| Z20 | S1 | Band emailga (masalan MEN ning emailiga) almashtirish | Ekranda farq yo'q ("kutmoqda"); MEN pochtasiga havola o'rniga "bu manzil band" xati — kimligi oshkor bo'lmaydi | |
| Z21 | S2 | Korxonalarim → "Chiqish" (OWN korxonasidan) → tasdiqlash | S2 korxonadan chiqadi; boshqa korxonasi bo'lsa o'shanga o'tadi, bo'lmasa "korxona yo'q" sahifasi; OWN A'zolar ro'yxatida S2 yo'q | |
| Z22 | OWN | Korxonalarim | O'z korxonasida "Chiqish" o'rniga "Egasi chiqa olmaydi: avval egalikni boshqaga topshiring" | |
| Z23 | — | Z1–Z12 ni **yorug'** va qorong'i mavzuda, telefon o'lchamida (≈375 px) | Matnlar o'qiladi, hech narsa ekrandan chiqib ketmaydi, kesish oynasi barmoq bilan ishlaydi | |
| Z24 | — | Z1, Z9 ni RU, EN, ЎЗ tillarida | Hamma yozuv tarjima qilingan, kalit nomlari ("pf.…") ko'rinmaydi | |

## AA. Chat: rasm, fayl, emoji, reaksiya, javob, so'rovnoma (2026-12-28, `feat/chat-media`)

Hammasi chat ichida. Sinov uchun **S1 ↔ MEN** shaxsiy suhbati va **S1, MEN, BUX** guruhi ishlatiladi.
Xavfsizlik sinovi uchun **EICAR** test fayli: Bloknotda quyidagi bitta qatorni yozib `eicar.txt` deb saqlang (bu haqiqiy virus emas —
barcha antiviruslar uni "test virusi" deb taniydi; kompyuteringiz antivirusi uni o'chirib yuborsa, o'sha ham normal):
`X5O!P%@AP[4\PZX54(P^)7CC)7}$EICAR-STANDARD-ANTIVIRUS-TEST-FILE!$H+H*`

| ID | Kim | Qadam | Kutilgan natija | ✅/❌ |
|---|---|---|---|---|
| AA1 | S1 | 📎 → telefon/kompyuterdan 3 ta rasm + 1 ta PDF, izoh yozib yuborish | Yuklanish foizi ko'rinadi; xabarda rasmlar to'r ko'rinishida, PDF nomi va hajmi bilan | |
| AA2 | MEN | Rasmni bosish | Katta ko'rinish: ← → (yoki barmoq bilan surish) bilan boshqa rasmlar, Esc/✕ yopadi, "Yuklab olish" ishlaydi | |
| AA3 | MEN | PDF ni bosish | Fayl **yuklab olinadi** (brauzerda ochilmaydi), nomi to'g'ri | |
| AA4 | S1 | Rasmni suhbat oynasiga sudrab tashlash; boshqa safar skrinshotni Ctrl+V | Ikkala usulda ham fayl yuborishga tayyorlanadi | |
| AA5 | S1 | Telefonda olingan (joylashuvi yoqilgan) rasmni yuborish; MEN uni yuklab olib xususiyatlariga qarash | Joylashuv/GPS va kamera ma'lumotlari **yo'q** (server rasmni qayta ishlaydi) | |
| AA6 | S1 | 11 ta fayl tanlash | 10 tadan ortig'i qabul qilinmaydi (xabar chiqadi) | |
| AA7 | S1 | 25 MB dan katta fayl (25 MB + 1 KB, 26 MB va 40 MB) | Har uchalasida "Fayl 25 MB dan katta bo'lmasligi kerak", yuborilmaydi (26 MB va undan kattasi serverga umuman yuborilmaydi) | |
| AA8 | S1 | `.exe` yoki `.bat` fayl | "…turidagi fayllarni yuborib bo'lmaydi" | |
| AA9 | S1 | `eicar.txt` (yuqoridagi test fayli) | "Faylda zararli kod aniqlandi — yuborilmadi"; MEN hech narsa olmaydi | |
| AA10 | S1 | `.exe` faylning nomini `hisobot.pdf` ga o'zgartirib yuborish | "Bu fayl dastur (bajariladigan fayl) — yuborib bo'lmaydi" | |
| AA11 | S1 | Makrosli Excel (`.xlsm`) yoki ichida `.exe` bo'lgan `.zip` | Makros / arxiv ichidagi taqiqlangan fayl haqida xabar, yuborilmaydi | |
| AA12 | S1 | Rasmli xabarni o'chirish | MEN da "Xabar o'chirildi"; eski rasm havolasi ochilmaydi | |
| AA13 | OWN | (suhbatda yo'q) S1–MEN suhbatidagi rasm manzilini (AA2 da MEN brauzeridan nusxa) ochishga urinish | "Topilmadi" — Owner ham ko'rmaydi | |
| AA14 | S1 | 😊 tugmasi → qidiruvda "kul", "rahmat", "кул" (ЎЗ), "smile", "сердце" → emoji tanlash | Har birida mos emojilar chiqadi; UZ/ЎЗ da bo'lim nomlari o'zbekcha ("Kulgichlar va his-tuyg'ular"); emoji kursor turgan joyga qo'yiladi; keyingi safar "So'nggi ishlatilganlar"da | |
| AA15 | MEN | Xabar ustiga sichqoncha (telefonda — bosib turish) → 👍 | Xabar ostida "👍 1"; S1 **sahifani yangilamasdan** ko'radi | |
| AA16 | MEN | O'sha 👍 ni qayta bosish | Reaksiya olinadi, S1 da ham yo'qoladi | |
| AA17 | S1 | "+" orqali boshqa emoji; reaksiya ustiga olib borish | Kim qo'yganining ismi ko'rinadi | |
| AA18 | MEN | Xabarga "Javob berish" → yozib yuborish | Xabar ustida asl xabardan parcha; uni bosganda asl xabarga o'tadi va u bir lahza ajralib turadi | |
| AA19 | MEN | Ancha eski xabarga javob bergan xabardagi parchani bosish | Eski xabarlar yuklanib, asl xabarga o'tadi | |
| AA20 | S1 | 📊 → So'rovnoma: savol, 3 variant, "bir nechta tanlash" yoqilgan, ochiq (anonim emas) | Guruhda so'rovnoma; ovoz bermaganlar natijani ko'rmaydi — **muallif (S1) ham** ovoz bermaguncha foiz/sonni ko'rmaydi ("Natijani ko'rish uchun ovoz bering"); ovoz bergach yoki yopgach ko'radi | |
| AA21 | MEN, BUX | Ovoz berish | Foizlar, soni, kim nimaga bergani; S1 sahifani yangilamasdan ko'radi | |
| AA22 | MEN | Ovozni qaytarib olish / almashtirish | Natija yangilanadi | |
| AA23 | S1 | Anonim so'rovnoma; MEN ovoz beradi | Hammada (S1 da ham) faqat soni, **kim** bergani hech kimda ko'rinmaydi | |
| AA24 | S1 | Viktorina: savol, 3 variant, to'g'ri javob, izoh | MEN javob bermaguncha to'g'ri javob ko'rinmaydi | |
| AA25 | MEN | Noto'g'ri javobni tanlash | ✗ meniki, ✓ to'g'risi, izoh ko'rinadi; javobni o'zgartirib bo'lmaydi | |
| AA26 | S1 | So'rovnomani "Yopish"; MEN ovoz berishga urinadi | "Yakunlangan"; ovoz berib bo'lmaydi; natija hammaga ochiq | |
| AA27 | S1 | Yopilish vaqti "1 soat" bilan so'rovnoma (UAT da vaqtni kutish shart emas — faqat yaratilishini tekshiring) | Yopilish vaqti ko'rsatiladi | |
| AA28 | MEN | So'rovnomani tahrirlashga urinish (menyuda) | "Tahrirlash" yo'q; oddiy xabar va rasm izohi tahrirlanadi | |
| AA29 | — | Suhbatlar ro'yxatida oxirgi xabar rasm / fayl / so'rovnoma bo'lsa | "📷 Rasm", "📎 fayl nomi", "📊 savol" ko'rinadi | |
| AA30 | — | AA1–AA26 ni **yorug'** va qorong'i mavzuda, telefon o'lchamida (≈375 px) | Hammasi sig'adi, barmoq bilan ishlaydi, matn o'qiladi | |
| AA31 | — | AA1, AA15, AA20 ni RU, EN, ЎЗ tillarida | Hamma yozuv tarjima qilingan, kalit nomlari ("ch.…") ko'rinmaydi | |
| AA32 | S1, MEN | Bitta brauzerda 2 varaq: 1-varaqda S1 ochiq; 2-varaqda "Chiqish" → MEN bilan kirish; 1-varaqqa qaytib xabar yozish | 1-varaq o'zi yangilanadi va MEN nomini ko'rsatadi; S1 ismi ostida MEN nomidan xabar ketmaydi. Korxona almashtirilganda ham shunday. Kirish sahifasida turgan varaq — boshqa varaqda kirilgach o'zi ichkariga o'tadi | |
| AA33 | S1 | 1, 2, 3, 5 va 7 ta rasm bitta xabarda | To'rda bo'sh katak qolmaydi | |
| AA34 | S1 | Boshqa qurilmada (yoki API orqali) javob yozib, keyin suhbatni ochish | O'qilmaganlar soni o'chadi | |

## AB. Chat guruhlari: ma'lumot, a'zolar, qadash, ovozsiz, arxiv, havola (2026-12-29, `feat/chat-groups`)

Hammasi chat ichida. **OWN** guruh yaratadi: «Sinov guruhi», a'zolar — **S1, MEN**. Ikkinchi brauzerda S1, uchinchisida (yoki telefonda) MEN.
Guruh ma'lumotlari oynasi suhbat sarlavhasini (nom yoki ⓘ) bosganda ochiladi.

| ID | Kim | Qadam | Kutilgan natija | ✅/❌ |
|---|---|---|---|---|
| AB1 | S1 | Guruh sarlavhasini bosish | «Guruh ma'lumotlari»: nom, a'zolar soni, ovozsiz; «Tahrirlash», «Rasm qo'yish» va «Sozlamalar» **yo'q** (standart — faqat admin) | |
| AB2 | OWN | Tahrirlash → nomni «Sinov guruhi 2», tavsif yozish → Saqlash | S1 va MEN da **sahifani yangilamasdan**: yangi nom sarlavhada va ro'yxatda, suhbatda «… guruh nomini o'zgartirdi: «Sinov guruhi 2»» va «… tavsifini o'zgartirdi» | |
| AB3 | OWN | «Rasm qo'yish» → telefon rasmi → kesish → Saqlash | Guruh rasmi hamma uchun ro'yxatda va sarlavhada; «… guruh rasmini o'zgartirdi» | |
| AB4 | OWN | `.exe` ni `rasm.png` deb, `eicar.txt` ni `rasm.jpg` deb nomlab — har birini guruh rasmi qilishga urinish | «Bu fayl rasm emas…», guruh rasmi o'zgarmaydi | |
| AB5 | OWN | A'zolar → «A'zo qo'shish» → BUX va S2 → Qo'shish | Ro'yxatda paydo bo'ladi; suhbatda «… guruhga qo'shdi: BUX, S2»; BUX va S2 ro'yxatida guruh paydo bo'ladi | |
| AB6 | OWN | Sozlamalar → «Yangi a'zolar oldingi xabarlarni ko'radi» ni o'chirish; biror xabar yozish; KUZ ni qo'shish | KUZ faqat o'zi qo'shilgandan keyingi xabarlarni ko'radi (oldingi xabarlar, rasmlar, fayllar, qadalganlar ko'rinmaydi); S1 hammasini ko'radi | |
| AB7 | OWN | S1 qatoridagi qalqon tugmasi (admin qilish) | S1 yonida «Admin»; suhbatda «… admin qildi: S1»; S1 da endi «Sozlamalar» va «Tahrirlash» bor | |
| AB8 | MEN | Sozlamalar ko'rinmaydi; boshqani chiqarishga urinish | Tugma yo'q (faqat adminlar chiqaradi) | |
| AB9 | OWN | Sozlamalar → «A'zolar yangi odam qo'sha oladi» ni yoqish | MEN da «A'zo qo'shish» tugmasi paydo bo'ladi va ishlaydi; chiqarish tugmasi baribir yo'q | |
| AB10 | OWN | Biror xabarni o'ng tugma (telefonda — bosib turish) → «Qadab qo'yish» | Hamma uchun sarlavha ostida «Qadalgan» paneli; bosilsa xabarga o'tadi va u ajralib turadi; «… xabarni qadab qo'ydi» | |
| AB11 | MEN | O'sha xabar menyusi | «Qadab qo'yish» yo'q (standart — faqat admin); Sozlamada «A'zolar xabarni qadab qo'ya oladi» yoqilgach paydo bo'ladi | |
| AB12 | S1 | 11 ta xabarni qadash | Ko'pi bilan 10 ta; 11-chisida eng eskisi avtomatik olinadi | |
| AB13 | S1, MEN | **Shaxsiy** suhbatda xabarni qadash; sarlavha → Rasmlar / Fayllar / Qadalganlar | Shaxsiy suhbatda ham ishlaydi; rasmlar to'r ko'rinishida (bosilsa katta), fayllar ro'yxati yuklab olinadi | |
| AB14 | MEN | Ma'lumot → Ovozsiz → «Doimiy»; OWN guruhga yozadi | MEN ro'yxatida guruh yonida 🔕 va **kulrang** o'qilmaganlar soni; OWN da 🔕 yo'q (shaxsiy sozlama). «O'chiq» bilan qaytadi | |
| AB15 | OWN | Sozlamalar → «Arxivlash» → tasdiqlash | Hamma uchun yozish maydoni o'rniga «Guruh arxivlangan — faqat o'qish mumkin»; reaksiya, javob, ovoz berish ishlamaydi; ro'yxatda arxiv belgisi | |
| AB16 | OWN | «Arxivdan chiqarish» | Yana yozish mumkin; «… guruhni arxivdan chiqardi» | |
| AB17 | OWN | Sozlamalar → «Havola yaratish» → «Nusxa olish» → havolani KUZ ga yuborish (havola bilan kirish uchun KUZ avval guruhdan chiqarilgan bo'lsin — AB19 dan keyin ham bo'ladi) | KUZ havolani ochganda guruh nomi va «Qo'shilish» tugmasi; bosmaguncha qo'shilmaydi; bosgach guruh ochiladi, «… havola orqali qo'shildi» | |
| AB18 | — | Havolani **boshqa korxona** foydalanuvchisi ochadi | «Havola yaroqsiz…» — guruh nomi ham ko'rinmaydi | |
| AB19 | OWN | KUZ ni chiqarish (A'zolar → chiqarish → tasdiqlash); KUZ eski havolani qayta ochadi | KUZ ro'yxatidan guruh yo'qoladi; eski havola ishlamaydi (chiqarish havolani bekor qiladi); OWN yangi havola yaratishi kerak | |
| AB20 | OWN | Havolani «Yangilash», keyin «Bekor qilish» | Eski havola ishlamaydi; bekor qilingandan keyin hech qaysi havola ishlamaydi | |
| AB21 | — | Tizimdan chiqqan holda havolani ochish → kirish | Kirgandan keyin o'zi chatga o'tadi va qo'shilish oynasi chiqadi | |
| AB22 | OWN | S1 ni adminlikdan olib, so'ng OWN o'zi «Guruhdan chiqish» | Adminlik avtomatik eng oldin qo'shilgan a'zoga o'tadi: suhbatda «… guruhdan chiqdi. Endi admin: …» | |
| AB23 | S1 | (S1 admin bo'lsa) MEN ni ham admin qilib, keyin S1 chiqadi | Adminlik MEN da qoladi, boshqaga o'tmaydi | |
| AB24 | OWN | (guruhda emas) S1–MEN guruhining sarlavhasi/manzili orqali hech narsa qila olmaydi | Owner o'zi a'zo bo'lmagan guruhni ko'rmaydi va boshqara olmaydi | |
| AB25 | admin | Sozlamalar → «Guruhni o'chirish» → tasdiqlash | Hamma ro'yxatidan guruh yo'qoladi (ochiq turgan bo'lsa ham yopiladi); fayllari ham o'chadi | |
| AB26 | — | AB1–AB16 ni **yorug'** va qorong'i mavzuda, telefon o'lchamida (≈375 px) | Oynalar sig'adi, tugmalar barmoq bilan bosiladi, matn o'qiladi | |
| AB27 | — | AB2, AB5, AB10, AB14 ni RU, EN, ЎЗ tillarida | Hamma yozuv (tizim xabarlari ham) tarjima qilingan, «ch.…» kalitlari ko'rinmaydi | |
| AB28 | MEN (oddiy a'zo, «A'zolar qo'sha oladi» yoqiq) | Sozlamalar → taklif havolasi; so'ng API orqali havolani yaratish/yangilash/bekor qilish | Havola ko'rinadi va «Nusxa olish» ishlaydi; «Yangilash» va «Bekor qilish» tugmalari yo'q; havola yo'q bo'lsa «admin yaratadi» yozuvi; API — 403 | |
| AB29 | OWN, ≈375px | Arxivlangan guruhni ochish | AI tugmasi «Guruh arxivlangan…» yozuvini yopmaydi (bu sahifada telefonda yashirinadi) | |
| AB30 | OWN, sichqoncha, oyna ≈375px | Xabar ustiga sichqonchani olib borish | Reaksiya paneli to'liq ko'rinadi (3 ta tezkor emoji + «+» + amallar), chapdan qirqilmaydi | |
| AB31 | MEN | Qadalgan xabar muallifi guruhdan chiqqach qadalgan panel va «Qadalganlar» tabini ko'rish | «Hamkasb» emas, muallifning ismi | |
| AB32 | OWN (so'rovnoma muallifi) | Guruhni arxivlab, undagi ochiq so'rovnomani ko'rish | «Yopish», «Ovozni qaytarish» va ovoz berish tugmalari yo'q | |
| AB33 | OWN, keng ekran | Guruh ma'lumotlari oynasi, UZ / RU / EN / ЎЗ | Oltita tab bitta qatorga sig'adi | |
| AB34 | MEN (ikki korxona a'zosi) | Boshqa korxonani faol qilib, API orqali shu guruh xabarlari, qadalganlari va mediasini so'rash | 404 (bo'sh ro'yxat emas) | |
| AB35 | OWN | Arxivlangan guruhda o'z xabarini sichqoncha bilan va o'ng tugma menyusida ochish | «Tahrirlash» va «O'chirish» yo'q (sobiq shaxsiy suhbatda o'z xabarini o'chirish mumkin bo'lib qoladi) | |
| AB36 | MEN (oddiy a'zo) | API orqali havolani yangilashga urinish | 403, matn: «Taklif havolasini faqat guruh adminlari boshqaradi» | |
| AB37 | — | Varaq ochiq turganda ilova yangi versiyaga yangilanadi, so'ng boshqa sahifaga o'tish | Sahifa bir marta o'zi qayta yuklanadi va ochiladi (bo'sh fon qolmaydi) | |
| AB38 | OWN (hamkasbi korxonadan chiqarilgan) | Sobiq shaxsiy suhbatda o'z xabari menyusi; API orqali yangi xabar, tahrir, reaksiya, fayl, so'rovnoma | «Tahrirlash» yo'q, «O'chirish» bor; API — 409 «Suhbat faqat tarix sifatida saqlanadi»; o'chirish ishlaydi | |
| AB39 | — | `/assets/` ichidagi yo'q faylni ochish (masalan `/assets/yoq.js`) | 404 (bosh sahifa emas), «immutable» kesh sarlavhasi yo'q | |
| AB40 | OWN (hamkasbi korxonadan chiqarilgan) | Sobiq shaxsiy suhbatda API orqali xabarni qadash va qadalganini olib tashlash | 409 «Suhbat faqat tarix sifatida saqlanadi»; tizim xabari qo'shilmaydi | |
| AB41 | OWN (hamkasbi korxonadan chiqarilgan) | Sobiq shaxsiy suhbat ma'lumotlari → «Qadalganlar» tabi | Qadalgan xabarlar ro'yxati ko'rinadi, olib tashlash tugmasi yo'q | |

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
- O, P, T (T1–T5, T8, T9), U (U1–U4), V va W (W1–W4, W6, W7) o'tgan; **[tashqi]** qadamlar hisob paydo bo'lganda alohida.
- X bo'limi (interfeys yangilanishi) to'liq o'tgan.
- Z bo'limi (profil) to'liq o'tgan; Z9–Z11, Z19, Z20 (maxfiylik va xavfsizlik) — majburiy.

Sinovchi: ______________  Sana: ______________  Qaror: ☐ qabul qilindi ☐ qayta sinov
