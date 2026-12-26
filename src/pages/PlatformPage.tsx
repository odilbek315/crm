import React, { useState } from 'react';
import { DateInput } from '../components/DateInput';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { Building2, Layers, Activity, ScrollText, ShieldAlert, Trash2, SlidersHorizontal } from 'lucide-react';
import { api } from '../lib/api';
import { useI18n } from '../lib/i18n';
import { formatDateTime } from '../lib/locale';
import { describeChanges } from '../lib/i18n-util';
import { PageNotice } from '../components/PageNotice';
import { usePlatformMe } from '../frontend/hooks/usePlatform';
import { Section, Notice, inputClass, selectClass, btnPrimary, btnGhost } from './settings/ui';

interface OrgRow {
  id: string; name: string; createdAt: string; plan: string | null; status: string | null; trialEndsAt: string | null; paidUntil: string | null;
  members: number; customers: number; leads: number; deals: number; lastActivity: string | null;
}
interface PlanRow { code: string; name: string; rank: number; limits: Record<string, number>; features: string[]; priceMonthlyUzs: number | null; isPublic: boolean; orgs: number }
const LIMIT_KEYS = ['users', 'customers', 'pipelines', 'storage_mb'];
const FEATURES = ['ai', 'custom_roles', 'import', 'automation', 'lead_sources', 'telephony', 'sms', 'ai_own_key', 'api', 'social', 'einvoice', 'erp', 'external_stock', 'marketplace'];


function SubscriptionEditor({ org, plans, onDone }: { org: OrgRow; plans: PlanRow[]; onDone: () => void }) {
  const { t } = useI18n();
  const qc = useQueryClient();
  const d = (iso: string | null) => (iso ? iso.slice(0, 10) : '');
  const [v, setV] = useState({ plan: org.plan ?? 'free', status: org.status ?? 'active', trialEndsAt: d(org.trialEndsAt), paidUntil: d(org.paidUntil), note: '' });
  const [error, setError] = useState<unknown>(null);
  const save = async () => {
    setError(null);
    try {
      await api.put(`/platform/orgs/${org.id}/subscription`, {
        plan: v.plan, status: v.status, note: v.note || null,
        trialEndsAt: v.trialEndsAt ? new Date(v.trialEndsAt + 'T23:59:59').toISOString() : null,
        paidUntil: v.paidUntil ? new Date(v.paidUntil + 'T23:59:59').toISOString() : null,
      });
      await qc.invalidateQueries({ queryKey: ['platform', 'orgs'] });
      onDone();
    } catch (e) { setError(e); }
  };
  return (
    <form onSubmit={(e) => { e.preventDefault(); void save(); }} className="flex flex-wrap gap-2 items-end p-3 bg-sky-500/5 border border-sky-500/20 rounded" data-testid="sub-editor">
      <Notice error={error} />
      <label className="text-xs text-white/60">{t('pf.plan')}<select className={`${selectClass} block`} value={v.plan} onChange={(e) => setV({ ...v, plan: e.target.value })}>{plans.map((p) => <option key={p.code} value={p.code}>{p.name}</option>)}</select></label>
      <label className="text-xs text-white/60">{t('pf.status')}<select className={`${selectClass} block`} value={v.status} onChange={(e) => setV({ ...v, status: e.target.value })}>{['trial', 'active', 'canceled'].map((s) => <option key={s} value={s}>{t(`pf.st.${s}`)}</option>)}</select></label>
      <label className="text-xs text-white/60">{t('pf.trialEnds')}<DateInput className={`${inputClass} w-36`} value={v.trialEndsAt} onChange={(d) => setV({ ...v, trialEndsAt: d })} /></label>
      <label className="text-xs text-white/60">{t('pf.paidUntil')}<DateInput className={`${inputClass} w-36`} value={v.paidUntil} onChange={(d) => setV({ ...v, paidUntil: d })} /></label>
      <label className="text-xs text-white/60 flex-1 min-w-40">{t('pf.note')}<input className={`${inputClass} block w-full`} maxLength={500} value={v.note} onChange={(e) => setV({ ...v, note: e.target.value })} /></label>
      <button type="button" className={btnGhost} onClick={onDone}>{t('c.cancel')}</button>
      <button type="submit" className={btnPrimary}>{t('c.save')}</button>
    </form>
  );
}

