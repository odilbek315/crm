import { useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { Card, CardContent } from './ui/card';
import { Button } from './ui/button';
import { api } from '../lib/api';

interface Props {
  route: 'tasks' | 'documents' | 'invoices';
  filter: { customerId?: string; dealId?: string };
  /** Tez qo'shish uchun sarlavha maydoni (hisob-fakturada yo'q) */
  quickAdd?: boolean;
  empty: string;
  subtitle?: (row: any) => string;
}

const STATUS: Record<string, string> = {
  TODO: 'Bajarilishi kerak', IN_PROGRESS: 'Jarayonda', REVIEW: 'Tekshiruvda', DONE: 'Bajarildi',
  Active: 'Faol', Archived: 'Arxiv', Paid: 'To\'langan', Unpaid: 'To\'lanmagan', Overdue: 'Muddati o\'tgan',
};

/** Mijoz yoki bitimga bog'langan yozuvlar ro'yxati va tez qo'shish. */
export function LinkedList({ route, filter, quickAdd = true, empty, subtitle }: Props) {
  const qc = useQueryClient();
  const key = ['linked', route, filter];
  const { data = [], isLoading } = useQuery<any[]>({
    queryKey: key,
    queryFn: async () => (await api.get(`/${route}`, { params: { ...filter, limit: 100 } })).data.items ?? [],
  });
  const [title, setTitle] = useState('');
  const [error, setError] = useState('');
  const add = useMutation({
    mutationFn: async () => (await api.post(`/${route}`, { title: title.trim(), ...filter })).data,
    onSuccess: () => { setTitle(''); setError(''); qc.invalidateQueries({ queryKey: ['linked', route] }); },
    onError: (e: any) => setError(e?.response?.data?.title ?? 'Saqlab bo\'lmadi'),
  });

  return (
    <div className="space-y-3">
      {quickAdd && (
        <Card className="glass-card border-white/10">
          <CardContent className="p-3 flex gap-2">
            <input value={title} onChange={(e) => setTitle(e.target.value)} maxLength={300}
              placeholder={route === 'tasks' ? 'Yangi vazifa…' : 'Hujjat nomi…'}
              onKeyDown={(e) => e.key === 'Enter' && title.trim() && add.mutate()}
              className="flex-1 bg-black/40 border border-white/10 rounded-lg px-3 py-2 text-sm text-white" />
            <Button onClick={() => add.mutate()} disabled={!title.trim() || add.isPending}>Qo'shish</Button>
          </CardContent>
          {error && <p className="px-4 pb-3 text-xs text-red-400">{error}</p>}
        </Card>
      )}
      <Card className="glass-card border-white/10">
        <CardContent className="p-3 space-y-2">
          {isLoading && <p className="text-sm text-white/40">Yuklanmoqda…</p>}
          {!isLoading && data.length === 0 && <p className="text-sm text-white/40">{empty}</p>}
          {data.map((r) => (
            <div key={r.id} className="flex items-center justify-between p-3 rounded-lg bg-white/[0.02] border border-white/5 text-sm">
              <span className="text-white">{r.title ?? `${Number(r.amount ?? 0).toLocaleString()}`}</span>
              <span className="text-white/50">{subtitle ? subtitle(r) : STATUS[r.status] ?? r.status}</span>
            </div>
          ))}
        </CardContent>
      </Card>
    </div>
  );
}
