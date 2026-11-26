import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { api } from '../../lib/api';

export type StageKind = 'open' | 'won' | 'lost';

export interface PipelineStage {
  id: string; name: string; position: number; probability: number; kind: StageKind; color: string; dealCount?: number;
}
export interface Pipeline { id: string; name: string; isDefault: boolean; position: number; stages: PipelineStage[] }
export interface LossReason { id: string; name: string; position: number }

export interface KanbanDeal {
  id: string; title: string; value: number; currency: string; stage: string; stageId: string; expectedClose: string | null;
  customerId: string | null; customerName: string | null; outcome: StageKind; closedAt: string | null;
}
export interface KanbanStage extends Omit<PipelineStage, 'dealCount'> { count: number; total: number; deals: KanbanDeal[] }
export interface Kanban { pipeline: { id: string; name: string }; stages: KanbanStage[] }

export interface FunnelStage {
  id: string; name: string; kind: StageKind; color: string; probability: number; count: number; value: number;
  entered: number; conversionFromPrevious: number | null; avgDaysInStage: number | null;
}
export interface Funnel {
  pipeline: { id: string; name: string }; days: number; stages: FunnelStage[];
  totals: { created: number; open: number; won: number; lost: number; wonValue: number; lostValue: number; openValue: number; winRate: number | null; avgCycleDays: number | null };
  lostReasons: { reason: string; count: number; value: number }[];
}

export function usePipelines(orgId?: string | null) {
  return useQuery<Pipeline[]>({ queryKey: ['pipelines', orgId], queryFn: async () => (await api.get('/pipelines')).data, staleTime: 30000, enabled: !!orgId });
}
export function useLossReasons(orgId?: string | null) {
  return useQuery<LossReason[]>({ queryKey: ['loss-reasons', orgId], queryFn: async () => (await api.get('/loss-reasons')).data, staleTime: 30000, enabled: !!orgId });
}
export function useKanban(pipelineId: string | null) {
  return useQuery<Kanban>({
    queryKey: ['deals', 'kanban', pipelineId],
    enabled: !!pipelineId,
    queryFn: async () => (await api.get('/deals/kanban', { params: { pipelineId } })).data,
    staleTime: 5000,
  });
}
export function useFunnel(pipelineId: string | null, days: number) {
  return useQuery<Funnel>({
    queryKey: ['analytics', 'funnel', pipelineId, days],
    enabled: !!pipelineId,
    queryFn: async () => (await api.get('/analytics/funnel', { params: { pipelineId, days } })).data,
    staleTime: 10000,
  });
}

export interface MoveDealInput { id: string; stageId: string; notes?: string; lostReasonId?: string; lostNote?: string }
export function useMoveDeal() {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: async ({ id, ...body }: MoveDealInput) => (await api.patch(`/deals/${id}/stage`, body)).data,
    onSuccess: (_d, v) => {
      qc.invalidateQueries({ queryKey: ['deals'] });
      qc.invalidateQueries({ queryKey: ['analytics'] });
      qc.invalidateQueries({ queryKey: ['pipelines'] });
      qc.invalidateQueries({ queryKey: ['deals', 'history', v.id] });
    },
  });
}

export interface CreateDealInput { title: string; value?: number; currency?: string; customerId?: string; pipelineId?: string; stageId?: string; expectedClose?: string }
export function useCreateDeal() {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: async (b: CreateDealInput) => (await api.post('/deals', b)).data,
    onSuccess: () => { qc.invalidateQueries({ queryKey: ['deals'] }); qc.invalidateQueries({ queryKey: ['analytics'] }); qc.invalidateQueries({ queryKey: ['pipelines'] }); },
  });
}

/** Varonka/bosqich/sabab boshqaruvi uchun umumiy mutatsiya (muvaffaqiyatdan so'ng bog'liq keshlar yangilanadi). */
export function usePipelineMutation<T>(fn: (v: T) => Promise<unknown>) {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: fn,
    onSuccess: () => { qc.invalidateQueries({ queryKey: ['pipelines'] }); qc.invalidateQueries({ queryKey: ['loss-reasons'] }); qc.invalidateQueries({ queryKey: ['deals'] }); qc.invalidateQueries({ queryKey: ['analytics'] }); },
  });
}
