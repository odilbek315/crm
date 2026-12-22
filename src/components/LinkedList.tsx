import { useState } from 'react';
import { useCan } from '../frontend/hooks/useCan';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { Card, CardContent } from './ui/card';
import { Button } from './ui/button';
import { api, apiErrorMessage } from '../lib/api';
import { useI18n } from '../lib/i18n';
import { tv } from '../lib/i18n-util';
import { useMoney } from '../lib/money';

interface Props {
  route: 'tasks' | 'documents' | 'invoices';
  filter: { customerId?: string; dealId?: string };
  /** Tez qo'shish uchun sarlavha maydoni (hisob-fakturada yo'q) */
  quickAdd?: boolean;
  empty: string;
  subtitle?: (row: any) => string;
}

/** Mijoz yoki bitimga bog'langan yozuvlar ro'yxati va tez qo'shish. */
export function LinkedList({ route, filter, quickAdd = true, empty, subtitle }: Props) {
  const can = useCan();
  const { money } = useMoney();
  const { t } = useI18n();
  const qc = useQueryClient();
  const key = ['linked', route, filter];
  const { data = [], isLoading } = useQuery<any[]>({
    queryKey: key,
    queryFn: async () => (await api.get(`/${route}`, { params: { ...filter, limit: 100 } })).data.items ?? [],
  });
  const [title, setTitle] = useState('');
  const [error, setError] = useState('');
  const add = useMutation({
    // Ikki marta bosish / Enter takrorlanishidan himoya: so'rov ketayotganda yangi so'rov yuborilmaydi
    mutationFn: async () => (await api.post(`/${route}`, { title: title.trim(), ...filter })).data,
    onSuccess: () => { setTitle(''); setError(''); qc.invalidateQueries({ queryKey: ['linked', route] }); },
    onError: (e: unknown) => setError(apiErrorMessage(e, t('tl.saveFailed'))),
  });

  return (
    <div className="space-y-3">
      {quickAdd && can(`${route}.write`) && (
        <Card className="glass-card border-white/10">
          <CardContent className="p-3 flex gap-2">
            <input value={title} onChange={(e) => setTitle(e.target.value)} maxLength={300}
              placeholder={route === 'tasks' ? t('link.addTask') : t('link.addDoc')}
              aria-label={route === 'tasks' ? t('link.addTask') : t('link.addDoc')}
              onKeyDown={(e) => { if (e.key === 'Enter' && !e.repeat && title.trim() && !add.isPending) add.mutate(); }}
              className="flex-1 bg-black/40 border border-white/10 rounded-lg px-3 py-2 text-sm text-white" />
            <Button onClick={() => add.mutate()} disabled={!title.trim() || add.isPending}>{t('tl.add')}</Button>
          </CardContent>
          {error && <p className="px-4 pb-3 text-xs text-red-400">{error}</p>}
        </Card>
      )}
      <Card className="glass-card border-white/10">
        <CardContent className="p-3 space-y-2">
          {isLoading && <p className="text-sm text-white/40">{t('tl.loading')}</p>}
          {!isLoading && data.length === 0 && <p className="text-sm text-white/40">{empty}</p>}
          {data.map((r) => (
            <div key={r.id} className="flex items-center justify-between p-3 rounded-lg bg-white/[0.02] border border-white/5 text-sm">
              <span className="text-white">{r.title ?? money(r.amount, r.currency)}</span>
              <span className="text-white/50">{subtitle ? subtitle(r) : tv(t, 'lk.', r.status)}</span>
            </div>
          ))}
        </CardContent>
      </Card>
    </div>
  );
}
