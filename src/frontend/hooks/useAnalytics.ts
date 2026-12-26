import { useAuth } from '../../lib/core/auth/AuthContext';
import { useMyAccess } from './useOrgAdmin';
import { useQuery } from '@tanstack/react-query';
import { api } from '../../lib/api';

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
  /** Qaysi vidjet ma'lumoti yuklanmadi (403 emas, haqiqiy xato) — "bo'sh" o'rniga xato ko'rsatiladi. */
  failed: { approvals: boolean; tasks: boolean; feed: boolean };
}

/** Ruxsat yo'q bo'limlar (403) bo'sh qoladi: dashboard foydalanuvchining huquqiga qarab to'ldiriladi.
 *  Boshqa xatolar (tarmoq, 500) `failed` bo'lib qaytadi — vidjet "bo'sh" emas, xato ko'rsatadi. */
async function part<T>(p: Promise<T>, fallback: T): Promise<{ data: T; failed: boolean }> {
  try { return { data: await p, failed: false }; }
  catch (e) { return { data: fallback, failed: (e as { response?: { status?: number } })?.response?.status !== 403 }; }
}

export function useDashboardSummary() {
  // Huquqi yo'q bo'limlar umuman so'ralmaydi (konsolda 403 bo'lmasin); server baribir tekshiradi, part() 403 ni ham bo'sh deb oladi
  const { activeOrgId } = useAuth();
  const { data: access, isError: accessFailed } = useMyAccess(activeOrgId);
  const can = (p: string) => !!access && p in access.permissions;
  const skip = <T,>(fallback: T) => Promise.resolve({ data: fallback, failed: false });
  return useQuery<DashboardSummaryResponse>({
    queryKey: ['analytics', 'dashboard-summary', activeOrgId, can('approvals.read'), can('tasks.read'), can('audit.read')],
    enabled: !!access || accessFailed, // huquqlar olinmasa ham asosiy xulosa ko'rinadi (bo'limlar so'ralmaydi)
    queryFn: async () => {
      const [sum, ap, tk, au] = await Promise.all([
        api.get('/analytics/dashboard-summary').then((r) => r.data),
        can('approvals.read') ? part(api.get('/approvals', { params: { status: 'Pending', limit: 5 } }).then((r) => r.data.items as any[]), []) : skip<any[]>([]),
        can('tasks.read') ? part(api.get('/tasks', { params: { limit: 50 } }).then((r) => r.data.items as any[]), []) : skip<any[]>([]),
        can('audit.read') ? part(api.get('/audit-logs', { params: { limit: 10 } }).then((r) => r.data as any[]), []) : skip<any[]>([]),
      ]);
      const [approvals, tasks, audit] = [ap.data, tk.data, au.data];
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
        approvalQueue: approvals.map((a) => ({ ...a, requester: { name: a.requesterName ?? '', email: a.requesterEmail ?? '', role: a.requesterRole ?? '' } })),
        pendingTasks: tasks.filter((t) => t.status !== 'DONE').slice(0, 5),
        failed: { approvals: ap.failed, tasks: tk.failed, feed: au.failed },
      };
    },
    refetchInterval: 30000,
  });
}
