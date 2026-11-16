import { useState } from 'react';
import { Loader2 } from 'lucide-react';
import { apiErrorMessage } from '../../lib/api';
import { useFunnel } from '../../frontend/hooks/usePipelines';

const money = (n: number) => `$${Number(n || 0).toLocaleString()}`;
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
  const [days, setDays] = useState(90);
  const { data, isLoading, error } = useFunnel(pipelineId, days);

  if (isLoading || !pipelineId) return <div className="flex h-60 items-center justify-center"><Loader2 className="size-8 animate-spin text-white/50" /></div>;
  if (error || !data) return <p className="text-red-400 p-6">Hisobotni yuklab bo'lmadi: {apiErrorMessage(error)}</p>;

  const open = data.stages.filter((s) => s.kind === 'open');
  const max = Math.max(1, ...open.map((s) => s.entered));
  const maxLost = Math.max(1, ...data.lostReasons.map((r) => r.count));
  const t = data.totals;

  return (
    <div className="space-y-6">
      <div className="flex items-center gap-3">
        <span className="text-sm text-white/60">Davr:</span>
        {[30, 90, 180, 365].map((d) => (
          <button key={d} onClick={() => setDays(d)} className={`px-3 py-1 rounded-md text-sm border ${days === d ? 'bg-white/10 text-white border-white/20' : 'text-white/50 border-white/10 hover:text-white'}`}>{d} kun</button>
        ))}
        <span className="text-xs text-white/40">Shu davrda yaratilgan bitimlar bo'yicha</span>
      </div>

      <div className="grid grid-cols-2 lg:grid-cols-5 gap-4">
        <Stat label="Yaratilgan" value={String(t.created)} hint={`${t.open} ta ochiq · ${money(t.openValue)}`} />
        <Stat label="Yutilgan" value={String(t.won)} hint={money(t.wonValue)} />
        <Stat label="Yo'qotilgan" value={String(t.lost)} hint={money(t.lostValue)} />
        <Stat label="Yutish ulushi" value={pct(t.winRate)} hint="yutilgan / yopilgan" />
        <Stat label="O'rtacha sikl" value={t.avgCycleDays == null ? '—' : `${t.avgCycleDays} kun`} hint="yaratilgandan yutilgunicha" />
      </div>

      <div className="glass-card p-6 rounded-xl border-white/5">
        <h3 className="text-lg font-semibold text-white mb-4">Bosqichlar bo'yicha o'tish</h3>
        <div className="space-y-3">
          {open.map((s) => (
            <div key={s.id} className="grid grid-cols-12 items-center gap-3 text-sm">
              <div className="col-span-3 text-white/80 truncate">{s.name}</div>
              <div className="col-span-6 h-7 bg-white/5 rounded-md overflow-hidden">
                <div className="h-full rounded-md flex items-center px-2 text-xs text-black font-semibold" style={{ width: `${Math.max(4, (s.entered / max) * 100)}%`, background: s.color }}>{s.entered}</div>
              </div>
              <div className="col-span-1 text-white/60 text-right" title="Oldingi bosqichdan o'tish">{pct(s.conversionFromPrevious)}</div>
              <div className="col-span-2 text-white/40 text-right text-xs" title="Bosqichda o'rtacha turish">{s.avgDaysInStage == null ? '—' : `${s.avgDaysInStage} kun`}</div>
            </div>
          ))}
          {open.length === 0 && <p className="text-white/40 text-sm">Bosqichlar yo'q.</p>}
        </div>
        <p className="text-[11px] text-white/30 mt-3">Chap: nechta bitim shu bosqichga kirgan. O'ngda: oldingi bosqichdan o'tish ulushi va bosqichda o'rtacha turish vaqti.</p>
      </div>

      <div className="glass-card p-6 rounded-xl border-white/5">
        <h3 className="text-lg font-semibold text-white mb-4">Yo'qotish sabablari</h3>
        {data.lostReasons.length === 0 ? <p className="text-sm text-white/40">Yo'qotilgan bitimlar yo'q.</p> : (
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