function OrgsTab({ plans }: { plans: PlanRow[] }) {
  const { t } = useI18n();
  const [q, setQ] = useState('');
  const [edit, setEdit] = useState<string | null>(null);
  const { data } = useQuery<{ total: number; items: OrgRow[] }>({
    queryKey: ['platform', 'orgs', q], queryFn: async () => (await api.get('/platform/orgs', { params: { q: q || undefined, limit: 100 } })).data,
  });
  const planName = (c: string | null) => plans.find((p) => p.code === c)?.name ?? c ?? '—';
  return (
    <Section title={t('pf.orgs', { n: String(data?.total ?? 0) })} hint={t('pf.orgsHint')}>
      <input className={`${inputClass} w-72`} placeholder={t('pf.search')} aria-label={t('pf.search')} value={q} onChange={(e) => setQ(e.target.value)} />
      <div className="overflow-x-auto">
        <table className="w-full text-xs" data-testid="platform-orgs">
          <thead><tr className="text-left text-white/50">
            <th className="py-2 pr-2">{t('pf.org')}</th><th className="pr-2">{t('pf.plan')}</th><th className="pr-2">{t('pf.status')}</th>
            <th className="pr-2 text-right">{t('pf.members')}</th><th className="pr-2 text-right">{t('pf.customers')}</th><th className="pr-2 text-right">{t('pf.leads')}</th>
            <th className="pr-2">{t('pf.lastActivity')}</th><th />
          </tr></thead>
          <tbody>
            {(data?.items ?? []).map((o) => (
              <React.Fragment key={o.id}>
                <tr className="border-t border-white/5 text-white/80">
                  <td className="py-1.5 pr-2 text-white">{o.name}<div className="text-[11px] text-white/40">{formatDateTime(o.createdAt)}</div></td>
                  <td className="pr-2">{planName(o.plan)}</td>
                  <td className="pr-2">{o.status ? t(`pf.st.${o.status}`) : '—'}{o.status === 'trial' && o.trialEndsAt ? ` · ${o.trialEndsAt.slice(0, 10)}` : ''}{o.paidUntil ? ` · ${t('pf.until')} ${o.paidUntil.slice(0, 10)}` : ''}</td>
                  <td className="pr-2 text-right">{o.members}</td><td className="pr-2 text-right">{o.customers}</td><td className="pr-2 text-right">{o.leads}</td>
                  <td className="pr-2 text-white/50">{o.lastActivity ? formatDateTime(o.lastActivity) : '—'}</td>
                  <td><button type="button" className={btnGhost} onClick={() => setEdit(edit === o.id ? null : o.id)}>{t('pf.changePlan')}</button></td>
                </tr>
                {edit === o.id && <tr><td colSpan={8}><SubscriptionEditor org={o} plans={plans} onDone={() => setEdit(null)} /></td></tr>}
              </React.Fragment>
            ))}
          </tbody>
        </table>
      </div>
    </Section>
  );
}

