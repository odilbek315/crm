import { useI18n } from '../../lib/i18n';
import { selectClass } from './ui';

const COMMON = ['UZS', 'USD', 'EUR', 'RUB', 'KZT', 'KGS', 'TJS', 'TMT', 'CNY', 'TRY', 'AED', 'GBP'];
const ALL: string[] = (Intl as unknown as { supportedValuesOf?: (k: string) => string[] }).supportedValuesOf?.('currency') ?? COMMON;

/** Korxona valyutasi: tez-tez ishlatiladiganlari tepada, qolgan barcha ISO kodlar pastda. */
export function CurrencySetting({ value, disabled, onChange }: { value: string; disabled: boolean; onChange: (v: string) => void }) {
  const { t, language } = useI18n();
  let names: Intl.DisplayNames | null = null;
  try { names = new Intl.DisplayNames([language === 'en' ? 'en' : 'ru'], { type: 'currency' }); } catch { /* nomsiz ko'rsatiladi */ }
  const option = (c: string) => <option key={c} value={c}>{c}{names ? ` — ${names.of(c)}` : ''}</option>;
  return (
    <label className="flex flex-wrap items-center justify-between gap-4 py-2">
      <span><span className="block text-sm text-white">{t('org.currency')}</span><span className="block text-xs text-white/50">{t('org.currencyHint')}</span></span>
      <select className={`${selectClass} max-w-xs`} value={value} disabled={disabled}
        onChange={(e) => { if (window.confirm(t('org.currencyConfirm', { c: e.target.value }))) onChange(e.target.value); }}>
        <optgroup label={t('org.currencyCommon')}>{COMMON.map(option)}</optgroup>
        <optgroup label={t('org.currencyAll')}>{ALL.filter((c) => !COMMON.includes(c)).map(option)}</optgroup>
      </select>
    </label>
  );
}
