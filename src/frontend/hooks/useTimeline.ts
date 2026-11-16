import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { api } from '../../lib/api';

export type TimelineEntity = 'customers' | 'leads' | 'deals' | 'tasks' | 'products' | 'invoices' | 'employees' | 'documents';
export type ActivityKind = 'note' | 'call' | 'meeting' | 'email';

export interface TimelineItem {
  type: 'change' | 'activity' | 'stage';
  at: string;
  actorName: string | null;
  kind: string;
  title: string | null;
  body: string | null;
  data: Record<string, { old: unknown; new: unknown }> | { from: string | null; to: string; lostReason: string | null } | null;
  activityId: string | null;
  authorId: string | null;
  edited: boolean;
}

export interface ActivityVersion { title: string | null; body: string | null; at: string; editedByName: string | null }

export function useTimeline(entity: TimelineEntity, id: string | undefined) {
  return useQuery<TimelineItem[]>({
    queryKey: ['timeline', entity, id],
    enabled: !!id,
    queryFn: async () => (await api.get(`/timeline/${entity}/${id}`)).data,
  });
}

export function useActivityVersions(activityId: string | null) {
  return useQuery<ActivityVersion[]>({
    queryKey: ['activity-versions', activityId],
    enabled: !!activityId,
    queryFn: async () => (await api.get(`/activities/${activityId}/versions`)).data,
  });
}

export function useActivityMutations(entity: TimelineEntity, id: string | undefined) {
  const qc = useQueryClient();
  const done = () => qc.invalidateQueries({ queryKey: ['timeline', entity, id] });
  return {
    create: useMutation({
      mutationFn: async (v: { kind: ActivityKind; title?: string; body?: string }) =>
        (await api.post('/activities', { entity, entityId: id, ...v })).data,
      onSuccess: done,
    }),
    update: useMutation({
      mutationFn: async (v: { id: string; title?: string; body?: string }) => (await api.patch(`/activities/${v.id}`, { title: v.title, body: v.body })).data,
      onSuccess: () => { done(); qc.invalidateQueries({ queryKey: ['activity-versions'] }); },
    }),
    remove: useMutation({ mutationFn: async (aid: string) => api.delete(`/activities/${aid}`), onSuccess: done }),
  };
}
