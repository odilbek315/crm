# AI agentlar — mahsulot rejasi (2026-12-18)

**Maqsad:** AI agentlarni (ovozli va matnli) biz o'zimiz yaratib, bizneslarga joriy qilamiz va sotamiz.
Sotish shakli ikki xil: (1) CRM ichidagi pullik modul/qo'shimcha, (2) joriy qilish xizmati — mijoz biznesi uchun
agentni biz sozlab, ishga tushirib, kuzatib beramiz.

## Agent nimadan iborat (har bir mijoz korxonasi uchun alohida)

| Qism | Mazmuni |
|---|---|
| Vazifa va ssenariy | Rol (qabulxona, sotuv, qarz eslatma…), salomlashish, nima qila oladi / qila olmaydi, ish vaqti |
| Bilim | Savol-javoblar, hujjatlar, CRM'dagi mahsulot/xizmat va narxlar |
| Amallar (vositalar) | Mijozni topish, lid yaratish, vazifa qo'yish, buyurtma/faktura holati, uchrashuvga yozish, operatorga o'tkazish — faqat ruxsat berilganlari |
| Kanallar | Telefon (kiruvchi/chiquvchi), Telegram, sayt chati; keyin WhatsApp/Instagram |
| Ovoz va til | O'zbekcha (lotin/kirill og'zaki), ruscha; ovoz tanlash |
| Chegaralar | Kunlik/oylik daqiqa va xarajat chegarasi, operatorga o'tish qoidalari |

## Texnik tuzilma (sozlanadigan, provayderga bog'lanmagan)

- **Miya (LLM):** mavjud adapterlar — Gemini, OpenAI, Claude (korxona kaliti yoki bizniki).
- **Nutq → matn (STT) va matn → nutq (TTS):** almashtiriladigan provayder — Muxlisa AI, AIsha, AssemblyAI, Google va h.k.
  Yoki o'zbekcha sifati yetarli bo'lsa, "ovozdan ovozga" real vaqt modellari. Tanlov sinov natijasiga ko'ra, agent sozlamasida.
- **Telefon ovozi:** media server (FreeSWITCH yoki Asterisk) — qo'ng'iroq ovozini agentga oqim bilan uzatadi.
  Mijozning 3CX/Asterisk'i qo'ng'iroqni shu yerga o'tkazadi yoki bizning SIP liniyamiz orqali to'g'ridan-to'g'ri.
- **CRM bilan bog'liqlik:** har qo'ng'iroq/suhbat — yozuv, matn, xulosa, natija (lid/vazifa) mijoz tarixiga; korxona
  ma'lumotlari RLS bilan ajratilgan; agent faqat o'z korxonasi doirasida va ruxsat berilgan amallarni bajaradi.
- **Sifat nazorati:** suhbatlar jurnali, baholash, muvaffaqiyatsiz suhbatlar ro'yxati, agent sozlamalari versiyalari
  (yangi versiya avval sinov konsolida, keyin ishga).
- **Hisob-kitob:** daqiqa/suhbat bo'yicha xarajat hisobi (har korxona), tarif motoriga va obuna to'loviga ulanadi.

## Xavfsizlik va qonun

- Suhbat boshida "AI yordamchi" ekani aytiladi; yozib olish haqida ogohlantirish.
- Amallar faqat ro'yxatdagi vositalar orqali, foydalanuvchi huquqlari va chegaralar bilan (prompt orqali "aldash"dan himoya).
- Shaxsiy ma'lumotlar qonuni, avtomatik qo'ng'iroqlar (ayniqsa chiquvchi reklama) qoidalari — yurist bilan aniqlanadi.

## Bosqichlar

| # | Bosqich | Natija | Kerak bo'ladi |
|---|---|---|---|
| AI-1 | Matnli agent | Telegram va sayt chatida savol-javob, lid yaratish, operatorga o'tkazish (mavjud chat orqali) | AI kaliti, Telegram bot |
| AI-2 | Ovoz sinovi | Brauzerdan agentga "qo'ng'iroq" (sinov konsoli); o'zbekcha STT/TTS provayderlarini haqiqiy yozuvlarda taqqoslash: aniqlik, tezlik, narx | STT/TTS sinov hisoblari |
| AI-3 | Telefon | Media server, kiruvchi qo'ng'iroq → agent → kerak bo'lsa operator; keyin chiquvchi (eslatma) kampaniyalar | SIP liniya/raqam yoki mijoz ATS'i, domen |
| AI-4 | Sotuvga tayyor | Agent studiyasi (biz va hamkorlar mijoz uchun agent yaratadi), tayyor shablonlar (klinika qabulxonasi, qarz eslatma, lid saralash), daqiqa bo'yicha hisob, sifat paneli | To'lov shartnomalari, narxlar |

Ketma-ketlik sababi: matnli agent arzon va tez — bilim, vositalar va operatorga o'tishni shu yerda sinaymiz;
ovoz qo'shilganda faqat nutq qismi qo'shiladi.
