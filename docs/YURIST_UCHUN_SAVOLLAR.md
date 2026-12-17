# Yurist bilan maslahat uchun savollar

*Tayyorlangan: 2026-yil 18-dekabr. Loyiha: bizneslar uchun CRM dasturi va AI agentlar xizmati.*

---

## Loyiha haqida qisqacha (yurist uchun)

- **Nima sotamiz:** korxonalar uchun internet orqali ishlaydigan CRM dasturi (mijozlar, lidlar, bitimlar, savdo, ombor,
  hisob-fakturalar, chat, IP telefoniya). Har bir korxona oylik/yillik obuna to'laydi (bepul, standart, biznes tariflari).
- **Kimning ma'lumoti saqlanadi:** mijoz korxonaning xodimlari va **ularning mijozlari** (ism, telefon, email, manzil,
  STIR/JShShIR, bank rekvizitlari, qo'ng'iroq yozuvlari, chat yozishmalari).
- **Qayerda:** hozir sinov serveri ofisda; sotuvdan oldin server joyi tanlanadi (shu hujjatdagi savollarga bog'liq).
- **Tashqi xizmatlar:** AI (Google Gemini, OpenAI, Anthropic Claude — AQSh kompaniyalari), Telegram, Meta (Instagram,
  Facebook, WhatsApp — rejada), SMS (Eskiz), to'lov (Payme, Click; Uzum, Paynet rejada), e-faktura (Didox yoki Faktura.uz),
  ATS (3CX va boshqalar).
- **Rejada:** AI agentlar — korxonalar nomidan telefon, Telegram va sayt chatida mijozlar bilan gaplashadigan
  sun'iy intellekt yordamchilari. Bu xizmatni biz yaratib, korxonalarga joriy qilib sotmoqchimiz.

Belgilar: **[tushunchamiz]** — bizning taxminimiz, tasdiqlash yoki rad etish kerak.

---

## 1. Kompaniya, mulk huquqi va nom

1.1. Dastur kodi ikki kishi (men va sherigim) tomonidan yozilmoqda, kod sherigimning GitHub hisobida turibdi.
Dasturga mualliflik huquqi kimga tegishli bo'ladi va uni kompaniyaga qanday rasmiylashtirish kerak? Sheriklar o'rtasida
qanday shartnoma kerak (ulushlar, mulk huquqi, bittamiz chiqib ketsa nima bo'ladi)?

1.2. Qaysi yuridik shakl qulay (MChJ va boshqalar)? **IT Park rezidentligi** bizga mos keladimi: imtiyozlar, talablar,
qancha vaqt oladi?

1.3. Dasturni Intellektual mulk agentligida ro'yxatdan o'tkazish kerakmi yoki foydalimi? Mahsulot nomini tovar belgisi
sifatida ro'yxatdan o'tkazish (O'zbekiston va qo'shni davlatlar)?

1.4. Dasturda ochiq kodli kutubxonalar ishlatilgan (MIT, Apache 2.0, PostgreSQL litsenziyalari). Tijoriy sotishda
qanday majburiyatlar bor (litsenziya matnini ko'rsatish va h.k.)? **[tushunchamiz: bu litsenziyalar tijoriy sotishga ruxsat beradi]**

1.5. Kelajakda dasturchi yoki pudratchi yollasak — ular yozgan kod kompaniyaniki bo'lishi uchun shartnomada nima bo'lishi kerak?

---

## 2. Mijoz korxonalar bilan shartnoma

2.1. Internetda **ommaviy oferta** (foydalanish shartlari) bilan sotish yetarlimi yoki har bir mijoz bilan qog'oz/elektron
shartnoma kerakmi? Katta mijozlar (bank, davlat tashkiloti) uchun alohida shartnoma kerakmi?

2.2. Ofertada nimalar bo'lishi shart:
- xizmat sifati va ishlash vaqti kafolati (SLA), texnik tanaffuslar;
- javobgarlik chegarasi (ma'lumot yo'qolsa, dastur ishlamay qolsa — qancha javob beramiz);
- obunani avtomatik uzaytirish, tarifni o'zgartirish, narxni oshirish tartibi;
- pulni qaytarish shartlari;
- shartnoma tugaganda mijoz ma'lumotlarini qaytarish (eksport) va qancha muddatda o'chirish;
- to'lov kechiksa xizmatni cheklash (bizda: tarif bepulga tushadi, ma'lumot saqlanadi).

2.3. Mijoz korxona bizning dasturda **o'z mijozlarining** ma'lumotlarini saqlaydi. Qonun bo'yicha kim kim bo'ladi
(ma'lumot egasi/mulkdori, operator, uchinchi shaxs)? Mijoz bilan alohida **ma'lumotlarni qayta ishlash shartnomasi** kerakmi?
**[tushunchamiz: mijoz korxona — ma'lumot egasi, biz — uning topshirig'i bilan qayta ishlovchi]**

2.4. Mijoz dasturdan noqonuniy foydalansa (masalan, ruxsatsiz SMS-spam yuborsa) — javobgarlik kimda, ofertada qanday
himoyalanamiz?

---

## 3. Shaxsiy ma'lumotlar (eng muhim bo'lim)

3.1. **Lokalizatsiya:** O'zbekiston fuqarolarining shaxsiy ma'lumotlari O'zbekiston hududidagi serverlarda saqlanishi
kerak degan talab bor. **[tushunchamiz: "Shaxsiy ma'lumotlar to'g'risida"gi qonunga kiritilgan o'zgartirish]**
- Bu talab bizga to'liq tegishlimi (mijoz korxonalarning mijozlari ma'lumotlari)?
- Server albatta O'zbekistondagi data-markazda bo'lishi kerakmi? Zaxira nusxalar-chi?
- Chet ellik mijozlar (Qozog'iston, Rossiya) ma'lumotlari uchun-chi?

3.2. **Chet elga uzatish:** AI funksiyalari mijoz ma'lumotining bir qismini (masalan, mijoz kartasi, chat matni,
qo'ng'iroq yozuvi) AQShdagi AI xizmatlariga (Google, OpenAI, Anthropic) yuboradi. Bu ruxsat etiladimi va qanday shartda:
rozilik, shartnoma, ma'lumotni yashirish (anonimlashtirish)? Mijoz korxona o'z AI kalitini ulasa — javobgarlik kimda?

3.3. **Davlat reestri:** shaxsiy ma'lumotlar bazasini davlat reestrida ro'yxatdan o'tkazish kerakmi? Kim ro'yxatdan
o'tkazadi — biz yoki har bir mijoz korxona?

3.4. **Rozilik matnlari:** sayt formasi, Telegram bot, telefon orqali kelgan yangi murojaatlar (lidlar) uchun rozilik
olish kerakmi? Kim oladi — mijoz korxonami yoki bizmi? Tayyor rozilik matnlarini yozib bera olasizmi?

3.5. **Saqlash va o'chirish:** odam o'z ma'lumotini o'chirishni so'rasa, qancha muddatda o'chirishimiz kerak? Dasturda
o'zgartirib bo'lmaydigan audit jurnali (kim nima qildi) bor — undagi yozuvlarni saqlab qolish qonuniymi?

3.6. **Ma'lumot sizib chiqsa:** kimga (vakolatli organ, mijoz korxona, fuqarolar) va qancha muddatda xabar berish shart?

3.7. **Davlat organlarining so'rovi:** huquqni muhofaza qiluvchi organlar mijoz ma'lumotini so'rasa — tartib qanday,
mijozga xabar berishimiz mumkinmi? Bizda xodimlar uchun shifrlangan ichki chat bor — unga alohida talablar bormi?

3.8. **Maxfiylik siyosati:** sayt va dastur uchun maxfiylik siyosatini tayyorlab bera olasizmi?

---

## 4. IP telefoniya va qo'ng'iroqlar

4.1. **Qo'ng'iroqni yozib olish:** suhbat boshida ogohlantirish yetarlimi yoki alohida rozilik kerakmi? Kim ogohlantiradi
(mijoz korxona yoki biz)? Yozuvni qancha saqlash mumkin?

4.2. **O'z ATS xizmatimiz:** keyinchalik o'z bulutli ATS'imizni (telefon stansiyasi) korxonalarga xizmat sifatida
berishimiz yoki operatordan telefon liniyasi/raqamlarni olib qayta sotishimiz mumkin. Buning uchun **telekommunikatsiya
litsenziyasi** kerakmi? Faqat dastur (mijoz o'z operatori bilan ulanadi) bo'lsa-chi?

4.3. **Avtomatik qo'ng'iroqlar:** AI yoki robot orqali chiquvchi qo'ng'iroqlar (to'lov eslatmasi, qarz eslatmasi,
so'rovnoma, reklama) uchun cheklovlar: rozilik, soat (tun), takror qo'ng'iroq soni, qarzdorlarga qo'ng'iroq qoidalari?

---

## 5. SMS, email va reklama

5.1. Eskiz orqali SMS: xizmat xabarlari (buyurtma holati) va **reklama** xabarlari farqi; reklama uchun oldindan rozilik
majburiymi? Jo'natuvchi nomini (alfa-nom) ro'yxatdan o'tkazish kimning ishi?

5.2. Email orqali xabarnoma va reklama — talablar (obunadan chiqish havolasi va h.k.)?

5.3. Spam uchun javobgarlik: mijoz korxona bizning dastur orqali spam yuborsa, biz ham javob beramizmi?

---

## 6. Sun'iy intellekt va AI agentlar

6.1. AI agent mijoz bilan gaplashganda **"siz AI bilan gaplashyapsiz"** deb aytish majburiymi?

6.2. **AI xatosi uchun javobgarlik:** agent noto'g'ri narx aytsa, noto'g'ri va'da bersa yoki noto'g'ri ma'lumot bersa —
kim javob beradi (biz, mijoz korxona)? Shartnomada qanday cheklash mumkin?

6.3. **Ovoz:** suhbat yozuvi va ovoz — biometrik ma'lumot hisoblanadimi? Sintez qilingan (sun'iy) ovozdan foydalanish,
haqiqiy odam ovoziga o'xshatish (ovoz aktyori bilan shartnoma) qoidalari?

6.4. AI yaratgan matn, xulosa va kontentga mualliflik huquqi kimga tegishli?

6.5. AI agent xizmatini sotish: shartnoma turi (dasturiy xizmat yoki xizmat ko'rsatish), daqiqa yoki suhbat bo'yicha
hisoblash, agent ish natijasi (masalan, sotuv) uchun mukofot olish mumkinmi?

6.6. Banklar, klinikalar kabi maxsus sohalarda AI agent ishlatish uchun qo'shimcha talablar (tibbiy sir, bank siri)?

---

## 7. To'lovlar, soliq va kassa

7.1. Payme, Click (keyin Uzum, Paynet) bilan merchant shartnomasi uchun qanday hujjatlar kerak? **[tushunchamiz: biz
to'lov tashkiloti emasmiz, faqat ular orqali to'lov qabul qilamiz — litsenziya kerak emas]**

7.2. Obuna to'lovi uchun **fiskal chek** (onlayn kassa / virtual kassa) chiqarish majburiyatimi? Qanday amalga oshiriladi?

7.3. Har bir to'lov uchun mijozga **e-faktura** chiqarishimiz shartmi?

7.4. QQS: obuna va AI agent xizmatlari QQSga tortiladimi? IT Park imtiyozlari bilan qanday bo'ladi? Chet ellik
mijozlarga sotish (eksport) soliqlari?

7.5. Chet el xizmatlariga to'lov (AI, server): valyuta to'lovi tartibi va soliq agenti sifatidagi majburiyatlar
(xorijiy kompaniyalarning elektron xizmatlari uchun QQS)?

---

## 8. Elektron hisob-faktura va elektron imzo

8.1. Dasturimiz mijoz korxona nomidan Didox yoki Faktura.uz orqali e-faktura tayyorlaydi. Hujjatni xodim **o'zining
E-IMZO kaliti** bilan o'z kompyuterida imzolaydi, biz kalitni saqlamaymiz. Shu tartib qonuniymi, qo'shimcha ishonchnoma kerakmi?

8.2. E-faktura operatori bilan biz qanday shartnoma tuzamiz (integrator sifatida)?

---

## 9. Tashqi platformalar

9.1. Telegram bot va Meta (Instagram, Facebook, WhatsApp) orqali mijoz korxonalar nomidan xabar almashish — platforma
qoidalari va O'zbekiston qonunlari bo'yicha cheklovlar? Meta ilovasini kim nomidan ochish to'g'ri (bizning kompaniya)?

9.2. 3CX va boshqa ATS dasturlari bilan integratsiya — ularning litsenziya shartlari bizga to'siq bo'ladimi?

---

## 10. Xavfsizlik talablari va sertifikatlash

10.1. Banklar, davlat tashkilotlari va yirik korxonalarga sotish uchun dasturni **axborot xavfsizligi ekspertizasi**
yoki sertifikatlashdan o'tkazish kerakmi? Qaysi organ, qancha vaqt va xarajat?

10.2. Dastur xavfsizligi bo'yicha majburiy standartlar bormi (shifrlash, parol, ikki bosqichli kirish — bizda bor)?

---

## 11. Keyinroq: marketplace

11.1. O'z marketplace dasturimizni ochsak: sotuvchilar va xaridorlar o'rtasida to'lovlarni yig'ish, komissiya olish,
iste'molchilar huquqlari — qanday litsenziya va talablar bor? (Hozircha faqat umumiy yo'nalish uchun.)

---

## Yuristdan olinishi kerak bo'lgan hujjatlar ro'yxati

| # | Hujjat | Kimga |
|---|---|---|
| 1 | Sheriklar o'rtasidagi shartnoma (ulush, dastur huquqi) | Biz |
| 2 | Xodim/pudratchi bilan shartnoma (kod kompaniyaniki bo'lishi) | Biz |
| 3 | Ommaviy oferta (foydalanish shartlari) va SLA | Mijoz korxonalar |
| 4 | Ma'lumotlarni qayta ishlash shartnomasi | Mijoz korxonalar |
| 5 | Maxfiylik siyosati | Sayt va dastur |
| 6 | Rozilik matnlari: sayt formasi, Telegram bot, qo'ng'iroq boshida, SMS | Mijoz korxonalarning mijozlari |
| 7 | AI agent xizmati shartnomasi (javobgarlik, hisoblash) | Mijoz korxonalar |
| 8 | Pulni qaytarish va obuna shartlari | Mijoz korxonalar |

## Uchrashuvdan keyin yozib olinadiganlar

- Qaysi savollarga aniq javob olindi: ____________________________________________
- Qo'shimcha o'rganish kerak bo'lganlar: ____________________________________________
- Hujjatlar tayyor bo'lish muddati va narxi: ____________________________________________
