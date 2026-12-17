import React from 'react';
import { Check, Minus } from 'lucide-react';
import { useI18n } from '../../lib/i18n';
import { formatDateTime } from '../../lib/locale';
import { daysLeft, useBilling } from '../../frontend/hooks/useBilling';
import { Section } from './ui';

const LIMITS = ['users', 'customers', 'pipelines'] as const;

/** Tarif: amaldagi holat, foydalanish va tariflar jadvali. O'zgartirish hozircha platforma administratori orqali. */
export function BillingTab() {
  const { t } = useI18n();
  const { data } = useBilling();
  if (!data) return null;
  const p = data.plan;
  const allFeatures = Array.from(new Set(data.plans.flatMap((x) => x.features)));
  const fmtLimit = (v: number | undefined) => (v === undefined ? t('bl.unlimited') : v.toLocaleString());
  const statusText = p.status === 'trial' ? t('bl.st.trial', { days: String(daysLeft(p.trialEndsAt)) })
    : p.status === 'expired' ? t('bl.st.expired') : t(`bl.st.${p.status}`);

  return (
    <div className="space-y-6">
      <Section title={t('bl.title')} hint={t('bl.hint')}>
        <p className="text-lg text-white" data-testid="plan-name">{p.name} <span className="ml-2 text-xs rounded-full border border-white/15 px-2 py-0.5 text-white/70">{statusText}</span></p>
        {p.status === 'trial' && p.trialEndsAt && <p className="text-xs text-white/50">{t('bl.trialEnds')}: {formatDateTime(p.trialEndsAt)}</p>}
        <div className="grid gap-3 sm:grid-cols-3 pt-2">
          {LIMITS.map((k) => {
            const used = data.usage[k] ?? 0; const max = p.limits[k];
            const pct = max ? Math.min(100, Math.round((used / max) * 100)) : 0;
            return (
              <div key={k} className="rounded-lg border border-white/10 p-3" data-testid={`usage-${k}`}>
                <p className="text-xs text-white/60">{t(`bl.limit.${k}`)}</p>
                <p className="text-sm text-white">{used.toLocaleString()} / {fmtLimit(max)}</p>
                {max !== undefined && <div className="mt-2 h-1.5 rounded bg-white/10"><div className={`h-1.5 rounded ${pct >= 90 ? 'bg-rose-400' : 'bg-sky-400'}`} style={{ width: `${pct}%` }} /></div>}
              </div>
            );
          })}
        </div>
      </Section>

      <Section title={t('bl.compare')} hint={t('bl.changeHint')}>
        <div className="overflow-x-auto">
          <table className="w-full text-sm">
            <thead><tr className="text-left text-white/60">
              <th className="py-2 pr-4" />
              {data.plans.map((x) => <th key={x.code} className={`py-2 px-3 ${x.code === p.code ? 'text-sky-300' : 'text-white'}`}>{x.name}{x.code === p.code ? ` · ${t('bl.current')}` : ''}</th>)}
            </tr></thead>
            <tbody className="divide-y divide-white/5">
              <tr><td className="py-2 pr-4 text-white/60">{t('bl.price')}</td>
                {data.plans.map((x) => <td key={x.code} className="py-2 px-3 text-white">{x.priceMonthlyUzs === 0 ? t('bl.free') : x.priceMonthlyUzs ? `${x.priceMonthlyUzs.toLocaleString()} so'm` : t('bl.priceTbd')}</td>)}</tr>
              {LIMITS.map((k) => (
                <tr key={k}><td className="py-2 pr-4 text-white/60">{t(`bl.limit.${k}`)}</td>
                  {data.plans.map((x) => <td key={x.code} className="py-2 px-3 text-white">{fmtLimit(x.limits[k])}</td>)}</tr>
              ))}
              {allFeatures.map((f) => (
                <tr key={f}><td className="py-2 pr-4 text-white/60">{data.featureNames[f] ?? f}</td>
                  {data.plans.map((x) => <td key={x.code} className="py-2 px-3">{x.features.includes(f) ? <Check className="size-4 text-emerald-400" aria-label="+" /> : <Minus className="size-4 text-white/20" aria-label="-" />}</td>)}</tr>
              ))}
            </tbody>
          </table>
        </div>
      </Section>
    </div>
  );
}