function PlanEditor({ p }: { p: PlanRow }) {
  const { t } = useI18n();
  const qc = useQueryClient();
  const [name, setName] = useState(p.name);
  const [price, setPrice] = useState(p.priceMonthlyUzs == null ? '' : String(p.priceMonthlyUzs));
  const [limits, setLimits] = useState<Record<string, string>>(Object.fromEntries(LIMIT_KEYS.map((k) => [k, p.limits[k] == null ? '' : String(p.limits[k])])));
  const [features, setFeatures] = useState<string[]>(p.features);
  const [isPublic, setPublic] = useState(p.isPublic);
  const [error, setError] = useState<unknown>(null);
  const [ok, setOk] = useState<string | null>(null);
  const save = async () => {
    setError(null); setOk(null);
    try {
      await api.patch(`/platform/plans/${p.code}`, {
        name, isPublic, features, priceMonthlyUzs: price.trim() === '' ? null : Number(price),
        limits: Object.fromEntries(Object.entries(limits).filter(([, v]) => v.trim() !== '').map(([k, v]) => [k, Number(v)])),
      });
      setOk(t('c.saved'));
      await qc.invalidateQueries({ queryKey: ['platform', 'plans'] });
      await qc.invalidateQueries({ queryKey: ['billing'] });
    } catch (e) { setError(e); }
  };
  return (
    <div className="rounded-lg border border-white/10 p-4 space-y-3" data-testid={`plan-${p.code}`}>
      <div className="flex flex-wrap gap-3 items-end">
        <span className="font-mono text-xs text-white/40">{p.code}</span>
        <label className="text-xs text-white/60">{t('pf.planName')}<input className={`${inputClass} block`} maxLength={50} value={name} onChange={(e) => setName(e.target.value)} /></label>
        <label className="text-xs text-white/60">{t('pf.price')}<input className={`${inputClass} block w-36`} inputMode="numeric" value={price} onChange={(e) => setPrice(e.target.value)} /></label>
        {LIMIT_KEYS.map((k) => (
          <label key={k} className="text-xs text-white/60">{t(`bl.limit.${k}`)}<input className={`${inputClass} block w-24`} inputMode="numeric" placeholder="∞" value={limits[k]} onChange={(e) => setLimits({ ...limits, [k]: e.target.value })} /></label>
        ))}
        <label className="text-xs text-white/60 flex items-center gap-1"><input type="checkbox" checked={isPublic} onChange={(e) => setPublic(e.target.checked)} />{t('pf.public')}</label>
        <span className="text-xs text-white/40">{t('pf.orgCount', { n: String(p.orgs) })}</span>
      </div>
      <div className="flex flex-wrap gap-3">
        {FEATURES.map((f) => (
          <label key={f} className="text-xs text-white/70 flex items-center gap-1">
            <input type="checkbox" checked={features.includes(f)} onChange={(e) => setFeatures(e.target.checked ? [...features, f] : features.filter((x) => x !== f))} />{f}
          </label>
        ))}
      </div>
      <Notice error={error} ok={ok} />
      <button type="button" className={btnPrimary} onClick={save}>{t('c.save')}</button>
    </div>
  );
}

function HealthTab() {
  const { t } = useI18n();
  const { data } = useQuery({ queryKey: ['platform', 'health'], queryFn: async () => (await api.get('/platform/health')).data, refetchInterval: 15_000 });
  if (!data) return null;
  const q = data.db.queues as Record<string, number>;
  const tile = (label: string, value: React.ReactNode, warn = false) => (
    <div className="rounded-lg border border-white/10 p-3"><p className="text-xs text-white/50">{label}</p><p className={`text-lg ${warn ? 'text-rose-300' : 'text-white'}`}>{value}</p></div>
  );
  return (
    <Section title={t('pf.health')} hint={t('pf.healthHint')}>
      <div className="grid grid-cols-2 sm:grid-cols-4 gap-3" data-testid="platform-health">
        {tile(t('pf.h.orgs'), data.db.orgs)}
        {tile(t('pf.h.users'), data.db.users)}
        {tile(t('pf.h.sessions'), data.db.activeSessions)}
        {tile(t('pf.h.db'), `${(data.db.dbSizeBytes / 1024 / 1024).toFixed(1)} MB`)}
        {tile(t('pf.h.uptime'), `${Math.floor(data.process.uptimeSeconds / 3600)} h ${Math.floor((data.process.uptimeSeconds % 3600) / 60)} min`)}
        {tile(t('pf.h.memory'), `${data.process.memoryMb} MB`)}
        {tile(t('pf.h.paid30'), `${Number(data.db.payments.paid30d).toLocaleString()} so'm`)}
        {tile(t('pf.h.providers'), `Payme ${data.providers.payme ? '✓' : '—'} · Click ${data.providers.click ? '✓' : '—'}`)}
        {tile(t('pf.h.ipGuard'), `Payme ${data.providers.paymeIpGuard ? '✓' : '—'} · Click ${data.providers.clickIpGuard ? '✓' : '—'}`,
          (data.providers.payme && !data.providers.paymeIpGuard) || (data.providers.click && !data.providers.clickIpGuard))}
        {Object.entries(q).map(([k, v]) => tile(t(`pf.q.${k}`), v, v > 0 && /Failed|Stuck|Errors/.test(k)))}
      </div>
    </Section>
  );
}

