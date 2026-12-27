import { dataLabel } from '../lib/i18n-util';
import React, { useMemo, useState } from 'react';
import { DateInput } from '../components/DateInput';
import { Link } from 'react-router-dom';
import { Copy, Trash2 } from 'lucide-react';
import { useI18n } from '../lib/i18n';
import { useMoney } from '../lib/money';
import { formatDateTime } from '../lib/locale';
import { useCan } from '../frontend/hooks/useCan';
import { useFeature } from '../frontend/hooks/useBilling';
import {
  SOURCE_KINDS, publicFormUrl, sourceName, useDeleteWebForm, useLeadSources, useSaveLeadSource, useSaveWebForm, useSetSpend,
  useSourceReport, useSpend, useWebForms, type SourceKind, type WebForm,
} from '../frontend/hooks/useLeadSources';
import { Notice, Section, btnDanger, btnGhost, btnPrimary, inputClass, selectClass } from './settings/ui';
import { askConfirm } from '../components/ui/dialog';

type Tab = 'report' | 'channels' | 'spend' | 'forms';
const iso = (d: Date) => `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`;
const FORM_FIELDS = ['name', 'email', 'phone', 'company', 'message'] as const;

/** Lid manbalari: qaysi kanaldan qancha lid, konversiya, reklama xarajati va lid narxi; kanallar, xarajat va sayt formalari. */
export function LeadSourcesPage() {
  const { t } = useI18n();
  const can = useCan();
  const has = useFeature();
  const tabs: Tab[] = ['report', 'channels', ...(can('analytics.read') ? ['spend' as const] : []), ...(can('integrations.manage') ? ['forms' as const] : [])];
  const [tab, setTab] = useState<Tab>('report');

  return (
    <div className="space-y-6">
      <div>
        <h1 className="text-3xl font-display font-bold tracking-tight text-white glow-text">{t('lsrc.title')}</h1>
        <p className="text-white/60 mt-1 text-sm">{t('lsrc.sub')}</p>
      </div>
      {!has('lead_sources') && (
        <p role="status" data-testid="plan-locked" className="rounded-lg border border-amber-500/30 bg-amber-500/10 px-4 py-2 text-sm text-amber-200">
          {t('lsrc.locked')} <Link to="/settings?tab=billing" className="underline">{t('bl.open')}</Link>
        </p>
      )}
      <div role="tablist" className="flex gap-2 border-b border-white/10">
        {tabs.map((x) => (
          <button key={x} role="tab" aria-selected={tab === x} onClick={() => setTab(x)}
            className={`px-4 py-2 text-sm -mb-px border-b-2 transition-colors ${tab === x ? 'border-sky-400 text-white' : 'border-transparent text-white/60 hover:text-white'}`}>
            {t(`lsrc.tab.${x}`)}
          </button>
        ))}
      </div>
      {tab === 'report' && (has('lead_sources') ? <Report /> : null)}
      {tab === 'channels' && <Channels />}
      {tab === 'spend' && <Spend />}
      {tab === 'forms' && <Forms />}
    </div>
  );
}

