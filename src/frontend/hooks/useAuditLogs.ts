import { useQuery } from '@tanstack/react-query';
import { api } from '../../lib/api';

export interface AuditLogData {
  id: string;
  userId: string;
  action: string;
  entityType: string;
  entityId: string;
  timestamp: string;
  changes?: any;
}

export function useAuditLogs() {
  return useQuery<AuditLogData[]>({
    queryKey: ['audit-logs'],
    queryFn: async () => {
      const res = await api.get('/audit-logs', { params: { limit: 200 } });
      return res.data.map((r: any) => {
        let changes: any = null;
        try { changes = JSON.parse(r.data); } catch { /* bo'sh */ }
        return { id: String(r.id), userId: r.actorName ?? r.actor ?? '', action: r.action, entityType: r.entityType ?? '', entityId: r.entityId ?? '', timestamp: r.at, changes };
      });
    }
  });
}

/** Audit zanjiri butunligi (hash zanjiri buzilmaganmi). */
export function useAuditIntegrity() {
  return useQuery<{ intact: boolean; firstBrokenId: number | null }>({
    queryKey: ['audit-logs', 'verify'],
    queryFn: async () => (await api.get('/audit-logs/verify')).data,
  });
}
