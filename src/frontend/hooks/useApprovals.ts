import { useQuery, useMutation, useQueryClient } from '@tanstack/react-query';
import { api, listAll } from '../../lib/api';

export interface ApprovalData {
  id?: string;
  title: string;
  type?: string;
  status?: string;
  requesterId?: string;
  amount?: number;
  currency?: string;
  createdAt?: string;
  decidedAt?: string | null;
  decidedBy?: string | null;
  decidedByName?: string | null;
  requester?: {
    name: string;
    role: string; roleKey?: string;
    email: string;
  };
}

export function useApprovals() {
  return useQuery<ApprovalData[]>({
    queryKey: ['approvals'],
    queryFn: async () => {
      const items = await listAll<any>('/approvals');
      return items.map((a) => ({
        ...a,
        requesterId: a.ownerUserId,
        requester: { name: a.requesterName ?? '', role: a.requesterRole ?? '', roleKey: a.requesterRoleKey ?? undefined, email: a.requesterEmail ?? '' },
      }));
    }
  });
}

export function useCreateApproval() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: async (data: ApprovalData) => {
      const { title, type, amount, currency } = data;
      const res = await api.post('/approvals', { title, type, amount, currency });
      return res.data;
    },
    onSuccess: () => {
      queryClient.invalidateQueries({ queryKey: ['approvals'] });
    }
  });
}

/** Qaror: o'z so'rovini o'zi tasdiqlay olmaydi (server 403 qaytaradi). */
export function useUpdateApprovalStatus() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: async ({ id, status }: { id: string; status: 'Approved' | 'Rejected' }) => {
      await api.post(`/approvals/${id}/decision`, { status });
    },
    onSuccess: () => {
      queryClient.invalidateQueries({ queryKey: ['approvals'] });
    }
  });
}
