import { useQuery, useMutation, useQueryClient } from '@tanstack/react-query';
import { api, listAll, pick } from '../../lib/api';

export interface LeadData {
  id?: string;
  name: string;
  email?: string | null;
  phone?: string | null;
  utmSource?: string | null;
  utmMedium?: string | null;
  utmCampaign?: string | null;
  utmTerm?: string | null;
  utmContent?: string | null;
  referrer?: string | null;
  landingPage?: string | null;
  externalRef?: string | null;
  convertedCustomerId?: string | null;
  company?: string | null;
  source?: string | null;
  status?: string;
  score?: number;
  createdAt?: string;
  ownerUserId?: string;
}

export function useLeads() {
  return useQuery<LeadData[]>({
    queryKey: ['leads'],
    queryFn: async () => {
      return listAll('/leads');
    }
  });
}

export function useLeadDetail(id: string | null | undefined) {
  return useQuery<LeadData>({
    queryKey: ['leads', id],
    queryFn: async () => {
      const res = await api.get(`/leads/${id}`);
      return res.data;
    },
    enabled: !!id
  });
}

export function useCreateLead() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: async (data: LeadData) => {
      const res = await api.post('/leads', pick(data as any, ['name','email','phone','company','source','status','score']));
      return res.data;
    },
    onSuccess: () => {
      queryClient.invalidateQueries({ queryKey: ['leads'] });
    }
  });
}

export function useUpdateLead() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: async ({ id, data }: { id: string; data: Partial<LeadData> }) => {
      const res = await api.patch(`/leads/${id}`, pick(data as any, ['name','email','phone','company','source','status','score']));
      return res.data;
    },
    onSuccess: (_, variables) => {
      queryClient.invalidateQueries({ queryKey: ['leads'] });
      queryClient.invalidateQueries({ queryKey: ['leads', variables.id] });
    }
  });
}

export function useDeleteLead() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: async (id: string) => {
      await api.delete(`/leads/${id}`);
    },
    onSuccess: () => {
      queryClient.invalidateQueries({ queryKey: ['leads'] });
    }
  });
}
