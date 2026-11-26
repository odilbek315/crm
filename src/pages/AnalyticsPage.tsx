import { useQuery } from '@tanstack/react-query';
import { useNavigate } from 'react-router-dom';
import { BarChart3, Layers, ArrowUpRight, ArrowDownRight } from 'lucide-react';
import { Card, CardHeader, CardTitle, CardContent } from '../components/ui/card';
import { Button } from '../components/ui/button';
import { api, apiErrorMessage } from '../lib/api';
import { useI18n } from '../lib/i18n';
import { useAuth } from '../lib/core/auth/AuthContext';
import { useMoney } from '../lib/money';

interface Person { id: string; name: string; customers: number | null; leads: number | null; openDeals: number | null; wonValue: number | null; openTasks: number | null; paid: number | null }
interface Overview {
  changes30: number; changesPrev30: number; activeUsers30: number;
  modules: { key: string; records: number; lastChange: string | null }[];
  people: Person[];
}

const COLUMNS = [
  { key: 'customers', label: 'bi.m.customers', money: false },
  { key: 'leads', label: 'bi.m.leads', money: false },
  { key: 'openDeals', label: 'bi.openDeals', money: false },
  { key: 'wonValue', label: 'bi.wonValue', money: true },
  { key: 'openTasks', label: 'bi.openTasks', money: false },
  { key: 'paid', label: 'bi.paid', money: true },
] as const;

export function AnalyticsPage() {
  const { money } = useMoney();
  const { t: tr } = useI18n();
  const { activeOrgId } = useAuth();
  const navigate = useNavigate();
  const { data, error } = useQuery<Overview>({
    queryKey: ['analytics', 'overview', activeOrgId],
    queryFn: async () => (await api.get('/analytics/overview')).data,
  });

  const total = data?.modules.reduce((s, m) => s + m.records, 0);
  const change = data && data.changesPrev30 > 0 ? ((data.changes30 - data.changesPrev30) / data.changesPrev30) * 100 : null;
  const people = data?.people ?? [];
  const columns = COLUMNS.filter((c) => people.some((p) => p[c.key] !== null)); // huquq yo'q ustun ko'rsatilmaydi

  const stat = (label: string, value: number | undefined, extra?: React.ReactNode) => (
    <Card className="glass-card border-white/10 p-6 flex flex-col justify-center gap-1">
      <span className="text-xs text-white/40 uppercase tracking-wider font-semibold">{label}</span>
      <div className="flex items-end gap-3 mt-2">
        <p className="text-3xl font-display font-bold text-white tracking-tight">{value === undefined ? '—' : value.toLocaleString()}</p>
        {extra}
      </div>
    </Card>
  );

  return (
    <div className="space-y-6 pb-10">
      <div className="flex flex-col sm:flex-row justify-between items-start sm:items-center gap-4 pb-4 border-b border-white/10">
        <div>
          <h1 className="text-3xl font-display font-bold tracking-tight text-white glow-text flex items-center gap-3">
            <BarChart3 className="size-8 text-amber-400" /> {tr('bi.title')}
          </h1>
          <p className="text-white/60 mt-1 text-sm">{tr('bi.sub')}</p>
        </div>
        <Button onClick={() => navigate('/reports')} className="bg-amber-500/20 text-amber-300 border border-amber-500/30 hover:bg-amber-500/30">
          {tr('bi.reports')}
        </Button>
      </div>

      {error ? <p role="alert" className="text-sm text-red-400">{apiErrorMessage(error)}</p> : null}

      <div className="grid grid-cols-1 md:grid-cols-3 gap-6">
        {stat(tr('bi.changes'), data?.changes30, change === null ? null : (
          <span title={tr('bi.changesHint')} className={`text-sm mb-1 flex items-center ${change >= 0 ? 'text-emerald-400' : 'text-red-400'}`}>
            {change >= 0 ? <ArrowUpRight className="size-4" /> : <ArrowDownRight className="size-4" />} {Math.abs(change).toFixed(0)}%
          </span>
        ))}
        {stat(tr('bi.records'), total)}
        {stat(tr('bi.active'), data?.activeUsers30)}
      </div>

      <div className="grid grid-cols-1 lg:grid-cols-3 gap-6">
        <Card className="glass-card border-white/10 lg:col-span-2">
          <CardHeader><CardTitle className="text-lg text-white">{tr('bi.people')}</CardTitle></CardHeader>
          <CardContent className="overflow-x-auto border-t border-white/5">
            {people.length === 0 ? <p className="text-white/40 text-sm py-4">{tr('bi.noPeople')}</p> : (
              <table className="w-full text-sm">
                <thead>
                  <tr className="text-xs text-white/40 uppercase">
                    <th className="py-3 pr-3 text-left font-medium">{tr('bi.employee')}</th>
                    {columns.map((c) => <th key={c.key} className="py-3 px-2 text-right font-medium">{tr(c.label)}</th>)}
                  </tr>
                </thead>
                <tbody className="divide-y divide-white/5">
                  {people.map((p) => (
                    <tr key={p.id}>
                      <td className="py-3 pr-3 text-white">{p.name}</td>
                      {columns.map((c) => {
                        const v = p[c.key];
                        return <td key={c.key} className="py-3 px-2 text-right font-mono text-white/70">{v === null ? '—' : c.money ? money(v) : v.toLocaleString()}</td>;
                      })}
                    </tr>
                  ))}
                </tbody>
              </table>
            )}
          </CardContent>
        </Card>

        <Card className="glass-card border-white/10">
          <CardHeader><CardTitle className="text-lg text-white">{tr('bi.modules')}</CardTitle></CardHeader>
          <CardContent className="space-y-3">
            {data?.modules.map((m) => (
              <div key={m.key} className="flex justify-between items-center p-3 bg-black/40 rounded border border-white/5">
                <div className="flex items-center gap-3">
                  <Layers className="size-4 text-white/50" />
                  <div>
                    <p className="text-sm font-medium text-white/90">{tr(`bi.m.${m.key}`)}</p>
                    <p className="text-[10px] text-white/40">{m.lastChange ? tr('bi.last', { t: new Date(m.lastChange).toLocaleString() }) : tr('bi.empty')}</p>
                  </div>
                </div>
                <p className="font-mono text-sm text-white/70">{m.records.toLocaleString()}</p>
              </div>
            ))}
          </CardContent>
        </Card>
      </div>
    </div>
  );
}
