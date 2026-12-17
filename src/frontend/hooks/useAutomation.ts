import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { api } from '../../lib/api';

export interface RuleCondition { field: string; op: string; value?: string }
export interface RuleAction {
  type: 'create_task' | 'assign' | 'set_status' | 'notify' | 'send_sms';
  title?: string; dueInHours?: number; priority?: 'LOW' | 'MEDIUM' | 'HIGH'; assignee?: string;
  userIds?: string[]; value?: string; text?: string; to?: string;
}
export interface AutomationRule {
  id: string; name: string; enabled: boolean; trigger: string; conditions: RuleCondition[]; actions: RuleAction[];
  runCount: number; lastRunAt: string | null; createdAt: string;
}
export interface AutomationRun { id: number; ruleId: string; rule: string | null; entity: string; entityId: string; status: 'ok' | 'skipped' | 'error'; message: string | null; at: string }
export interface AutomationMeta { triggers: string[]; ops: string[]; actions: string[]; fields: Record<string, string[]> }

export const useAutomationMeta = () =>
  useQuery<AutomationMeta>({ queryKey: ['automation', 'meta'], queryFn: async () => (await api.get('/automation/meta')).data, staleTime: Infinity });
export const useAutomationRules = () =>
  useQuery<AutomationRule[]>({ queryKey: ['automation', 'rules'], queryFn: async () => (await api.get('/automation/rules')).data });
export const useAutomationRuns = () =>
  useQuery<AutomationRun[]>({ queryKey: ['automation', 'runs'], queryFn: async () => (await api.get('/automation/runs')).data, refetchInterval: 15000 });

export function useAutomationMutation<T>(fn: (a: T) => Promise<unknown>) {
  const qc = useQueryClient();
  return useMutation({ mutationFn: fn, onSuccess: () => qc.invalidateQueries({ queryKey: ['automation'] }) });
}

export interface MyTelegram { botEnabled: boolean; linked: boolean; username: string | null }
export const useMyTelegram = () =>
  useQuery<MyTelegram>({ queryKey: ['me', 'telegram'], queryFn: async () => (await api.get('/me/telegram')).data, refetchInterval: 10000 });
