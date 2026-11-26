import React from 'react';
import { useI18n } from '../lib/i18n';

const COMMON = ['UZS', 'USD', 'EUR', 'RUB', 'KZT', 'KGS', 'TJS', 'TMT', 'CNY', 'TRY', 'AED', 'GBP'];
const ALL: string[] = (Intl as unknown as { supportedValuesOf?: (k: string) => string[] }).supportedValuesOf?.('currency') ?? COMMON;

/** Istalgan ISO 4217 valyutasi: tez-tez ishlatiladiganlari tepada. */
export function CurrencySelect({ value, onChange, className, disabled, id, short }: {
  value: string; onChange: (v: string) => void; className?: string; disabled?: boolean; id?: string; short?: boolean;
}) {
  const { t, language } = useI18n();
  let names: Intl.DisplayNames | null = null;
  try { if (!short) names = new Intl.DisplayNames([language === 'en' ? 'en' : 'ru'], { type: 'currency' }); } catch { /* nomsiz ko'rsatiladi */ }
  const option = (c: string) => <option key={c} value={c} className="bg-[#0a0a0a]">{c}{names ? ` — ${names.of(c)}` : ''}</option>;
  return (
    <select id={id} aria-label={t('org.currency')} className={className} value={value} disabled={disabled} onChange={(e) => onChange(e.target.value)}>
      <optgroup label={t('org.currencyCommon')}>{COMMON.map(option)}</optgroup>
      <optgroup label={t('org.currencyAll')}>{ALL.filter((c) => !COMMON.includes(c)).map(option)}</optgroup>
    </select>
  );
}
