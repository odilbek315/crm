/**
 * Til lug'atlarini yig'adi. Brauzerga to'g'ridan-to'g'ri import qilinmaydi: vite.config.ts dagi `i18n-split` plagini
 * har til uchun alohida bo'lak (`virtual:i18n/<til>`) yasaydi — faol bo'lmagan tillar faqat tanlanganda yuklanadi.
 * Node'da ham ishlaydi (build vaqtida), shuning uchun importlar `.ts` kengaytmasi bilan va faqat sof ma'lumot fayllari.
 */
import { baseDictionaries } from './i18n-base.ts';
import { extraEn, extraRu, extraUz, uzCyrlOverrides } from './i18n-extra.ts';
import { pagesEn, pagesRu, pagesUz } from './i18n-pages.ts';
import { gapsEn, gapsRu, gapsUz } from './i18n-gaps.ts';
import { dataEn, dataRu, dataUz } from './i18n-data.ts';
import { profileEn, profileRu, profileUz } from './i18n-profile.ts';
import { chatGroupsEn, chatGroupsRu, chatGroupsUz } from './i18n-chat-groups.ts';
import { latinToCyrillicUz } from './translit.ts';

type Dictionary = Record<string, string>;
export type DictLanguage = 'uz' | 'uz-Cyrl' | 'ru' | 'en';

const uz = (): Dictionary => ({ ...baseDictionaries.uz, ...extraUz, ...pagesUz, ...gapsUz, ...dataUz, ...profileUz, ...chatGroupsUz });
const en = (): Dictionary => ({ ...baseDictionaries.en, ...extraEn, ...pagesEn, ...gapsEn, ...dataEn, ...profileEn, ...chatGroupsEn });
const ru = (): Dictionary => ({ ...baseDictionaries.ru, ...extraRu, ...pagesRu, ...gapsRu, ...dataRu, ...profileRu, ...chatGroupsRu });

/** Har doim yuklangan `uz` ga qaytish ish vaqtida bo'ladi; ru'da yo'q kalitlar avvalgidek en'dan olinadi. */
export function buildDictionary(lang: DictLanguage): Dictionary {
  if (lang === 'uz') return uz();
  if (lang === 'en') return en();
  if (lang === 'ru') return { ...en(), ...ru() };
  // Kirill varianti lotin lug'atdan avtomatik; qo'lda tuzatishlar ustun
  return { ...Object.fromEntries(Object.entries(uz()).map(([k, v]) => [k, latinToCyrillicUz(v)])), ...uzCyrlOverrides };
}
