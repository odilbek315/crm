import { useState } from 'react';
import { dataLabel } from '../../lib/i18n-util';
import { Loader2 } from 'lucide-react';
import { apiErrorMessage } from '../../lib/api';
import { useFunnel } from '../../frontend/hooks/usePipelines';
import { useI18n } from '../../lib/i18n';
import { useMoney } from '../../lib/money';

const pct = (n: number | null | undefined) => (n == null ? '—' : `${Math.round(n * 1000) / 10}%`);

function Stat({ label, value, hint }: { label: string; value: string; hint?: string }) {
  return (
    <div className="glass-card p-4 rounded-xl border-white/5">
      <p className="text-[11px] uppercase tracking-wider text-white/40 font-semibold">{label}</p>
      <p className="text-2xl font-display font-bold text-white mt-1">{value}</p>
      {hint && <p className="text-xs text-white/40 mt-1">{hint}</p>}
    </div>
  );
}

/** Varonka hisoboti: bosqichlar bo'yicha o'tish (konversiya), bosqichda turish vaqti, yutuq ulushi va yo'qotish sabablari. */
export function FunnelReport({ pipelineId }: { pipelineId: string | null }) {
  const { money } = useMoney();
  const { t: tr } = useI18n();
  const [days, setDays] = useState(90);
  const { data, isLoading, error } = useFunnel(pipelineId, days);

  if (isLoading || !pipelineId) return <div className="flex h-60 items-center justify-center"><Loader2 className="size-8 animate-spin text-white/50" /></div>;
  if (error || !data) return <p className="text-red-400 p-6">{tr('fr.loadErr', { msg: apiErrorMessage(error) })}</p>;

  const open = data.stages.filter((s) => s.kind === 'open');
  const max = Math.max(1, ...open.map((s) => s.entered));
  const maxLost = Math.max(1, ...data.lostReasons.map((r) => r.count));
  const t = data.totals;

  return (
    <div className="space-y-6">
      <div className="flex items-center gap-3">
        <span className="text-sm text-white/60">{tr('fr.period')}</span>
        {[30, 90, 180, 365].map((d) => (
          <button key={d} onClick={() => setDays(d)} className={`px-3 py-1 rounded-md text-sm border ${days === d ? 'bg-white/10 text-white border-white/20' : 'text-white/50 border-white/10 hover:text-white'}`}>{tr('fr.days', { d })}</button>
        ))}
        <span className="text-xs text-white/40">{tr('fr.periodHint')}</span>
      </div>

      <div className="grid grid-cols-2 lg:grid-cols-5 gap-4">
        <Stat label={tr('fr.created')} value={String(t.created)} hint={tr('fr.createdHint', { n: t.open, v: money(t.openValue) })} />
        <Stat label={tr('fr.won')} value={String(t.won)} hint={money(t.wonValue)} />
        <Stat label={tr('fr.lost')} value={String(t.lost)} hint={money(t.lostValue)} />
        <Stat label={tr('fr.winRate')} value={pct(t.winRate)} hint={tr('fr.winRateHint')} />
        <Stat label={tr('fr.cycle')} value={t.avgCycleDays == null ? '—' : tr('fr.days', { d: t.avgCycleDays })} hint={tr('fr.cycleHint')} />
      </div>

      <div className="glass-card p-6 rounded-xl border-white/5">
        <h3 className="text-lg font-semibold text-white mb-4">{tr('fr.byStage')}</h3>
        <div className="space-y-3">
          {open.map((s) => (
            <div key={s.id} className="grid grid-cols-12 items-center gap-3 text-sm">
              <div className="col-span-3 text-white/80 truncate">{dataLabel(tr, s.name)}</div>
              <div className="col-span-6 h-7 bg-white/5 rounded-md overflow-hidden">
                <div className="h-full rounded-md flex items-center px-2 text-xs text-[#0a0a0a] font-semibold" style={{ width: `${Math.max(4, (s.entered / max) * 100)}%`, background: s.color }}>{s.entered}</div>
              </div>
              <div className="col-span-1 text-white/60 text-right" title={tr('fr.convTitle')}>{pct(s.conversionFromPrevious)}</div>
              <div className="col-span-2 text-white/40 text-right text-xs" title={tr('fr.avgTitle')}>{s.avgDaysInStage == null ? '—' : tr('fr.days', { d: s.avgDaysInStage })}</div>
            </div>
          ))}
          {open.length === 0 && <p className="text-white/40 text-sm">{tr('fr.noStages')}</p>}
        </div>
        <p className="text-[11px] text-white/30 mt-3">{tr('fr.legend')}</p>
      </div>

      <div className="glass-card p-6 rounded-xl border-white/5">
        <h3 className="text-lg font-semibold text-white mb-4">{tr('fr.lostReasons')}</h3>
        {data.lostReasons.length === 0 ? <p className="text-sm text-white/40">{tr('fr.noLost')}</p> : (
          <div className="space-y-3">
            {data.lostReasons.map((r) => (
              <div key={r.reason} className="grid grid-cols-12 items-center gap-3 text-sm">
                <div className="col-span-4 text-white/80 truncate">{r.reason}</div>
                <div className="col-span-5 h-5 bg-white/5 rounded-md overflow-hidden"><div className="h-full bg-red-400/70 rounded-md" style={{ width: `${(r.count / maxLost) * 100}%` }} /></div>
                <div className="col-span-1 text-white/60 text-right">{r.count}</div>
                <div className="col-span-2 text-white/40 text-right text-xs">{money(r.value)}</div>
              </div>
            ))}
          </div>
        )}
      </div>
    </div>
  );
}
