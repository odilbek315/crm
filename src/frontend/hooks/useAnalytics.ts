import { useQuery } from '@tanstack/react-query';
import { api, listAll } from '../../lib/api';

export interface DashboardSummaryResponse {
  // null/undefined: foydalanuvchida bu bo'limni ko'rish huquqi yo'q
  totalCustomers: number | null;
  totalDeals: number;
  newLeadsCount: number | null;
  inProgressLeadsCount: number | null;
  leadsLast7Days: number | null;
  tasksToday: { total: number; done: number } | null;
  customerTrend: number[] | null;
  revenue: { thisMonth: number; previousSamePeriod: number; months: number[] } | null;
  topEmployees: { id: string; name: string; wonValue: number; wonCount: number }[];
  topCustomers: any[];
  activityFeed: any[];
  approvalQueue: any[];
  pendingTasks: any[];
}

/** Ruxsat yo'q bo'limlar (403) bo'sh qoladi: dashboard foydalanuvchining huquqiga qarab to'ldiriladi. */
async function safe<T>(p: Promise<T>, fallback: T): Promise<T> {
  try { return await p; } catch { return fallback; }
}

export function useDashboardSummary() {
  return useQuery<DashboardSummaryResponse>({
    queryKey: ['analytics', 'dashboard-summary'],
    queryFn: async () => {
      const [sum, approvals, tasks, audit] = await Promise.all([
        api.get('/analytics/dashboard-summary').then((r) => r.data),
        safe(listAll<any>('/approvals', { status: 'Pending', limit: 5 }), []),
        safe(listAll<any>('/tasks', { limit: 20 }), []),
        safe(api.get('/audit-logs', { params: { limit: 10 } }).then((r) => r.data as any[]), []),
      ]);
      const leads = sum.leads;
      return {
        totalCustomers: sum.customers?.count ?? null,
        totalDeals: sum.deals?.open ?? 0,
        newLeadsCount: leads ? leads.New ?? 0 : null,
        inProgressLeadsCount: leads ? (leads.Contacted ?? 0) + (leads.Qualified ?? 0) : null,
        leadsLast7Days: sum.leadsLast7Days ?? null,
        tasksToday: sum.tasksToday ?? null,
        customerTrend: sum.customerTrend ?? null,
        revenue: sum.revenue ?? null,
        topEmployees: sum.topSellers ?? [],
        topCustomers: sum.topCustomers ?? [],
        activityFeed: audit.map((a) => ({ id: String(a.id), action: a.action, entityType: a.entityType, timestamp: a.at })),
        approvalQueue: approvals.map((a) => ({ ...a, requester: { name: a.requesterName ?? '', email: a.requesterEmail ?? '', role: '' } })),
        pendingTasks: tasks.filter((t) => t.status !== 'DONE').slice(0, 5),
      };
    },
    refetchInterval: 30000,
  });
}
