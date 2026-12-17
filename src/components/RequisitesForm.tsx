import React, { useEffect, useState } from 'react';
import { useI18n } from '../lib/i18n';
import { Notice, inputClass, btnPrimary } from '../pages/settings/ui';

export type RequisiteKey = 'tin' | 'pinfl' | 'legalName' | 'legalAddress' | 'bankAccount' | 'bankMfo' | 'vatRegCode' | 'director' | 'accountant';
const DIGITS: Partial<Record<RequisiteKey, number>> = { tin: 9, pinfl: 14, bankAccount: 20, bankMfo: 5, vatRegCode: 12 };

/** E-faktura rekvizitlari (mijoz yoki korxona). Raqamli maydonlar uzunligi brauzerda ham, serverda ham tekshiriladi. */
export function RequisitesForm({ fields, initial, canEdit, onSave }: {
  fields: RequisiteKey[];
  initial: Partial<Record<RequisiteKey, string | null>>;
  canEdit: boolean;
  onSave: (body: Record<RequisiteKey, string | null>) => Promise<unknown>;
}) {
  const { t } = useI18n();
  const [v, setV] = useState<Partial<Record<RequisiteKey, string>>>({});
  const [error, setError] = useState<unknown>(null);
  const [ok, setOk] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const initialKey = JSON.stringify(initial);
  useEffect(() => {
    setV(Object.fromEntries(fields.map((f) => [f, initial[f] ?? ''])));
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [initialKey]);

  const invalid = fields.find((f) => DIGITS[f] && v[f] && !new RegExp(`^[0-9]{${DIGITS[f]}}$`).test(v[f]!.trim()));
  const submit = async (e: React.FormEvent) => {
    e.preventDefault();
    setBusy(true); setError(null); setOk(null);
    try {
      await onSave(Object.fromEntries(fields.map((f) => [f, v[f]?.trim() ? v[f]!.trim() : null])) as Record<RequisiteKey, string | null>);
      setOk(t('c.saved'));
    } catch (err) { setError(err); } finally { setBusy(false); }
  };

  return (
    <form onSubmit={submit} className="grid sm:grid-cols-2 gap-3" data-testid="requisites">
      {fields.map((f) => (
        <label key={f} className={`text-xs text-white/60 space-y-1 ${f === 'legalName' || f === 'legalAddress' ? 'sm:col-span-2' : ''}`}>
          <span>{t(`rq.${f}`)}{DIGITS[f] ? ` (${t('rq.digits', { n: String(DIGITS[f]) })})` : ''}</span>
          <input className={`${inputClass} w-full`} value={v[f] ?? ''} disabled={!canEdit} inputMode={DIGITS[f] ? 'numeric' : undefined}
            maxLength={DIGITS[f] ?? (f === 'legalAddress' ? 500 : 300)} onChange={(e) => setV({ ...v, [f]: e.target.value })} />
        </label>
      ))}
      <div className="sm:col-span-2 space-y-2">
        {invalid && <p className="text-xs text-amber-300">{t('rq.invalid', { f: t(`rq.${invalid}`), n: String(DIGITS[invalid]) })}</p>}
        <Notice error={error} ok={ok} />
        {canEdit && <button type="submit" className={btnPrimary} disabled={busy || !!invalid}>{t('c.save')}</button>}
      </div>
    </form>
  );
}
