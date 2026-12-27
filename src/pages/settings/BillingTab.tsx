import React, { useState } from 'react';
import { Check, Minus, CreditCard } from 'lucide-react';
import { api } from '../../lib/api';
import { useAuth } from '../../lib/core/auth/AuthContext';
import { useMyAccess } from '../../frontend/hooks/useOrgAdmin';
import { useI18n } from '../../lib/i18n';
import { formatDateTime } from '../../lib/locale';
import { formatMoney } from '../../lib/money';
import { daysLeft, useBilling, usePayProviders, useBillingInvoices, Billing } from '../../frontend/hooks/useBilling';
import { Section, Notice, selectClass, btnPrimary } from './ui';

const LIMITS = ['users', 'customers', 'pipelines'] as const;

/** Tarif: amaldagi holat, foydalanish va tariflar jadvali. O'zgartirish hozircha platforma administratori orqali. */
export function BillingTab() {
  const { t, language } = useI18n();
  const uzs = (v: number) => formatMoney(v, 'UZS', language);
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
        {p.paidUntil && <p className="text-xs text-white/50" data-testid="paid-until">{t('bl.paidUntil')}: {formatDateTime(p.paidUntil)}</p>}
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

      <PaySection data={data} />

      <Section title={t('bl.compare')} hint={t('bl.changeHint', { section: t('bl.pay') })}>
        <div className="overflow-x-auto">
          <table className="w-full text-sm">
            <thead><tr className="text-left text-white/60">
              <th className="py-2 pr-4" />
              {data.plans.map((x) => <th key={x.code} className={`py-2 px-3 ${x.code === p.code ? 'text-sky-300' : 'text-white'}`}>{x.name}{x.code === p.code ? ` · ${t('bl.current')}` : ''}</th>)}
            </tr></thead>
            <tbody className="divide-y divide-white/5">
              <tr><td className="py-2 pr-4 text-white/60">{t('bl.price')}</td>
                {data.plans.map((x) => <td key={x.code} className="py-2 px-3 text-white">{x.priceMonthlyUzs === 0 ? t('bl.free') : x.priceMonthlyUzs ? uzs(x.priceMonthlyUzs) : t('bl.priceTbd')}</td>)}</tr>
              {LIMITS.map((k) => (
                <tr key={k}><td className="py-2 pr-4 text-white/60">{t(`bl.limit.${k}`)}</td>
                  {data.plans.map((x) => <td key={x.code} className="py-2 px-3 text-white">{fmtLimit(x.limits[k])}</td>)}</tr>
              ))}
              {allFeatures.map((f) => (
                <tr key={f}><td className="py-2 pr-4 text-white/60">{data.featureNames[f] ?? f}</td>
                  {data.plans.map((x) => <td key={x.code} className="py-2 px-3">{x.features.includes(f) ? <Check className="size-4 text-emerald-400" aria-label="+" /> : <Minus className="size-4 text-white/40" aria-label="-" />}</td>)}</tr>
              ))}
            </tbody>
          </table>
        </div>
      </Section>
    </div>
  );
}

/** Onlayn to'lov: tarif + muddat → provayder sahifasi. Faqat egasi (org.billing); narxi belgilangan tariflar. */
function PaySection({ data }: { data: Billing }) {
  const { t, language } = useI18n();
  const uzs = (v: number) => formatMoney(v, 'UZS', language);
  const { activeOrgId } = useAuth();
  const { data: access } = useMyAccess(activeOrgId);
  const canPay = !!access && 'org.billing' in access.permissions;
  const { data: providers } = usePayProviders();
  const { data: invoices = [] } = useBillingInvoices(canPay);
  const payable = data.plans.filter((x) => (x.priceMonthlyUzs ?? 0) > 0);
  const [plan, setPlan] = useState('');
  const [months, setMonths] = useState(1);
  const [error, setError] = useState<unknown>(null);
  const [busy, setBusy] = useState(false);
  const chosen = payable.find((x) => x.code === (plan || data.plan.subscribedPlan)) ?? payable[0];
  const enabled = (['payme', 'click'] as const).filter((k) => providers?.[k]);
  if (!canPay) return null;

  const pay = async (provider: 'payme' | 'click') => {
    if (!chosen) return;
    setBusy(true); setError(null);
    try {
      const r = (await api.post('/billing/checkout', { plan: chosen.code, months, provider })).data as { url: string };
      window.location.assign(r.url);
    } catch (e) { setError(e); setBusy(false); }
  };

  return (
    // To'lov mavjud bo'lmasa, "Payme/Click orqali to'lang" degan izoh ko'rsatilmaydi (aks holda pastdagi xabarga zid)
    <Section title={t('bl.pay')} hint={payable.length > 0 && enabled.length > 0 ? t('bl.payHint') : undefined}>
      <Notice error={error} />
      {payable.length === 0 || enabled.length === 0 ? (
        <p className="text-sm text-white/50" data-testid="pay-unavailable">{payable.length === 0 ? t('bl.noPrices') : t('bl.noProviders')}</p>
      ) : (
        <div className="flex flex-wrap items-center gap-3" data-testid="pay-form">
          <select aria-label={t('bl.payPlan')} className={selectClass} value={chosen?.code} onChange={(e) => setPlan(e.target.value)}>
            {payable.map((x) => <option key={x.code} value={x.code}>{x.name} — {t('bl.perMonth', { price: uzs(x.priceMonthlyUzs!) })}</option>)}
          </select>
          <select aria-label={t('bl.payMonths')} className={selectClass} value={months} onChange={(e) => setMonths(Number(e.target.value))}>
            {[1, 3, 6, 12].map((m) => <option key={m} value={m}>{t('bl.months', { n: String(m) })}</option>)}
          </select>
          <span className="text-white" data-testid="pay-total">{uzs((chosen?.priceMonthlyUzs ?? 0) * months)}</span>
          {enabled.map((k) => (
            <button key={k} type="button" className={btnPrimary} disabled={busy} onClick={() => pay(k)}>
              <CreditCard className="size-4 inline mr-1" />{k === 'payme' ? 'Payme' : 'Click'}
            </button>
          ))}
        </div>
      )}
      {invoices.length > 0 && (
        <table className="w-full text-xs mt-3" data-testid="billing-invoices">
          <tbody>
            {invoices.map((i) => (
              <tr key={i.id} className="border-t border-white/5">
                <td className="py-1.5 pr-2 text-white/50">№ {i.number}</td>
                <td className="pr-2 text-white/80">{data.plans.find((x) => x.code === i.plan)?.name ?? i.plan} · {t('bl.months', { n: String(i.months) })}</td>
                <td className="pr-2 text-white">{uzs(i.amount)}</td>
                <td className={`pr-2 ${i.status === 'paid' ? 'text-emerald-300' : i.status === 'pending' ? 'text-amber-300' : 'text-white/40'}`}>{t(`bl.inv.${i.status}`)}</td>
                <td className="text-white/50">{i.paidAt ? formatDateTime(i.paidAt) : formatDateTime(i.createdAt)}</td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
    </Section>
  );
}
