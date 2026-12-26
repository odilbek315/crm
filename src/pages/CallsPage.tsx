import React, { useState } from 'react';
import { DateInput } from '../components/DateInput';
import { Link } from 'react-router-dom';
import { PhoneIncoming, PhoneOutgoing } from 'lucide-react';
import { useI18n } from '../lib/i18n';
import { formatDateTime } from '../lib/locale';
import { useFeature } from '../frontend/hooks/useBilling';
import { fmtSec, useCallStats, useCalls, useTelephonyStatus } from '../frontend/hooks/useTelephony';
import { Notice, Section, inputClass, selectClass } from './settings/ui';

/** Yozuv havolasi faqat http(s) bo'lsa ochiladi (javascript:, data: va h.k. rad etiladi). */
function safeHttpUrl(u?: string | null): string | null {
  if (!u) return null;
  try { const x = new URL(u); return x.protocol === 'http:' || x.protocol === 'https:' ? x.href : null; } catch { return null; }
}

const iso = (d: Date) => `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`;

/** Qo'ng'iroqlar jurnali va operatorlar statistikasi (ATS webhooklari asosida). */
export function CallsPage() {
  const { t } = useI18n();
  const has = useFeature();
  const status = useTelephonyStatus();
  const now = new Date();
  const [from, setFrom] = useState(iso(new Date(now.getFullYear(), now.getMonth(), now.getDate() - 6)));
  const [to, setTo] = useState(iso(now));
  const [st, setSt] = useState('');
  const [dir, setDir] = useState('');
  const calls = useCalls({ from, to, status: st, direction: dir });
  const stats = useCallStats(from, to, has('telephony'));

  return (
    <div className="space-y-6">
      <div>
        <h1 className="text-3xl font-display font-bold tracking-tight text-white glow-text">{t('tel.title')}</h1>
        <p className="text-white/60 mt-1 text-sm">{t('tel.sub')}</p>
      </div>
      {!has('telephony') && (
        <p role="status" data-testid="plan-locked" className="rounded-lg border border-amber-500/30 bg-amber-500/10 px-4 py-2 text-sm text-amber-200">
          {t('tel.locked')} <Link to="/settings?tab=billing" className="underline">{t('bl.open')}</Link>
        </p>
      )}
      {has('telephony') && status.data && !status.data.enabled && (
        <p role="status" className="rounded-lg border border-white/10 bg-white/5 px-4 py-2 text-sm text-white/70">
          {t('tel.notConnected')} <Link to="/integrations?provider=pbx" className="underline text-sky-300">{t('tel.connect')}</Link>
        </p>
      )}
      <div className="flex flex-wrap items-end gap-3">
        <label className="text-xs text-white/60">{t('lsrc.from')}<span className="block mt-1"><DateInput className={`${inputClass} w-36`} required value={from} max={to || undefined} onChange={(v) => { if (v) setFrom(v); }} /></span></label>
        <label className="text-xs text-white/60">{t('lsrc.to')}<span className="block mt-1"><DateInput className={`${inputClass} w-36`} required value={to} min={from || undefined} onChange={(v) => { if (v) setTo(v); }} /></span></label>
        <label className="text-xs text-white/60">{t('tel.status')}
          <select className={`${selectClass} block mt-1`} value={st} onChange={(e) => setSt(e.target.value)}>
            <option value="" className="bg-surface">{t('tel.all')}</option>
            {['completed', 'missed', 'failed', 'answered', 'ringing'].map((s) => <option key={s} value={s} className="bg-surface">{t(`tel.st.${s}`)}</option>)}
          </select>
        </label>
        <label className="text-xs text-white/60">{t('tel.direction')}
          <select className={`${selectClass} block mt-1`} value={dir} onChange={(e) => setDir(e.target.value)}>
            <option value="" className="bg-surface">{t('tel.all')}</option>
            <option value="in" className="bg-surface">{t('tel.incoming')}</option>
            <option value="out" className="bg-surface">{t('tel.outgoing')}</option>
          </select>
        </label>
      </div>

      {stats.data && (
        <Section title={t('tel.stats')}>
          <div className="grid gap-3 sm:grid-cols-3 lg:grid-cols-6">
            {([['total', stats.data.totals.total], ['inbound', stats.data.totals.inbound], ['outbound', stats.data.totals.outbound],
              ['missed', stats.data.totals.missed], ['unreturned', stats.data.unreturned], ['leadsCreated', stats.data.totals.leadsCreated]] as const).map(([k, v]) => (
              <div key={k} className="rounded-lg border border-white/10 p-3" data-testid={`calls-${k}`}>
                <p className="text-xs text-white/60">{t(`tel.k.${k}`)}</p>
                <p className={`text-lg ${k === 'unreturned' && v > 0 ? 'text-rose-300' : 'text-white'}`}>{v}</p>
              </div>
            ))}
          </div>
          <table className="w-full text-sm" data-testid="operator-stats">
            <thead className="text-xs text-white/50 text-left">
              <tr>{['operator', 'total', 'inbound', 'outbound', 'answered', 'missed', 'talk', 'avgTalk'].map((c) =>
                <th key={c} className={`py-2 px-2 font-medium ${c === 'operator' ? '' : 'text-right'}`}>{t(`tel.k.${c}`)}</th>)}</tr>
            </thead>
            <tbody className="divide-y divide-white/5 text-white/90">
              {stats.data.operators.length === 0 && <tr><td colSpan={8} className="py-4 text-center text-white/40">{t('tel.noCalls')}</td></tr>}
              {stats.data.operators.map((o) => (
                <tr key={o.userId ?? 'none'}>
                  <td className="py-2 px-2">{o.user ?? <span className="text-white/40">{t('tel.noOperator')}</span>}{o.ext && <span className="ml-2 text-xs text-white/40">#{o.ext}</span>}</td>
                  <td className="py-2 px-2 text-right">{o.total}</td><td className="py-2 px-2 text-right">{o.inbound}</td><td className="py-2 px-2 text-right">{o.outbound}</td>
                  <td className="py-2 px-2 text-right">{o.answered}</td><td className="py-2 px-2 text-right">{o.missed}</td>
                  <td className="py-2 px-2 text-right">{fmtSec(o.talkSec)}</td><td className="py-2 px-2 text-right">{fmtSec(o.avgTalkSec)}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </Section>
      )}

      <Section title={t('tel.log')}>
        <Notice error={calls.error} />
        <div className="overflow-x-auto">
          <table className="w-full text-sm" data-testid="calls-table">
            <thead className="text-xs text-white/50 text-left">
              <tr>{['time', 'number', 'client', 'operator', 'status', 'talk', 'recording'].map((c) => <th key={c} className="py-2 px-2 font-medium">{t(`tel.k.${c}`)}</th>)}</tr>
            </thead>
            <tbody className="divide-y divide-white/5 text-white/90">
              {calls.data?.length === 0 && <tr><td colSpan={7} className="py-6 text-center text-white/40">{t('tel.noCalls')}</td></tr>}
              {calls.data?.map((c) => (
                <tr key={c.id}>
                  <td className="py-2 px-2 whitespace-nowrap">
                    {c.direction === 'in' ? <PhoneIncoming className="inline size-4 mr-1 text-sky-300" aria-label={t('tel.incoming')} /> : <PhoneOutgoing className="inline size-4 mr-1 text-violet-300" aria-label={t('tel.outgoing')} />}
                    {formatDateTime(c.startedAt)}
                  </td>
                  <td className="py-2 px-2 font-mono">{c.clientNumber ?? '—'}</td>
                  <td className="py-2 px-2">
                    {c.customerId ? <Link className="text-sky-300 hover:underline" to={`/customers/${c.customerId}`}>{c.customerName}</Link>
                      : c.leadId ? <Link className="text-sky-300 hover:underline" to={`/leads/${c.leadId}`}>{c.leadName}</Link> : '—'}
                    {c.leadCreated && <span className="ml-2 text-[11px] text-amber-300">{t('tel.newLead')}</span>}
                  </td>
                  <td className="py-2 px-2">{c.user ?? (c.ext ? `#${c.ext}` : '—')}</td>
                  <td className={`py-2 px-2 ${c.status === 'missed' ? 'text-rose-300' : ''}`}>
                    {t(`tel.st.${c.status}`)}
                    {c.taskId && <Link to="/tasks" className="ml-2 text-[11px] text-white/50 underline">{t('tel.task')}</Link>}
                  </td>
                  <td className="py-2 px-2">{fmtSec(c.talkSec)}</td>
                  <td className="py-2 px-2">{safeHttpUrl(c.recordingUrl) ? <a href={safeHttpUrl(c.recordingUrl)!} target="_blank" rel="noopener noreferrer" className="text-sky-300 underline">{t('tel.listen')}</a> : '—'}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      </Section>
    </div>
  );
}

export default CallsPage;
