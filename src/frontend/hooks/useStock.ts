import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { api } from '../../lib/api';
import { useAuth } from '../../lib/core/auth/AuthContext';

export type StockMode = 'off' | 'crm' | 'external';
export type StockTrigger = 'issue' | 'payment';
export interface StockPolicy { mode: StockMode; trigger: StockTrigger; allowNegative: boolean; effectiveFrom?: string }
export interface StockPolicyState {
  current: StockPolicy;
  scheduled: StockPolicy[];
  history: (StockPolicy & { createdAt: string; createdBy: string | null })[];
  pendingPaymentInvoices: number;
  issuedNotPaidInvoices: number;
}
export interface StockMovement { id: string; delta: number; balance: number; reason: string; refId: string | null; user: string | null; createdAt: string }

/** Ombor rejimi (amaldagi, rejalashtirilgan va tarix). */
export function useStockPolicy() {
  const { activeOrgId: orgId } = useAuth();
  return useQuery<StockPolicyState>({ queryKey: ['org', orgId, 'stock-policy'], queryFn: async () => (await api.get('/stock/policy')).data, enabled: !!orgId });
}

export function useSetStockPolicy() {
  const qc = useQueryClient();
  const { activeOrgId: orgId } = useAuth();
  return useMutation({
    mutationFn: async (p: { mode: StockMode; trigger: StockTrigger; allowNegative: boolean; effectiveFrom?: string | null }) =>
      (await api.put('/stock/policy', p)).data as StockPolicyState,
    onSuccess: (data) => qc.setQueryData(['org', orgId, 'stock-policy'], data),
  });
}

export function useStockMovements(productId: string | null) {
  const { activeOrgId: orgId } = useAuth();
  return useQuery<StockMovement[]>({
    queryKey: ['org', orgId, 'stock-movements', productId],
    queryFn: async () => (await api.get(`/products/${productId}/stock-movements`)).data,
    enabled: !!orgId && !!productId,
  });
}
