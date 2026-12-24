import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { api } from '../../lib/api';

export interface DataExportRow {
  id: string; status: 'pending' | 'running' | 'ready' | 'failed' | 'expired';
  createdAt: string; finishedAt: string | null; expiresAt: string | null; size: number | null; requestedBy: string | null; error: string | null;
}
export interface DataSettings {
  auditRetentionYears: number | null; retentionOptions: number[]; deletionGraceDays: number; exportRetentionDays: number; isOwner: boolean;
}
export interface PendingOrgDeletion { id: string; name: string; requestedAt: string; purgeAfter: string }

export function useDataExports(enabled = true) {
  return useQuery<{ retentionDays: number; items: DataExportRow[] }>({
    queryKey: ['data-exports'],
    queryFn: async () => (await api.get('/data-exports')).data,
    enabled,
    // tayyorlanayotgan eksport bo'lsa holatni yangilab turadi
    refetchInterval: (q) => (q.state.data?.items.some((x) => x.status === 'pending' || x.status === 'running') ? 5000 : false),
  });
}

export function useRequestExport() {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: async () => (await api.post('/data-exports')).data,
    onSuccess: () => qc.invalidateQueries({ queryKey: ['data-exports'] }),
  });
}

export async function downloadExport(id: string): Promise<Blob> {
  return (await api.get<Blob>(`/data-exports/${id}/download`, { responseType: 'blob' })).data;
}

export function useDataSettings(enabled = true) {
  return useQuery<DataSettings>({ queryKey: ['org', 'data-settings'], queryFn: async () => (await api.get('/org/data-settings')).data, enabled });
}

export function useSaveDataSettings() {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: async (auditRetentionYears: number | null) => api.put('/org/data-settings', { auditRetentionYears }),
    onSuccess: () => qc.invalidateQueries({ queryKey: ['org', 'data-settings'] }),
  });
}

export function useRequestOrgDeletion() {
  return useMutation({
    mutationFn: async (body: { password: string; code?: string; confirmName: string }) =>
      (await api.post<{ status: string; purgeAfter: string }>('/org/deletion', body)).data,
  });
}

export function usePendingOrgDeletions() {
  return useQuery<PendingOrgDeletion[]>({ queryKey: ['account', 'org-deletions'], queryFn: async () => (await api.get('/account/org-deletions')).data });
}

export function useCancelOrgDeletion() {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: async ({ orgId, password, code }: { orgId: string; password: string; code?: string }) =>
      api.post(`/account/org-deletions/${orgId}/cancel`, { password, code: code || undefined }),
    onSuccess: () => qc.invalidateQueries({ queryKey: ['account', 'org-deletions'] }),
  });
}

export function useDeleteAccount() {
  return useMutation({
    mutationFn: async (body: { password: string; code?: string }) => api.post('/auth/delete-account', body),
  });
}
