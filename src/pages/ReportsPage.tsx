import { csvValue } from '../lib/i18n-util';
import { useState } from 'react';
import { BarChart, Bar, XAxis, YAxis, Tooltip as RechartsTooltip, ResponsiveContainer, AreaChart, Area, Legend } from 'recharts';
import { Download } from 'lucide-react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { Card, CardContent, CardHeader, CardTitle, CardDescription } from '../components/ui/card';
import { Button } from '../components/ui/button';
import { useI18n } from '../lib/i18n';
import { useAuth } from '../lib/core/auth/AuthContext';
import { useMyAccess } from '../frontend/hooks/useOrgAdmin';
import { api, apiErrorMessage, listAll, listTruncation } from '../lib/api';
import { toastInfo } from '../components/ui/dialog';
import { downloadCsv } from '../lib/csv';
import { inputClass, selectClass, btnPrimary } from './settings/ui';
import { useMoney } from '../lib/money';

interface MonthRow { month: number; paid: number | null; won: number | null; newCustomers: number | null; target: number | null }
interface YearReport { year: number; canEditTargets: boolean; months: MonthRow[] }

/** CSV hisobotlar: har biri mavjud ro'yxat API'sidan, foydalanuvchi huquqi va ko'lami doirasida. */
const EXPORTS = [
  { key: 'finance', route: 'invoices', columns: ['customerName', 'amount', 'status', 'dueDate', 'paidAt', 'createdAt'] },
  { key: 'sales', route: 'deals', columns: ['title', 'customerName', 'value', 'stage', 'outcome', 'expectedClose', 'createdAt'] },
  { key: 'warehouse', route: 'products', columns: ['name', 'sku', 'category', 'stock', 'price', 'cost', 'status'] },
  { key: 'hr', route: 'employees', columns: ['name', 'email', 'department', 'role', 'status'] },
] as const;

const tooltipStyle = { backgroundColor: 'rgba(10,10,15,0.9)', borderRadius: '12px', border: '1px solid rgba(255,255,255,0.1)' };

