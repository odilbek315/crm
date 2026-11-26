import { useQuery } from '@tanstack/react-query';
import { api } from '../../lib/api';

export interface DealData {
  id: string;
  title: string;
  value: number;
  currency?: string;
  stage: string;
  expectedClose: string | null;
  customerId: string | null;
  createdAt: string;
  updatedAt: string;
  deletedAt: string | null;
  customer?: {
    id: string;
    name: string;
    email: string;
    company: string | null;
    status: string;
  } | null;
}

export interface DealHistoryItem {
  id: string;
  userId: string;
  timestamp: string;
  action: string;
  changes: {
    previousStage: string;
    newStage: string;
    notes: string;
    lostReason: string | null;
  } | null;
}

// Hook to get transition history for a deal
export function useDealHistory(dealId: string | null) {
  return useQuery<DealHistoryItem[]>({
    queryKey: ['deals', 'history', dealId],
    queryFn: async () => {
      if (!dealId) return [];
      const res = await api.get(`/deals/${dealId}/history`);
      return res.data.map((h: any, i: number) => ({
        id: `${dealId}-${i}`,
        userId: h.changedByName ?? '',
        timestamp: h.changedAt,
        action: 'UPDATE_DEAL_STAGE',
        changes: { previousStage: h.fromStage ?? '', newStage: h.toStage, notes: h.notes ?? '', lostReason: h.lostReason ?? null },
      }));
    },
    enabled: !!dealId, // Only fetch when dealId is provided
    staleTime: 5000,
  });
}
