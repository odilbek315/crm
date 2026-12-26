import { useQuery } from '@tanstack/react-query';
import { BarChart, Bar, XAxis, YAxis, Tooltip, ResponsiveContainer, Legend } from 'recharts';
import { api, apiErrorMessage } from '../lib/api';
import { useI18n } from '../lib/i18n';
import { dataLabel } from '../lib/i18n-util';
import { useAuth } from '../lib/core/auth/AuthContext';
import { useMoney } from '../lib/money';

interface Forecast {
  months: { month: string; weightedDeals: number | null; unpaidInvoices: number | null }[];
  stages: { pipeline: string; stage: string; probability: number; count: number; value: number; weighted: number }[];
  unscheduled: { count: number; weighted: number };
  overdueInvoices: number;
}

const axis = { stroke: 'rgba(255,255,255,0.4)', fontSize: 12, tickLine: false, axisLine: false } as const;

/** Panel: daromad prognozi (oyma-oy) va bitimlar prognozi (bosqichma-bosqich). */
export function ForecastPanels() {
  const { money, compact } = useMoney();
  const { t } = useI18n();
  const { activeOrgId } = useAuth();
  const { data, error } = useQuery<Forecast>({
    queryKey: ['analytics', 'forecast', activeOrgId],
    queryFn: async () => (await api.get('/analytics/forecast')).data,
  });
  const names = t('c.months').split(',');
  const months = (data?.months ?? []).map((m) => ({ ...m, name: names[Number(m.month.slice(5)) - 1] }));
  const hasDeals = months.some((m) => (m.weightedDeals ?? 0) > 0);
  const hasInvoices = months.some((m) => (m.unpaidInvoices ?? 0) > 0);
  const maxStage = Math.max(1, ...(data?.stages.map((s) => s.value) ?? []));
  const empty = <p className="text-sm text-white/40 m-auto">{error ? apiErrorMessage(error) : t('fc.empty')}</p>;

  return (
    <div className="grid grid-cols-1 lg:grid-cols-2 gap-6">
      <div className="glass-card p-6 flex flex-col min-h-[300px]">
        <h3 className="text-lg font-semibold text-white mb-4">{t('db.revForecast')}</h3>
        {hasDeals || hasInvoices ? (
          <div className="h-56">
            <ResponsiveContainer width="100%" height="100%">
              <BarChart data={months} margin={{ top: 0, right: 0, left: -10, bottom: 0 }}>
                <XAxis dataKey="name" {...axis} />
                <YAxis {...axis} tickFormatter={compact} width={90} />
                <Tooltip cursor={{ fill: 'rgba(255,255,255,0.05)' }} formatter={(v) => money(Number(v))}
                  contentStyle={{ backgroundColor: 'rgba(10,10,15,0.9)', borderRadius: 12, border: '1px solid rgba(255,255,255,0.1)' }} itemStyle={{ color: '#fff' }} />
                <Legend />
                <Bar name={t('fc.expected')} dataKey="weightedDeals" fill="#34d399" radius={[4, 4, 0, 0]} maxBarSize={24} />
                <Bar name={t('fc.invoices')} dataKey="unpaidInvoices" fill="#818cf8" radius={[4, 4, 0, 0]} maxBarSize={24} />
              </BarChart>
            </ResponsiveContainer>
          </div>
        ) : empty}
        <div className="mt-3 text-xs text-amber-300/80 space-y-1">
          {data && data.overdueInvoices > 0 && <p>{t('fc.overdue', { v: money(data.overdueInvoices) })}</p>}
          {data && data.unscheduled.count > 0 && <p>{t('fc.unscheduled', { n: data.unscheduled.count, v: money(data.unscheduled.weighted) })}</p>}
        </div>
      </div>

      <div className="glass-card p-6 flex flex-col min-h-[300px]">
        <h3 className="text-lg font-semibold text-white mb-4">{t('db.dealForecast')}</h3>
        {data && data.stages.length > 0 ? (
          <div className="space-y-3 overflow-y-auto max-h-72 custom-scrollbar">
            {data.stages.map((s) => (
              <div key={`${s.pipeline}/${s.stage}`}>
                <div className="flex justify-between gap-3 text-sm">
                  <span className="text-white/80 truncate" title={dataLabel(t, s.pipeline)}>{dataLabel(t, s.stage)} · {s.probability}% · {s.count}</span>
                  <span className="font-mono text-white shrink-0">{money(s.weighted)} <span className="text-white/40">/ {money(s.value)}</span></span>
                </div>
                <div className="h-1.5 rounded-full bg-white/10 mt-1">
                  <div className="h-full rounded-full bg-emerald-500" style={{ width: `${(s.value / maxStage) * 100}%` }} />
                </div>
              </div>
            ))}
          </div>
        ) : empty}
      </div>
    </div>
  );
}