function Report() {
  const { t } = useI18n();
  const { money } = useMoney();
  const sources = useLeadSources();
  const now = new Date();
  const [from, setFrom] = useState(iso(new Date(now.getFullYear(), now.getMonth(), 1)));
  const [to, setTo] = useState(iso(now));
  const { data, error, isLoading } = useSourceReport(from, to);
  const pct = (v: number | null) => (v === null ? '—' : `${v}%`);
  const m = (v: number | null) => (v === null ? '—' : money(v));

  return (
    <Section title={t('lsrc.report')} hint={t('lsrc.reportHint')}>
      <div className="flex flex-wrap items-end gap-3">
        <label className="text-xs text-white/60">{t('lsrc.from')}<span className="block mt-1"><DateInput className={`${inputClass} w-36`} required value={from} max={to || undefined} onChange={(v) => { if (v) setFrom(v); }} /></span></label>
        <label className="text-xs text-white/60">{t('lsrc.to')}<span className="block mt-1"><DateInput className={`${inputClass} w-36`} required value={to} min={from || undefined} onChange={(v) => { if (v) setTo(v); }} /></span></label>
      </div>
      <Notice error={error} />
      {isLoading && <p className="text-sm text-white/50">…</p>}
      {data && (
        <>
          <div className="grid gap-3 sm:grid-cols-4">
            {([['leads', data.totals.leads], ['converted', data.totals.converted], ['spend', data.totals.spend === null ? '—' : money(data.totals.spend)],
              ['wonValue', money(data.totals.wonValue)]] as const).map(([k, v]) => (
              <div key={k} className="rounded-lg border border-white/10 p-3" data-testid={`total-${k}`}>
                <p className="text-xs text-white/60">{t(`lsrc.col.${k}`)}</p><p className="text-lg text-white">{v}</p>
              </div>
            ))}
          </div>
          <div className="overflow-x-auto">
            <table className="w-full text-sm" data-testid="source-report">
              <thead className="text-xs text-white/50 text-left">
                <tr>{['source', 'leads', 'converted', 'conversionRate', 'spend', 'costPerLead', 'costPerConversion', 'wonValue', 'roi'].map((c) =>
                  <th key={c} className={`py-2 px-2 font-medium ${c === 'source' ? '' : 'text-right'}`}>{t(`lsrc.col.${c}`)}</th>)}</tr>
              </thead>
              <tbody className="divide-y divide-white/5 text-white/90">
                {data.rows.length === 0 && <tr><td colSpan={9} className="py-6 text-center text-white/40">{t('lsrc.empty')}</td></tr>}
                {data.rows.map((r) => (
                  <tr key={r.source || '-'} data-testid={`row-${r.source || 'none'}`}>
                    <td className="py-2 px-2">{r.source ? (r.name ? dataLabel(t, r.name) : sourceName(sources.data, r.source)) : <span className="text-white/40">{t('lsrc.none')}</span>}</td>
                    <td className="py-2 px-2 text-right">{r.leads}</td>
                    <td className="py-2 px-2 text-right">{r.converted}</td>
                    <td className="py-2 px-2 text-right">{pct(r.conversionRate)}</td>
                    <td className="py-2 px-2 text-right">{m(r.spend)}</td>
                    <td className="py-2 px-2 text-right" data-testid="cpl">{m(r.costPerLead)}</td>
                    <td className="py-2 px-2 text-right">{m(r.costPerConversion)}</td>
                    <td className="py-2 px-2 text-right">{data.dealsVisible ? money(r.wonValue) : '—'}</td>
                    <td className={`py-2 px-2 text-right ${r.roi === null ? '' : r.roi >= 0 ? 'text-emerald-300' : 'text-rose-300'}`}>{pct(r.roi)}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
          {data.campaigns.length > 0 && (
            <div>
              <h4 className="text-sm text-white/80 mb-2">{t('lsrc.campaigns')}</h4>
              <table className="w-full text-sm">
                <thead className="text-xs text-white/50 text-left"><tr><th className="py-1 px-2">{t('lsrc.col.source')}</th><th className="py-1 px-2">utm_campaign</th>
                  <th className="py-1 px-2 text-right">{t('lsrc.col.leads')}</th><th className="py-1 px-2 text-right">{t('lsrc.col.converted')}</th></tr></thead>
                <tbody className="divide-y divide-white/5 text-white/90">
                  {data.campaigns.map((c) => (
                    <tr key={`${c.source}:${c.campaign}`}><td className="py-1 px-2">{sourceName(sources.data, c.source) ?? '—'}</td><td className="py-1 px-2">{c.campaign}</td>
                      <td className="py-1 px-2 text-right">{c.leads}</td><td className="py-1 px-2 text-right">{c.converted}</td></tr>
                  ))}
                </tbody>
              </table>
            </div>
          )}
        </>
      )}
    </Section>
  );
}

function Channels() {
  const { t } = useI18n();
  const can = useCan();
  const { data = [] } = useLeadSources();
  const save = useSaveLeadSource();
  const [name, setName] = useState('');
  const [kind, setKind] = useState<SourceKind>('ads');
  const [ok, setOk] = useState<string | null>(null);
  const write = can('leads.write');

  return (
    <Section title={t('lsrc.channels')} hint={t('lsrc.channelsHint')}>
      {write && (
        <form className="flex flex-wrap items-end gap-2" onSubmit={(e) => {
          e.preventDefault(); setOk(null);
          save.mutate({ name: name.trim(), kind }, { onSuccess: () => { setName(''); setOk(t('lsrc.added')); } });
        }}>
          <label className="text-xs text-white/60">{t('lsrc.name')}<input className={`${inputClass} block mt-1`} required maxLength={100} value={name} onChange={(e) => setName(e.target.value)} /></label>
          <label className="text-xs text-white/60">{t('lsrc.kind')}
            <select className={`${selectClass} block mt-1`} value={kind} onChange={(e) => setKind(e.target.value as SourceKind)}>
              {SOURCE_KINDS.map((k) => <option key={k} value={k} className="bg-surface">{t(`lsrc.k.${k}`)}</option>)}
            </select>
          </label>
          <button className={btnPrimary} disabled={save.isPending}>{t('lsrc.add')}</button>
        </form>
      )}
      <Notice error={save.error} ok={ok} />
      <table className="w-full text-sm" data-testid="channels">
        <thead className="text-xs text-white/50 text-left"><tr><th className="py-2">{t('lsrc.name')}</th><th>{t('lsrc.code')}</th><th>{t('lsrc.kind')}</th><th className="text-right">{t('lsrc.active')}</th></tr></thead>
        <tbody className="divide-y divide-white/5 text-white/90">
          {data.map((s) => (
            <tr key={s.id} className={s.isActive ? '' : 'opacity-50'}>
              <td className="py-2">{s.name}{s.isSystem && <span className="ml-2 text-[11px] text-white/40">{t('lsrc.system')}</span>}</td>
              <td className="font-mono text-xs text-white/60">{s.code}</td>
              <td>{t(`lsrc.k.${s.kind}`)}</td>
              <td className="text-right">
                <input type="checkbox" aria-label={`${t('lsrc.active')}: ${s.name}`} checked={s.isActive} disabled={!write || save.isPending}
                  onChange={(e) => save.mutate({ id: s.id, isActive: e.target.checked })} />
              </td>
            </tr>
          ))}
        </tbody>
      </table>
    </Section>
  );
}

function Spend() {
  const { t } = useI18n();
  const can = useCan();
  const has = useFeature();
  const { money } = useMoney();
  const sources = useLeadSources();
  const [year, setYear] = useState(new Date().getFullYear());
  const { data = [] } = useSpend(year);
  const set = useSetSpend();
  const now = new Date();
  const [month, setMonth] = useState(`${now.getFullYear()}-${String(now.getMonth() + 1).padStart(2, '0')}`);
  const [source, setSource] = useState('');
  const [amount, setAmount] = useState('');
  const [ok, setOk] = useState<string | null>(null);
  const edit = can('integrations.manage') && has('lead_sources');
  const active = (sources.data ?? []).filter((s) => s.isActive);

  return (
    <Section title={t('lsrc.spend')} hint={t('lsrc.spendHint')}>
      {edit && (
        <form className="flex flex-wrap items-end gap-2" onSubmit={(e) => {
          e.preventDefault(); setOk(null);
          set.mutate({ source, month, amount: Number(amount) }, { onSuccess: () => { setAmount(''); setOk(t('lsrc.saved')); } });
        }}>
          <label className="text-xs text-white/60">{t('lsrc.month')}<input type="month" required className={`${inputClass} block mt-1`} value={month} onChange={(e) => setMonth(e.target.value)} /></label>
          <label className="text-xs text-white/60">{t('lsrc.col.source')}
            <select required className={`${selectClass} block mt-1`} value={source} onChange={(e) => setSource(e.target.value)}>
              <option value="" className="bg-surface">—</option>
              {active.map((s) => <option key={s.code} value={s.code} className="bg-surface">{s.name}</option>)}
            </select>
          </label>
          <label className="text-xs text-white/60">{t('lsrc.amount')}<input type="number" min={0} step="any" required className={`${inputClass} block mt-1 w-40`} value={amount} onChange={(e) => setAmount(e.target.value)} /></label>
          <button className={btnPrimary} disabled={set.isPending}>{t('lsrc.save')}</button>
        </form>
      )}
      <Notice error={set.error} ok={ok} />
      <div className="flex items-center gap-2 text-sm text-white/70">
        <button className={btnGhost} onClick={() => setYear(year - 1)} aria-label="-1">‹</button><span>{year}</span>
        <button className={btnGhost} onClick={() => setYear(year + 1)} aria-label="+1">›</button>
      </div>
      <table className="w-full text-sm" data-testid="spend-table">
        <thead className="text-xs text-white/50 text-left"><tr><th className="py-2">{t('lsrc.month')}</th><th>{t('lsrc.col.source')}</th><th className="text-right">{t('lsrc.amount')}</th><th /></tr></thead>
        <tbody className="divide-y divide-white/5 text-white/90">
          {data.length === 0 && <tr><td colSpan={4} className="py-6 text-center text-white/40">{t('lsrc.noSpend')}</td></tr>}
          {data.map((r) => (
            <tr key={`${r.source}:${r.month}`}>
              <td className="py-2">{r.month}</td><td>{sourceName(sources.data, r.source)}</td><td className="text-right">{money(r.amount)}</td>
              <td className="text-right">{edit && <button className="p-1 text-white/50 hover:text-rose-300" aria-label={t('lsrc.remove')} onClick={() => set.mutate({ source: r.source, month: r.month, amount: 0 })}><Trash2 className="size-4" /></button>}</td>
            </tr>
          ))}
        </tbody>
      </table>
    </Section>
  );
}

function embedCode(f: WebForm, t: (k: string) => string) {
  const field = (n: string) => n === 'message'
    ? `  <textarea name="message" placeholder="${t('lsrc.f.message')}"></textarea>`
    : `  <input name="${n}"${n === 'email' ? ' type="email"' : n === 'phone' ? ' type="tel"' : ''} placeholder="${t(`lsrc.f.${n}`)}">`;
  return `<form action="${publicFormUrl(f.publicKey)}" method="POST">
${f.fields.map(field).join('\n')}
  <input name="website" style="display:none" tabindex="-1" autocomplete="off">
  <button type="submit">${t('lsrc.send')}</button>
</form>
<script>(function(f,p){['utm_source','utm_medium','utm_campaign','utm_term','utm_content'].forEach(function(k){if(p.get(k))add(k,p.get(k))});
add('page',location.href);add('referrer',document.referrer);
function add(n,v){var i=document.createElement('input');i.type='hidden';i.name=n;i.value=v;f.appendChild(i)}})(document.currentScript.previousElementSibling,new URLSearchParams(location.search));</script>`;
}

function Forms() {
  const { t } = useI18n();
  const has = useFeature();
  const { data = [] } = useWebForms();
  const sources = useLeadSources();
  const save = useSaveWebForm();
  const del = useDeleteWebForm();
  const [name, setName] = useState('');
  const [fields, setFields] = useState<string[]>(['name', 'phone', 'email', 'message']);
  const [origins, setOrigins] = useState('');
  const [source, setSource] = useState('web_form');
  const [open, setOpen] = useState<string | null>(null);
  const [copied, setCopied] = useState<string | null>(null);
  const active = useMemo(() => (sources.data ?? []).filter((s) => s.isActive), [sources.data]);

  return (
    <Section title={t('lsrc.forms')} hint={t('lsrc.formsHint')}>
      {has('lead_sources') && (
        <form className="space-y-3" onSubmit={(e) => {
          e.preventDefault();
          const allowedOrigins = origins.split(/[\s,]+/).map((x) => x.trim()).filter(Boolean);
          save.mutate({ name: name.trim(), fields, source, allowedOrigins }, { onSuccess: (r: { id: string }) => { setName(''); setOrigins(''); setOpen(r.id); } });
        }}>
          <div className="flex flex-wrap items-end gap-2">
            <label className="text-xs text-white/60">{t('lsrc.formName')}<input className={`${inputClass} block mt-1`} required maxLength={100} value={name} onChange={(e) => setName(e.target.value)} /></label>
            <label className="text-xs text-white/60">{t('lsrc.col.source')}
              <select className={`${selectClass} block mt-1`} value={source} onChange={(e) => setSource(e.target.value)}>
                {active.map((s) => <option key={s.code} value={s.code} className="bg-surface">{s.name}</option>)}
              </select>
            </label>
            <label className="text-xs text-white/60 flex-1 min-w-[220px]">{t('lsrc.origins')}
              <input className={`${inputClass} block mt-1 w-full`} placeholder="https://mysite.uz" value={origins} onChange={(e) => setOrigins(e.target.value)} />
            </label>
          </div>
          <fieldset className="flex flex-wrap gap-4 text-sm text-white/80">
            <legend className="text-xs text-white/60 mb-1">{t('lsrc.fields')}</legend>
            {FORM_FIELDS.map((f) => (
              <label key={f} className="flex items-center gap-1.5">
                <input type="checkbox" checked={fields.includes(f)} onChange={(e) => setFields((x) => e.target.checked ? [...x, f] : x.filter((y) => y !== f))} />{t(`lsrc.f.${f}`)}
              </label>
            ))}
          </fieldset>
          <button className={btnPrimary} disabled={save.isPending}>{t('lsrc.createForm')}</button>
        </form>
      )}
      <Notice error={save.error ?? del.error} />
      <div className="space-y-3" data-testid="web-forms">
        {data.length === 0 && <p className="text-sm text-white/40">{t('lsrc.noForms')}</p>}
        {data.map((f) => (
          <div key={f.id} className="rounded-lg border border-white/10 p-3 space-y-2">
            <div className="flex flex-wrap items-center gap-3">
              <span className="text-white font-medium">{f.name}</span>
              <span className="text-xs text-white/50">{sourceName(sources.data, f.source)} · {t('lsrc.submissions', { n: String(f.submissions) })}
                {f.lastSubmissionAt && <> · {formatDateTime(f.lastSubmissionAt)}</>}</span>
              <span className="flex-1" />
              <label className="text-xs text-white/70 flex items-center gap-1.5">
                <input type="checkbox" checked={f.isActive} onChange={(e) => save.mutate({ id: f.id, isActive: e.target.checked })} />{t('lsrc.active')}
              </label>
              <button className={btnGhost} onClick={() => setOpen(open === f.id ? null : f.id)}>{t('lsrc.embed')}</button>
              <button className={btnDanger} aria-label={t('lsrc.remove')} onClick={() => { void askConfirm({ message: t('lsrc.confirmDelete'), danger: true }).then((ok) => { if (ok) del.mutate(f.id); }); }}><Trash2 className="size-4" /></button>
            </div>
            {f.allowedOrigins.length > 0 && <p className="text-xs text-white/50">{t('lsrc.origins')}: {f.allowedOrigins.join(', ')}</p>}
            {open === f.id && (
              <div className="space-y-2">
                <p className="text-xs text-white/60">{t('lsrc.embedHint')}</p>
                <pre className="text-xs bg-black/60 border border-white/10 rounded p-3 overflow-x-auto whitespace-pre-wrap break-all text-white/80" data-testid="embed-code">{embedCode(f, t)}</pre>
                <div className="flex gap-2 items-center">
                  <button className={btnGhost} onClick={() => navigator.clipboard?.writeText(embedCode(f, t)).then(() => setCopied(f.id))}><Copy className="size-4 inline mr-1" />{t('lsrc.copy')}</button>
                  {copied === f.id && <span className="text-xs text-emerald-300">{t('lsrc.copied')}</span>}
                </div>
                <p className="text-xs text-white/50">{t('lsrc.apiUrl')}: <code className="text-white/80">{publicFormUrl(f.publicKey)}</code></p>
              </div>
            )}
          </div>
        ))}
      </div>
    </Section>
  );
}

export default LeadSourcesPage;
