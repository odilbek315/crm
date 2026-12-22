import React from 'react';
import { CurrencySelect } from '../../components/CurrencySelect';
import { useI18n } from '../../lib/i18n';
import { selectClass } from './ui';
import { askConfirm } from '../../components/ui/dialog';

/** Korxonaning asosiy valyutasi: hisobot va jami summalar shu valyutaga o'giriladi. */
export function CurrencySetting({ value, disabled, onChange }: { value: string; disabled: boolean; onChange: (v: string) => void }) {
  const { t } = useI18n();
  return (
    <div className="flex flex-wrap items-center justify-between gap-4 py-2">
      <span><span className="block text-sm text-white">{t('org.currency')}</span><span className="block text-xs text-white/50">{t('org.currencyHint')}</span></span>
      <CurrencySelect className={`${selectClass} max-w-xs`} value={value} disabled={disabled}
        onChange={(v) => { void askConfirm(t('org.currencyConfirm', { c: v })).then((ok) => { if (ok) onChange(v); }); }} />
    </div>
  );
}
