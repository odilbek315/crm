import React, { createContext, useContext, useEffect, useMemo, useState } from 'react';

import uzDictionary from 'virtual:i18n/uz';
import { setAppLocale } from './locale';
import { installValidationMessages } from './validationMessages';

export type Language = 'uz' | 'uz-Cyrl' | 'ru' | 'en';

type Dictionary = Record<string, string>;

export const languages: Array<{ code: Language; label: string; shortLabel: string }> = [
  { code: 'uz', label: "O'zbekcha", shortLabel: 'UZ' },
  { code: 'uz-Cyrl', label: 'Ўзбекча', shortLabel: 'ЎЗ' },
  { code: 'ru', label: 'Русский', shortLabel: 'RU' },
  { code: 'en', label: 'English', shortLabel: 'EN' },
];

// Lug'atlar vite.config.ts dagi `i18n-split` plaginidan: `uz` (asosiy va zaxira) doim yuklangan,
// qolganlari faqat tanlanganda alohida bo'lak sifatida yuklanadi.
const loaders: Record<Exclude<Language, 'uz'>, () => Promise<{ default: Dictionary }>> = {
  'uz-Cyrl': () => import('virtual:i18n/uz-Cyrl'),
  ru: () => import('virtual:i18n/ru'),
  en: () => import('virtual:i18n/en'),
};
const loaded: Partial<Record<Language, Dictionary>> = { uz: uzDictionary };

async function loadDictionary(language: Language): Promise<Dictionary> {
  if (loaded[language]) return loaded[language];
  const d = (await loaders[language as Exclude<Language, 'uz'>]()).default;
  loaded[language] = d;
  return d;
}

const isLanguage = (v: string | null): v is Language => !!v && languages.some((l) => l.code === v);

interface I18nContextType {
  language: Language;
  setLanguage: (language: Language) => void;
  t: (key: string, params?: Record<string, string | number>) => string;
}

const I18nContext = createContext<I18nContextType | undefined>(undefined);

export function I18nProvider({ children }: { children: React.ReactNode }) {
  // So'ralgan til — lug'ati yuklanguncha oldingi til ko'rinib turadi (birinchi ochilishda bo'sh ekran, qisqa)
  const [requested, setRequested] = useState<Language>(() => {
    const saved = localStorage.getItem('crm-language');
    return isLanguage(saved) ? saved : 'uz';
  });
  const [language, setLanguageState] = useState<Language | null>(() => (loaded[requested] ? requested : null));

  useEffect(() => {
    let alive = true;
    loadDictionary(requested)
      .then(() => { if (alive) setLanguageState(requested); })
      .catch(() => { if (alive) setLanguageState((l) => l ?? 'uz'); }); // tarmoq xatosi: asosiy til bilan davom etamiz
    return () => { alive = false; };
  }, [requested]);

  const active: Language = language ?? 'uz';
  setAppLocale(active);
  useEffect(() => {
    if (!language) return;
    localStorage.setItem('crm-language', language);
    document.documentElement.lang = language === 'uz-Cyrl' ? 'uz-Cyrl' : language;
  }, [language]);

  const value = useMemo<I18nContextType>(() => {
    const dict = loaded[active] ?? uzDictionary;
    return {
      language: active,
      setLanguage: setRequested,
      t: (key: string, params?: Record<string, string | number>) => {
        const raw = dict[key] ?? uzDictionary[key] ?? key;
        return params ? raw.replace(/\{(\w+)\}/g, (_, n) => String(params[n] ?? `{${n}}`)) : raw;
      },
    };
  }, [active]);

  useEffect(() => installValidationMessages(value.t), [value]);

  if (!language) return null;
  return <I18nContext.Provider value={value}>{children}</I18nContext.Provider>;
}

export function useI18n() {
  const context = useContext(I18nContext);
  if (!context) {
    throw new Error('useI18n must be used within an I18nProvider');
  }
  return context;
}
