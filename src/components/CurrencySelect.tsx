import React from 'react';
import { useI18n, type Language } from '../lib/i18n';
import { latinToCyrillicUz } from '../lib/translit';

const COMMON = ['UZS', 'USD', 'EUR', 'RUB', 'KZT', 'KGS', 'TJS', 'TMT', 'CNY', 'TRY', 'AED', 'GBP'];
const ALL: string[] = (Intl as unknown as { supportedValuesOf?: (k: string) => string[] }).supportedValuesOf?.('currency') ?? COMMON;

/** Ko'p ishlatiladigan valyutalarning o'zbekcha nomlari (kirillchasi transliteratsiya bilan). */
const UZ_NAMES: Record<string, string> = {
  UZS: "O'zbekiston so'mi", USD: 'AQSH dollari', EUR: 'Yevro', RUB: 'Rossiya rubli', KZT: "Qozog'iston tengesi", KGS: "Qirg'iziston somi",
  TJS: 'Tojikiston somoniysi', TMT: 'Turkmaniston manati', CNY: 'Xitoy yuani', TRY: 'Turk lirasi', AED: 'BAA dirhami', GBP: 'Angliya funt sterlingi',
};

/**
 * Valyuta nomi interfeys tilida. O'zbekchada ko'p ishlatiladiganlari o'z lug'atimizdan; qolganlari brauzer haqiqiy
 * o'zbekcha nom bersagina, aks holda faqat kod (boshqa tilga o'tib ketmaydi).
 */
function currencyNamer(language: Language): ((c: string) => string | null) | null {
  const make = (l: string) => { try { return new Intl.DisplayNames([l], { type: 'currency' }); } catch { return null; } };
  if (language === 'uz' || language === 'uz-Cyrl') {
    // Chrome "uz" ni qabul qiladi-yu, valyuta nomlarini inglizcha qaytaradi — inglizchaga teng nom qabul qilinmaydi
    const uz = make(language === 'uz-Cyrl' ? 'uz-Cyrl' : 'uz'), en = make('en');
    const cyr = language === 'uz-Cyrl';
    return (c) => {
      const own = UZ_NAMES[c];
      if (own) return cyr ? latinToCyrillicUz(own) : own;
      const n = uz?.of(c);
      return n && n !== c && n !== en?.of(c) ? n : null;
    };
  }
  const d = make(language === 'en' ? 'en' : language);
  return d ? (c) => { const n = d.of(c); return n && n !== c ? n : null; } : null;
}

/** Istalgan ISO 4217 valyutasi: tez-tez ishlatiladiganlari tepada. */
export function CurrencySelect({ value, onChange, className, disabled, id, short }: {
  value: string; onChange: (v: string) => void; className?: string; disabled?: boolean; id?: string; short?: boolean;
}) {
  const { t, language } = useI18n();
  const label = short ? null : currencyNamer(language);
  const option = (c: string) => { const n = label?.(c); return <option key={c} value={c} className="bg-surface">{c}{n ? ` — ${n}` : ''}</option>; };
  return (
    <select id={id} aria-label={t('org.currency')} className={className} value={value} disabled={disabled} onChange={(e) => onChange(e.target.value)}>
      <optgroup label={t('org.currencyCommon')}>{COMMON.map(option)}</optgroup>
      <optgroup label={t('org.currencyAll')}>{ALL.filter((c) => !COMMON.includes(c)).map(option)}</optgroup>
    </select>
  );
}
