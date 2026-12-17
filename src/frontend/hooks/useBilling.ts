import { useQuery } from '@tanstack/react-query';
import { api } from '../../lib/api';
import { useAuth } from '../../lib/core/auth/AuthContext';

export interface PlanInfo { code: string; name: string; rank: number; limits: Record<string, number>; features: string[]; priceMonthlyUzs: number | null }
export interface Billing {
  plan: { code: string; name: string; rank: number; status: 'trial' | 'active' | 'expired' | 'canceled'; subscribedPlan: string; trialEndsAt: string | null; paidUntil?: string | null; limits: Record<string, number>; features: string[] };
  usage: Record<string, number>;
  plans: PlanInfo[];
  featureNames: Record<string, string>;
}

export const TIER_RANK: Record<string, number> = { free: 0, standard: 1, business: 2 };

/** Korxonaning amaldagi tarifi, foydalanishi va tariflar jadvali. */
export function useBilling() {
  const { activeOrgId: orgId } = useAuth();
  return useQuery<Billing>({ queryKey: ['org', orgId, 'billing'], queryFn: async () => (await api.get('/billing')).data, enabled: !!orgId, staleTime: 60_000 });
}

/** Imkoniyat tarifda bormi (yuklanguncha — bor deb hisoblanadi; asosiy tekshiruv serverda). */
export function useFeature() {
  const { data } = useBilling();
  return (feature: string) => !data || data.plan.features.includes(feature);
}

export const daysLeft = (iso: string | null) => (iso ? Math.max(0, Math.ceil((new Date(iso).getTime() - Date.now()) / 86_400_000)) : 0);

export interface PayProviders { payme: boolean; click: boolean; uzum: boolean }
export interface BillingInvoice { id: string; number: number; plan: string; months: number; amount: number; status: 'pending' | 'paid' | 'cancelled' | 'refunded'; provider: string | null; createdAt: string; paidAt: string | null; periodEnd: string | null }
export const usePayProviders = () => useQuery<PayProviders>({ queryKey: ['billing', 'providers'], queryFn: async () => (await api.get('/billing/providers')).data, staleTime: 60_000 });
export const useBillingInvoices = (enabled: boolean) =>
  useQuery<BillingInvoice[]>({ queryKey: ['billing', 'invoices'], queryFn: async () => (await api.get('/billing/invoices')).data, enabled });
