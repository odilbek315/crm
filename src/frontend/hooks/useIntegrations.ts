import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { api } from '../../lib/api';
import { useAuth } from '../../lib/core/auth/AuthContext';

export type CatalogStatus = 'available' | 'builtin' | 'planned';
export type Tier = 'free' | 'standard' | 'business';
export interface CatalogField { name: string; secret: boolean; required: boolean; kind: string }
export interface CatalogItem { id: string; category: string; name: string; status: CatalogStatus; tier: Tier; fields: CatalogField[]; testable: boolean }
export interface Connection {
  provider: string; enabled: boolean; config: Record<string, string>; secretHint: string | null; hasSecret: boolean;
  status: 'unchecked' | 'ok' | 'error'; lastError: string | null; lastCheckedAt: string | null; updatedAt: string;
}
export interface LogEntry { id: number; source: string; level: 'info' | 'error'; message: string; at: string }
export interface ApiKeyView { id: string; name: string; prefix: string; scopes: string[]; createdByName: string | null; createdAt: string; expiresAt: string | null; lastUsedAt: string | null; revokedAt: string | null }
export interface WebhookView { id: string; url: string; events: string[]; enabled: boolean; createdAt: string; lastStatus: number | null; lastDeliveryAt: string | null; failureCount: number }
export interface DeliveryView { id: string; event: string; status: 'pending' | 'delivered' | 'failed'; attempts: number; lastStatus: number | null; lastError: string | null; createdAt: string; deliveredAt: string | null; nextAttemptAt: string }

function useOrgKey(name: string) {
  const { activeOrgId } = useAuth();
  return { orgId: activeOrgId, key: ['org', activeOrgId, name] as const };
}

export function useCatalog() {
  const { orgId, key } = useOrgKey('integration-catalog');
  return useQuery<CatalogItem[]>({ queryKey: key, queryFn: async () => (await api.get('/integrations/catalog')).data, enabled: !!orgId, staleTime: 5 * 60_000 });
}

export function useConnections(enabled = true) {
  const { orgId, key } = useOrgKey('integrations');
  return useQuery<Connection[]>({ queryKey: key, queryFn: async () => (await api.get('/integrations')).data, enabled: !!orgId && enabled });
}

export function useIntegrationLog(enabled = true) {
  const { orgId, key } = useOrgKey('integration-log');
  return useQuery<LogEntry[]>({ queryKey: key, queryFn: async () => (await api.get('/integrations/log')).data, enabled: !!orgId && enabled });
}

/** O'zgarishdan keyin integratsiyaga oid barcha so'rovlarni yangilaydi. */
function useRefresh() {
  const qc = useQueryClient();
  const { activeOrgId } = useAuth();
  return () => ['integrations', 'integration-log', 'api-keys', 'webhooks', 'ai-status'].forEach((n) => qc.invalidateQueries({ queryKey: ['org', activeOrgId, n] }));
}

export function useIntegrationActions() {
  const refresh = useRefresh();
  const save = useMutation({
    mutationFn: (a: { provider: string; enabled?: boolean; config: Record<string, string>; secrets: Record<string, string> }) =>
      api.put(`/integrations/${a.provider}`, { enabled: a.enabled, config: a.config, secrets: a.secrets }),
    onSuccess: refresh,
  });
  const remove = useMutation({ mutationFn: (provider: string) => api.delete(`/integrations/${provider}`), onSuccess: refresh });
  const test = useMutation({
    mutationFn: async (provider: string) => (await api.post(`/integrations/${provider}/test`, {})).data as { ok: boolean; error: string | null },
    onSettled: refresh,
  });
  return { save, remove, test };
}

export function useApiKeys(enabled = true) {
  const { orgId, key } = useOrgKey('api-keys');
  return useQuery<ApiKeyView[]>({ queryKey: key, queryFn: async () => (await api.get('/developer/api-keys')).data, enabled: !!orgId && enabled });
}

export function useApiScopes(enabled = true) {
  const { orgId, key } = useOrgKey('api-scopes');
  return useQuery<string[]>({ queryKey: key, queryFn: async () => (await api.get('/developer/scopes')).data, enabled: !!orgId && enabled });
}

export function useApiKeyActions() {
  const refresh = useRefresh();
  const create = useMutation({
    mutationFn: async (a: { name: string; scopes: string[]; expiresInDays?: number }) => (await api.post('/developer/api-keys', a)).data as { id: string; key: string; prefix: string },
    onSuccess: refresh,
  });
  const revoke = useMutation({ mutationFn: (id: string) => api.delete(`/developer/api-keys/${id}`), onSuccess: refresh });
  return { create, revoke };
}

export function useWebhooks(enabled = true) {
  const { orgId, key } = useOrgKey('webhooks');
  return useQuery<WebhookView[]>({ queryKey: key, queryFn: async () => (await api.get('/developer/webhooks')).data, enabled: !!orgId && enabled });
}

export function useWebhookEvents(enabled = true) {
  const { orgId, key } = useOrgKey('webhook-events');
  return useQuery<string[]>({ queryKey: key, queryFn: async () => (await api.get('/developer/webhook-events')).data, enabled: !!orgId && enabled, staleTime: 5 * 60_000 });
}

export function useDeliveries(id: string | null) {
  const { orgId } = useOrgKey('');
  return useQuery<DeliveryView[]>({
    queryKey: ['org', orgId, 'webhooks', id, 'deliveries'],
    queryFn: async () => (await api.get(`/developer/webhooks/${id}/deliveries`)).data,
    enabled: !!orgId && !!id,
    refetchInterval: 5000,
  });
}

export function useWebhookActions() {
  const refresh = useRefresh();
  const create = useMutation({
    mutationFn: async (a: { url: string; events: string[] }) => (await api.post('/developer/webhooks', a)).data as { id: string; secret: string },
    onSuccess: refresh,
  });
  const patch = useMutation({ mutationFn: (a: { id: string; url?: string; events?: string[]; enabled?: boolean }) => api.patch(`/developer/webhooks/${a.id}`, { url: a.url, events: a.events, enabled: a.enabled }), onSuccess: refresh });
  const remove = useMutation({ mutationFn: (id: string) => api.delete(`/developer/webhooks/${id}`), onSuccess: refresh });
  const ping = useMutation({ mutationFn: (id: string) => api.post(`/developer/webhooks/${id}/ping`, {}), onSuccess: refresh });
  return { create, patch, remove, ping };
}

export interface AiStatus { enabled: boolean; source: 'platform' | 'own'; provider: string | null; hourlyLimit: number | null }

/** AI qaysi kalit bilan ishlayotgani: platforma yoki korxonaning o'z kaliti. */
export function useAiStatus() {
  const { activeOrgId: orgId } = useAuth();
  return useQuery<AiStatus>({ queryKey: ['org', orgId, 'ai-status'], queryFn: async () => (await api.get('/ai/status')).data, enabled: !!orgId });
}
