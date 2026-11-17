import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { api } from '../../lib/api';
import { useAuth } from '../../lib/core/auth/AuthContext';

export interface NotificationItem {
  id: string; kind: 'task_assigned' | 'owner_assigned'; entity: string; entityId: string;
  title: string | null; createdAt: string; readAt: string | null; actorName: string | null;
}
export interface NotificationList { unread: number; items: NotificationItem[] }

/** Bildirishnomalar: 30 soniyada bir yangilanadi (kuzatuvchi oynada). */
export function useNotifications() {
  const { activeOrgId } = useAuth();
  return useQuery<NotificationList>({
    queryKey: ['notifications', activeOrgId],
    enabled: !!activeOrgId,
    refetchInterval: 30_000,
    queryFn: async () => (await api.get('/notifications', { params: { limit: 20 } })).data,
  });
}

export function useMarkNotifications() {
  const qc = useQueryClient();
  const refresh = () => qc.invalidateQueries({ queryKey: ['notifications'] });
  const one = useMutation({ mutationFn: async (id: string) => api.post(`/notifications/${id}/read`, {}), onSuccess: refresh });
  const all = useMutation({ mutationFn: async () => api.post('/notifications/read-all', {}), onSuccess: refresh });
  return { one, all };
}
