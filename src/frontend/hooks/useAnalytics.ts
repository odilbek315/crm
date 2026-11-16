import { useQuery } from '@tanstack/react-query';
import { api, listAll } from '../../lib/api';

export interface DashboardSummaryResponse {
  totalCustomers: number;
  totalDeals: number;
  newLeadsCount: number;
  inProgressLeadsCount: number;
  todayTasksCount: number;
  monthlyRevenue: number;
  topEmployees: any[];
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
      const [sum, approvals, tasks, customers, audit] = await Promise.all([
        api.get('/analytics/dashboard-summary').then((r) => r.data),
        safe(listAll<any>('/approvals', { status: 'Pending', limit: 5 }), []),
        safe(listAll<any>('/tasks', { limit: 20 }), []),
        safe(listAll<any>('/customers', { limit: 50 }), []),
        safe(api.get('/audit-logs', { params: { limit: 10 } }).then((r) => r.data as any[]), []),
      ]);
      const leads = sum.leads ?? {};
      return {
        totalCustomers: sum.customers?.count ?? 0,
        totalDeals: sum.deals?.open ?? 0,
        newLeadsCount: leads.New ?? 0,
        inProgressLeadsCount: (leads.Contacted ?? 0) + (leads.Qualified ?? 0),
        todayTasksCount: (sum.tasks?.TODO ?? 0) + (sum.tasks?.IN_PROGRESS ?? 0),
        monthlyRevenue: sum.invoices?.paid ?? 0,
        topEmployees: [],
        topCustomers: [...customers].sort((a, b) => Number(b.value) - Number(a.value)).slice(0, 5),
        activityFeed: audit.map((a) => ({ id: String(a.id), action: a.action, entityType: a.entityType, timestamp: a.at })),
        approvalQueue: approvals.map((a) => ({ ...a, requester: { name: a.requesterName ?? '', email: a.requesterEmail ?? '', role: '' } })),
        pendingTasks: tasks.filter((t) => t.status !== 'DONE').slice(0, 5),
      };
    },
    refetchInterval: 30000,
  });
}