export function ReportsPage() {
  const { money, compact } = useMoney();
  const { t: tr } = useI18n();
  const { activeOrgId } = useAuth();
  const { data: access } = useMyAccess(activeOrgId);
  const qc = useQueryClient();
  const thisYear = new Date().getFullYear();
  const [year, setYear] = useState(thisYear);
  const { data, error } = useQuery<YearReport>({
    queryKey: ['analytics', 'reports', activeOrgId, year],
    queryFn: async () => (await api.get('/analytics/reports', { params: { year } })).data,
  });

  const [month, setMonth] = useState(new Date().getMonth() + 1);
  const [amount, setAmount] = useState('');
  const saveTarget = useMutation({
    mutationFn: async () => { await api.put(`/analytics/targets/${year}/${month}`, { amount: amount === '' ? null : Number(amount) }); },
    onSuccess: () => { setAmount(''); qc.invalidateQueries({ queryKey: ['analytics', 'reports'] }); },
  });
  const exportCsv = useMutation({
    mutationFn: async (x: (typeof EXPORTS)[number]) => {
      const rows = await listAll<Record<string, unknown>>(`/${x.route}`);
      downloadCsv(`${x.route}-${new Date().toLocaleDateString('sv-SE')}.csv`, [...x.columns], rows, (c) => tr(`csv.${c}`), csvValue(tr, x.route));
      if (listTruncation.get(`/${x.route}`)) toastInfo(tr('rp.truncated'));
    },
  });

  const months = tr('c.months').split(','); // Intl'da o'zbekcha oy nomlari hamma brauzerda yo'q
  const monthName = (m: number) => months[m - 1];
  const chart = (data?.months ?? []).map((m) => ({ ...m, name: monthName(m.month) }));
  const has = (k: keyof MonthRow) => data?.months.some((m) => m[k] !== null) ?? false;
  const axis = { stroke: 'rgba(255,255,255,0.4)', fontSize: 12, tickLine: false, axisLine: false } as const;

  return (
    <div className="space-y-6 pb-10">
      <div className="flex flex-col sm:flex-row justify-between items-start sm:items-center gap-4">
        <div>
          <h1 className="text-3xl font-display font-bold tracking-tight text-white glow-text">{tr('rp.title')}</h1>
          <p className="text-white/60 mt-1 text-sm">{tr('rp.sub')}</p>
        </div>
        <div className="flex gap-2 print:hidden">
          <select className={selectClass} value={year} onChange={(e) => setYear(Number(e.target.value))} aria-label={tr('rp.year')}>
            {[0, 1, 2, 3].map((i) => <option key={i} value={thisYear - i}>{thisYear - i}</option>)}
          </select>
          <Button onClick={() => window.print()} className="bg-indigo-500/20 text-indigo-300 border border-indigo-500/30 hover:bg-indigo-500/30">
            <Download className="size-4 mr-2" />
            {tr('rp.pdf')}
          </Button>
        </div>
      </div>

      {error ? <p role="alert" className="text-sm text-red-400">{apiErrorMessage(error)}</p> : null}

      <div className="grid gap-6 md:grid-cols-2">
        <Card className="glass-card border-white/10 backdrop-blur-md">
          <CardHeader>
            <CardTitle className="text-white">{tr('rp.revTarget')}</CardTitle>
            <CardDescription className="text-white/50">{tr('rp.revTargetSub')}</CardDescription>
          </CardHeader>
          <CardContent className="h-[300px]">
            <ResponsiveContainer width="100%" height="100%">
              <BarChart data={chart} margin={{ top: 10, right: 0, left: -10, bottom: 0 }}>
                <XAxis dataKey="name" {...axis} />
                <YAxis {...axis} tickFormatter={compact} width={90} />
                <RechartsTooltip formatter={(v) => money(Number(v))} cursor={{ fill: 'rgba(255,255,255,0.05)' }} contentStyle={tooltipStyle} itemStyle={{ color: '#fff' }} />
                <Legend />
                {has('paid') && <Bar name={tr('rp.paid')} dataKey="paid" fill="#818cf8" radius={[4, 4, 0, 0]} maxBarSize={20} />}
                {has('won') && <Bar name={tr('rp.won')} dataKey="won" fill="#34d399" radius={[4, 4, 0, 0]} maxBarSize={20} />}
                {has('target') && <Bar name={tr('rp.target')} dataKey="target" fill="#f59e0b" radius={[4, 4, 0, 0]} maxBarSize={20} />}
              </BarChart>
            </ResponsiveContainer>
          </CardContent>
        </Card>

        <Card className="glass-card border-white/10 backdrop-blur-md">
          <CardHeader>
            <CardTitle className="text-white">{tr('rp.acq')}</CardTitle>
            <CardDescription className="text-white/50">{tr('rp.acqSub')}</CardDescription>
          </CardHeader>
          <CardContent className="h-[300px]">
            <ResponsiveContainer width="100%" height="100%">
              <AreaChart data={chart} margin={{ top: 10, right: 0, left: -20, bottom: 0 }}>
                <XAxis dataKey="name" {...axis} />
                <YAxis {...axis} allowDecimals={false} />
                <RechartsTooltip contentStyle={tooltipStyle} itemStyle={{ color: '#fff' }} />
                <Area name={tr('rp.newCustomers')} type="monotone" dataKey="newCustomers" stroke="#34d399" strokeWidth={3} fill="#34d399" fillOpacity={0.15} />
              </AreaChart>
            </ResponsiveContainer>
          </CardContent>
        </Card>
      </div>

      {data?.canEditTargets && (
        <Card className="glass-card border-white/10 p-6 print:hidden">
          <h3 className="text-lg font-semibold text-white">{tr('rp.plan')}</h3>
          <p className="text-sm text-white/50 mb-3">{tr('rp.planSub')}</p>
          <div className="flex flex-wrap gap-2 items-center">
            <select className={selectClass} value={month} onChange={(e) => setMonth(Number(e.target.value))} aria-label={tr('rp.month')}>
              {data.months.map((m) => <option key={m.month} value={m.month}>{monthName(m.month)} {year}</option>)}
            </select>
            <input className={inputClass} type="number" min={0} value={amount} onChange={(e) => setAmount(e.target.value)}
              placeholder={data.months[month - 1]?.target != null ? money(data.months[month - 1].target) : tr('rp.noPlan')} aria-label={tr('rp.target')} />
            <button className={btnPrimary} disabled={saveTarget.isPending} onClick={() => saveTarget.mutate()}>{tr('rp.savePlan')}</button>
          </div>
          {saveTarget.error ? <p role="alert" className="text-sm text-red-400 mt-2">{apiErrorMessage(saveTarget.error)}</p> : null}
        </Card>
      )}

      <Card className="glass-card border-white/10 backdrop-blur-md overflow-hidden print:hidden">
        <div className="p-6 border-b border-white/10">
          <h3 className="text-lg font-semibold text-white">{tr('rp.list')}</h3>
          <p className="text-sm text-white/50">{tr('rp.listSub')}</p>
          {exportCsv.error ? <p role="alert" className="text-sm text-red-400 mt-2">{apiErrorMessage(exportCsv.error)}</p> : null}
        </div>
        <table className="w-full text-sm text-left">
          <tbody className="divide-y divide-white/5">
            {EXPORTS.filter((x) => access && `${x.route}.read` in access.permissions).map((x) => (
              <tr key={x.key} className="hover:bg-white/[0.03] transition-colors">
                <td className="px-6 py-4 font-medium text-white">{tr(`rp.ex.${x.key}`)}</td>
                <td className="px-6 py-4 text-white/50 font-mono text-xs">CSV</td>
                <td className="px-6 py-4 text-right">
                  <Button size="sm" variant="ghost" className="text-indigo-400 hover:bg-indigo-500/10"
                    disabled={exportCsv.isPending} onClick={() => exportCsv.mutate(x)}>{tr('rp.download')}</Button>
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      </Card>
    </div>
  );
}
