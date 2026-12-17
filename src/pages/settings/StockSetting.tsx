import React, { useEffect, useState } from 'react';
import { useI18n } from '../../lib/i18n';
import { formatDateTime } from '../../lib/locale';
import { useSetStockPolicy, useStockPolicy, type StockMode, type StockTrigger } from '../../frontend/hooks/useStock';
import { Section, Notice, selectClass, inputClass, btnPrimary } from './ui';

/** Ombor rejimi: off / crm / external. O'zgarish tarixda saqlanadi, fakturalar o'z nusxasi bo'yicha ishlaydi. */
export function StockSetting({ canEdit }: { canEdit: boolean }) {
  const { t } = useI18n();
  const { data } = useStockPolicy();
  const set = useSetStockPolicy();
  const [mode, setMode] = useState<StockMode>('crm');
  const [trigger, setTrigger] = useState<StockTrigger>('issue');
  const [allowNegative, setAllowNegative] = useState(false);
  const [from, setFrom] = useState('');
  const [ok, setOk] = useState<string | null>(null);

  useEffect(() => {
    if (!data) return;
    setMode(data.current.mode); setTrigger(data.current.trigger); setAllowNegative(data.current.allowNegative);
  }, [data]);

  if (!data) return null;
  const cur = data.current;
  const describe = (p: { mode: StockMode; trigger: StockTrigger; allowNegative: boolean }) =>
    p.mode === 'crm' ? `${t('stk.mode.crm')} · ${t(`stk.trigger.${p.trigger}`)}${p.allowNegative ? ` · ${t('stk.negativeAllowed')}` : ''}` : t(`stk.mode.${p.mode}`);
  const changed = mode !== cur.mode || (mode === 'crm' && (trigger !== cur.trigger || allowNegative !== cur.allowNegative)) || !!from;

  const save = (e: React.FormEvent) => {
    e.preventDefault(); setOk(null);
    set.mutate({ mode, trigger, allowNegative, effectiveFrom: from ? new Date(from).toISOString() : null },
      { onSuccess: () => { setOk(from ? t('stk.scheduledOk') : t('stk.savedOk')); setFrom(''); } });
  };

  return (
    <Section title={t('stk.title')} hint={t('stk.hint')}>
      <p className="text-sm text-white" data-testid="stock-current">{t('stk.current')}: <b>{describe(cur)}</b></p>
      {data.scheduled.map((s) => (
        <p key={s.effectiveFrom} className="text-xs text-amber-300">{t('stk.scheduled')}: {describe(s)} — {formatDateTime(s.effectiveFrom!)}</p>
      ))}
      {canEdit && (
        <form className="space-y-3 pt-2" onSubmit={save}>
          <Notice error={set.error} ok={ok} />
          <div className="grid gap-3 sm:grid-cols-2">
            <label className="text-xs text-white/70">{t('stk.mode')}
              <select className={`${selectClass} mt-1 w-full`} value={mode} onChange={(e) => setMode(e.target.value as StockMode)} aria-label={t('stk.mode')}>
                {(['crm', 'external', 'off'] as const).map((m) => <option key={m} value={m}>{t(`stk.mode.${m}`)}</option>)}
              </select>
            </label>
            {mode === 'crm' && (
              <label className="text-xs text-white/70">{t('stk.trigger')}
                <select className={`${selectClass} mt-1 w-full`} value={trigger} onChange={(e) => setTrigger(e.target.value as StockTrigger)} aria-label={t('stk.trigger')}>
                  {(['issue', 'payment'] as const).map((x) => <option key={x} value={x}>{t(`stk.trigger.${x}`)}</option>)}
                </select>
              </label>
            )}
          </div>
          <p className="text-xs text-white/50">{t(`stk.modeHint.${mode}`)}</p>
          {mode === 'crm' && (
            <label className="flex items-center gap-2 text-sm text-white">
              <input type="checkbox" className="size-4 accent-sky-500" checked={allowNegative} onChange={(e) => setAllowNegative(e.target.checked)} />
              {t('stk.allowNegative')}
            </label>
          )}
          <label className="block text-xs text-white/70">{t('stk.effectiveFrom')}
            <input type="datetime-local" className={`${inputClass} mt-1`} value={from} onChange={(e) => setFrom(e.target.value)} aria-label={t('stk.effectiveFrom')} />
          </label>
          {mode !== cur.mode && (data.pendingPaymentInvoices > 0 || data.issuedNotPaidInvoices > 0) && (
            <p className="text-xs text-amber-300" role="status">
              {t('stk.inFlight').replace('{a}', String(data.pendingPaymentInvoices)).replace('{b}', String(data.issuedNotPaidInvoices))}
            </p>
          )}
          <button className={btnPrimary} disabled={!changed || set.isPending}>{t('stk.save')}</button>
        </form>
      )}
      {data.history.length > 0 && (
        <details className="pt-2 text-xs text-white/60">
          <summary className="cursor-pointer">{t('stk.history')}</summary>
          <ul className="mt-2 space-y-1">
            {data.history.map((h) => (
              <li key={h.createdAt}>{formatDateTime(h.createdAt)} · {h.createdBy ?? '—'} · {describe(h)} · {t('stk.from')} {formatDateTime(h.effectiveFrom!)}</li>
            ))}
          </ul>
        </details>
      )}
    </Section>
  );
}