function AuditTab() {
  const { t } = useI18n();
  const { data = [] } = useQuery<{ id: number; admin: string; action: string; orgName: string | null; data: unknown; ip: string | null; at: string }[]>({
    queryKey: ['platform', 'audit'], queryFn: async () => (await api.get('/platform/audit')).data,
  });
  return (
    <Section title={t('pf.audit')}>
      <table className="w-full text-xs" data-testid="platform-audit"><tbody>
        {data.map((a) => (
          <tr key={a.id} className="border-t border-white/5">
            <td className="py-1.5 pr-2 text-white/50 whitespace-nowrap">{formatDateTime(a.at)}</td>
            <td className="pr-2 text-white/70">{a.admin}</td><td className="pr-2 text-white">{a.action}</td>
            <td className="pr-2 text-white/70">{a.orgName ?? ''}</td><td className="text-white/60 break-words" title={JSON.stringify(a.data)}>{describeChanges(t, a.data)}</td>
          </tr>
        ))}
        {data.length === 0 && <tr><td className="text-white/40 py-2">—</td></tr>}
      </tbody></table>
    </Section>
  );
}

function DeletionsTab() {
  const { t } = useI18n();
  const { data = [] } = useQuery<{ id: string; name: string; status: string; requestedAt: string | null; purgeAfter: string | null; requestedBy: string | null; purgedAt: string | null }[]>({
    queryKey: ['platform', 'org-deletions'], queryFn: async () => (await api.get('/platform/org-deletions')).data,
  });
  return (
    <Section title={t('pf.del.title')}>
      <table className="w-full text-xs" data-testid="platform-deletions">
        <thead><tr className="text-white/40 text-left">
          <th className="py-1 pr-2 font-normal">{t('pf.tab.orgs')}</th><th className="pr-2 font-normal" />
          <th className="pr-2 font-normal">{t('pf.del.requestedBy')}</th><th className="pr-2 font-normal">{t('pf.del.requestedAt')}</th>
          <th className="pr-2 font-normal">{t('pf.del.purgeAfter')}</th><th className="font-normal">{t('pf.del.purgedAt')}</th>
        </tr></thead>
        <tbody>
          {data.map((o) => (
            <tr key={o.id} className="border-t border-white/5">
              <td className="py-1.5 pr-2 text-white">{o.name}</td>
              <td className={`pr-2 ${o.status === 'purged' ? 'text-white/40' : 'text-amber-300'}`}>{t(`pf.del.st.${o.status}`)}</td>
              <td className="pr-2 text-white/70">{o.requestedBy ?? ''}</td>
              <td className="pr-2 text-white/50 whitespace-nowrap">{formatDateTime(o.requestedAt)}</td>
              <td className="pr-2 text-white/70 whitespace-nowrap">{formatDateTime(o.purgeAfter)}</td>
              <td className="text-white/50 whitespace-nowrap">{o.purgedAt ? formatDateTime(o.purgedAt) : ''}</td>
            </tr>
          ))}
          {data.length === 0 && <tr><td className="text-white/40 py-2">—</td></tr>}
        </tbody>
      </table>
    </Section>
  );
}

