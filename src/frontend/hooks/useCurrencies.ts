import { useQuery, useQueryClient } from '@tanstack/react-query';
import { api } from '../../lib/api';
import { useAuth } from '../../lib/core/auth/AuthContext';

export interface Rate { currency: string; date: string; rate: number; source: 'manual' | 'cbu'; locked: boolean }
export interface Currencies { base: string; rates: Rate[]; missing: string[] }

export function useCurrencies() {
  const { activeOrgId } = useAuth();
  return useQuery<Currencies>({
    queryKey: ['currencies', activeOrgId],
    queryFn: async () => (await api.get('/currencies/rates')).data,
    enabled: !!activeOrgId,
    refetchInterval: 60_000, // boshqa a'zo yangi valyutada yozuv qo'shsa ham ogohlantirish chiqsin
  });
}

/** Kurs yoki valyuta o'zgarsa barcha yig'indilar o'zgaradi. */
export function useRefreshMoney() {
  const qc = useQueryClient();
  return () => { void qc.invalidateQueries(); };
}

/** Faqat forma oldindan ko'rishi uchun (hisob-kitob serverda). Kurs yo'q bo'lsa null. */
export function convert(c: Currencies | undefined, amount: number, from: string, to: string): number | null {
  if (from === to) return amount;
  if (!c) return null;
  const toBase = (code: string) => {
    if (code === c.base) return 1;
    const today = new Date().toLocaleDateString('sv-SE'); // YYYY-MM-DD
    const mine = c.rates.filter((r) => r.currency === code); // yangi sana birinchi
    return (mine.find((r) => r.date <= today) ?? mine[mine.length - 1])?.rate ?? null;
  };
  const a = toBase(from), b = toBase(to);
  return a === null || b === null ? null : (amount * a) / b;
}
