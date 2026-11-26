import React, { useState } from 'react';
import type { VatMode } from '../../frontend/hooks/useOrgAdmin';
import { useI18n } from '../../lib/i18n';
import { selectClass, inputClass } from './ui';

/** QQS yangi fakturalarga qo'llanadi; avval chiqarilganlari o'z rejimi va stavkasida qoladi. */
export function VatSetting({ mode, rate, disabled, onChange }: { mode: VatMode; rate: number; disabled: boolean; onChange: (b: { vatMode?: VatMode; vatRate?: number }) => void }) {
  const { t } = useI18n();
  const [draft, setDraft] = useState(String(rate));
  const save = () => {
    const v = Number(draft.replace(',', '.'));
    if (draft.trim() && Number.isFinite(v) && v >= 0 && v <= 100) { if (v !== rate) onChange({ vatRate: v }); } else setDraft(String(rate));
  };
  return (
    <div className="flex flex-wrap items-center justify-between gap-4 py-2">
      <span><span className="block text-sm text-white">{t('vat.title')}</span><span className="block text-xs text-white/50">{t('vat.hint')}</span></span>
      <div className="flex items-center gap-2">
        <select aria-label={t('vat.title')} className={selectClass} value={mode} disabled={disabled} onChange={(e) => onChange({ vatMode: e.target.value as VatMode })}>
          <option value="none">{t('vat.none')}</option>
          <option value="included">{t('vat.included')}</option>
          <option value="added">{t('vat.added')}</option>
        </select>
        <input aria-label={t('vat.rate')} inputMode="decimal" className={`${inputClass} w-20 text-right`} value={draft} disabled={disabled || mode === 'none'}
          onChange={(e) => setDraft(e.target.value)} onBlur={save} onKeyDown={(e) => { if (e.key === 'Enter') save(); }} />
        <span className="text-sm text-white/60">%</span>
      </div>
    </div>
  );
}