/** Platforma administratori: barcha korxonalar, tariflar, tizim holati, admin jurnali. */
/** Platforma sozlamalari: hozircha bitta — bir foydalanuvchi egalik qila oladigan korxonalar soni (1–50). */
function SettingsTab() {
  const { t } = useI18n();
  const qc = useQueryClient();
  const { data = [] } = useQuery<{ key: string; value: unknown; updatedAt: string }[]>({
    queryKey: ['platform', 'settings'], queryFn: async () => (await api.get('/platform/settings')).data,
  });
  const current = data.find((x) => x.key === 'orgs.max_per_user');
  const [value, setValue] = useState<string | null>(null);
  const [error, setError] = useState<unknown>(null);
  const [ok, setOk] = useState<string | null>(null);
  const shown = value ?? (current ? String(current.value) : '');
  const save = async () => {
    setError(null); setOk(null);
    const n = Number(shown);
    if (!Number.isInteger(n) || n < 1 || n > 50) { setError(t('pf.set.range')); return; }
    try {
      await api.put('/platform/settings/orgs.max_per_user', { value: n });
      setOk(t('c.saved')); setValue(null);
      await qc.invalidateQueries({ queryKey: ['platform', 'settings'] });
    } catch (e) { setError(e); }
  };
  return (
    <Section title={t('pf.tab.settings')} hint={t('pf.set.hint')}>
      <div className="flex flex-wrap items-end gap-3" data-testid="platform-settings">
        <label className="text-xs text-white/60">{t('pf.set.maxOrgs')}
          <input className={`${inputClass} block w-28`} type="number" min={1} max={50} inputMode="numeric" value={shown} onChange={(e) => setValue(e.target.value)} />
        </label>
        <button type="button" className={btnPrimary} onClick={save}>{t('c.save')}</button>
        {current && <span className="text-xs text-white/40">{formatDateTime(current.updatedAt)}</span>}
      </div>
      <Notice error={error} ok={ok} />
    </Section>
  );
}

export function PlatformPage() {
  const { t } = useI18n();
  const { data: me, isLoading } = usePlatformMe();
  const [tab, setTab] = useState<'orgs' | 'plans' | 'health' | 'audit' | 'deletions' | 'settings'>('orgs');
  const ready = !!me?.admin && !me.mfaRequired;
  const { data: plans = [] } = useQuery<PlanRow[]>({ queryKey: ['platform', 'plans'], queryFn: async () => (await api.get('/platform/plans')).data, enabled: ready });
  if (isLoading) return null;
  if (!me?.admin) return <PageNotice title={t('pf.denied')} text={t('pf.deniedText')} />;
  if (me.mfaRequired) return (
    <div className="max-w-xl mx-auto mt-10 rounded-lg border border-amber-500/30 bg-amber-500/5 p-6 text-amber-200 flex gap-3" data-testid="platform-mfa">
      <ShieldAlert className="size-5 shrink-0" /><p className="text-sm">{t('pf.mfa')}</p>
    </div>
  );
  const tabs = [
    { id: 'orgs', icon: Building2, label: t('pf.tab.orgs') }, { id: 'plans', icon: Layers, label: t('pf.tab.plans') },
    { id: 'health', icon: Activity, label: t('pf.tab.health') }, { id: 'audit', icon: ScrollText, label: t('pf.tab.audit') },
    { id: 'deletions', icon: Trash2, label: t('pf.tab.deletions') }, { id: 'settings', icon: SlidersHorizontal, label: t('pf.tab.settings') },
  ] as const;
  return (
    <div className="space-y-6">
      <div>
        <h1 className="text-3xl font-display font-bold tracking-tight text-white glow-text">{t('pf.title')}</h1>
        <p className="text-white/60 mt-1 text-sm">{t('pf.sub')}</p>
      </div>
      <div className="flex gap-2 border-b border-white/10">
        {tabs.map((x) => (
          <button key={x.id} type="button" onClick={() => setTab(x.id)}
            className={`px-4 py-2 text-sm flex items-center gap-2 border-b-2 ${tab === x.id ? 'text-white border-sky-500' : 'text-white/50 border-transparent hover:text-white'}`}>
            <x.icon className="size-4" />{x.label}
          </button>
        ))}
      </div>
      {tab === 'orgs' && <OrgsTab plans={plans} />}
      {tab === 'plans' && <Section title={t('pf.tab.plans')} hint={t('pf.plansHint')}><div className="space-y-3">{plans.map((p) => <PlanEditor key={p.code} p={p} />)}</div></Section>}
      {tab === 'health' && <HealthTab />}
      {tab === 'audit' && <AuditTab />}
      {tab === 'deletions' && <DeletionsTab />}
      {tab === 'settings' && <SettingsTab />}
    </div>
  );
}

export default PlatformPage;
