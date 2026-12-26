import React, { useState } from 'react';
import { DateInput } from '../../components/DateInput';
import { useMutation } from '@tanstack/react-query';
import { Trash2 } from 'lucide-react';
import { CurrencySelect } from '../../components/CurrencySelect';
import { useCurrencies, useRefreshMoney } from '../../frontend/hooks/useCurrencies';
import { api } from '../../lib/api';
import { useI18n } from '../../lib/i18n';
import { Section, Notice, selectClass, inputClass, btnPrimary } from './ui';
import { askConfirm } from '../../components/ui/dialog';

export function RatesSetting({ canEdit }: { canEdit: boolean }) {
  const { t } = useI18n();
  const { data } = useCurrencies();
  const refresh = useRefreshMoney();
  const [picked, setPicked] = useState('');
  const [date, setDate] = useState(() => new Date().toLocaleDateString('sv-SE'));
  const [rate, setRate] = useState('');
  const base = data?.base ?? 'USD';
  const currency = picked || data?.missing[0] || (base === 'USD' ? 'EUR' : 'USD');
  const save = useMutation({
    mutationFn: async () => api.put('/currencies/rates', { currency, date, rate: Number(rate.replace(',', '.')) }),
    onSuccess: () => { setRate(''); refresh(); },
  });
  const remove = useMutation({
    mutationFn: async (r: { currency: string; date: string }) => api.delete(`/currencies/rates/${r.currency}/${r.date}`),
    onSuccess: refresh,
  });

  return (
    <Section title={t('fx.title')} hint={t('fx.hint', { base })}>
      <Notice error={save.error ?? remove.error} />
      {!!data?.missing.length && <p className="text-sm text-amber-300">{t('fx.missingShort', { list: data.missing.join(', ') })}</p>}
      {canEdit && (
        <form className="flex flex-wrap items-center gap-2" onSubmit={(e) => { e.preventDefault(); save.mutate(); }}>
          <span className="text-sm text-white/70">1</span>
          <CurrencySelect short className={selectClass} value={currency} onChange={setPicked} />
          <span className="text-sm text-white/70">=</span>
          <input required inputMode="decimal" pattern="[0-9]+([.,][0-9]+)?" placeholder={t('fx.rate')} aria-label={t('fx.rate')} value={rate} onChange={(e) => setRate(e.target.value)} className={`${inputClass} w-36`} />
          <span className="text-sm text-white/70">{base}</span>
          <DateInput required aria-label={t('fx.date')} value={date} onChange={setDate} className={`${inputClass} w-36`} />
          <button type="submit" disabled={save.isPending || currency === base} className={btnPrimary}>{t('fx.save')}</button>
        </form>
      )}
      {data && data.rates.length === 0 ? <p className="text-xs text-white/40">{t('fx.none')}</p> : (
        <div className="max-h-64 overflow-y-auto custom-scrollbar">
          <table className="w-full text-sm">
            <tbody className="divide-y divide-white/5">
              {data?.rates.map((r) => (
                <tr key={`${r.currency}-${r.date}`}>
                  <td className="py-1.5 text-white font-mono">1 {r.currency} = {r.rate} {base}</td>
                  <td className="py-1.5 text-white/50 text-right">{r.source === 'cbu' && <span className="mr-2 text-sky-300/80">{t('fx.fromCbu')}</span>}{r.date}</td>
                  <td className="py-1.5 w-10 text-right">
                    {canEdit && !r.locked && <button type="button" aria-label={t('fx.delete')} title={t('fx.delete')} onClick={() => void askConfirm({ message: t('fx.deleteConfirm', { c: r.currency, d: r.date }), danger: true }).then((ok) => ok && remove.mutate(r))} className="text-red-300/70 hover:text-red-300"><Trash2 className="size-3.5" /></button>}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
    </Section>
  );
}
