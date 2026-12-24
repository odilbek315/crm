import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { api } from '../../lib/api';
import { useAuth } from '../../lib/core/auth/AuthContext';
import { useRealtime } from './useRealtime';

export type CallStatus = 'ringing' | 'answered' | 'completed' | 'missed' | 'failed';
export interface Call {
  id: string; direction: 'in' | 'out'; status: CallStatus; from: string | null; to: string | null; clientNumber: string | null;
  ext: string | null; userId: string | null; user: string | null; customerId: string | null; customerName: string | null;
  leadId: string | null; leadName: string | null; leadCreated: boolean; startedAt: string; answeredAt: string | null; endedAt: string | null;
  durationSec: number | null; talkSec: number | null; recordingUrl: string | null; taskId: string | null;
}
export interface TelephonyStatus { feature: boolean; enabled: boolean; ext: string | null; clickToCall: boolean }
export interface OperatorStats { userId: string | null; user: string | null; ext: string | null; total: number; inbound: number; outbound: number; answered: number; missed: number; talkSec: number; avgTalkSec: number | null }
export interface CallStats {
  from: string; to: string; operators: OperatorStats[]; unreturned: number;
  totals: { total: number; inbound: number; outbound: number; answered: number; missed: number; talkSec: number; leadsCreated: number };
}
export interface Extension { userId: string; name: string; email: string; ext: string | null }

const useOrg = () => useAuth().activeOrgId;

export function useTelephonyStatus() {
  const org = useOrg();
  return useQuery<TelephonyStatus>({ queryKey: ['org', org, 'telephony-status'], queryFn: async () => (await api.get('/telephony/status')).data, enabled: !!org, staleTime: 60_000 });
}

/**
 * Operatorning hozirgi qo'ng'iroqlari. Server qo'ng'iroq o'zgarishini real vaqt ulanishi orqali darhol xabar qiladi
 * ("call.changed"); ulanish bo'lmasa (yoki uzilsa) har 3 soniyada so'raladi, ulanish bor paytida esa 30 s da zaxira tekshiruv.
 */
export function useActiveCalls(enabled: boolean) {
  const org = useOrg();
  const qc = useQueryClient();
  const live = useRealtime(org, (e) => {
    if (e.type === 'call.changed' || e.type === 'open') {
      qc.invalidateQueries({ queryKey: ['org', org, 'calls-active'] });
      if (e.type === 'call.changed') qc.invalidateQueries({ queryKey: ['org', org, 'calls'] });
    }
  }, enabled);
  return useQuery<Call[]>({
    queryKey: ['org', org, 'calls-active'], queryFn: async () => (await api.get('/calls/active')).data,
    enabled: !!org && enabled, refetchInterval: live ? 30_000 : 3_000, refetchIntervalInBackground: true,
  });
}

export function useCalls(p: { from: string; to: string; status?: string; direction?: string }) {
  const org = useOrg();
  return useQuery<Call[]>({
    queryKey: ['org', org, 'calls', p], queryFn: async () => (await api.get('/calls', { params: { ...p, status: p.status || undefined, direction: p.direction || undefined } })).data,
    enabled: !!org,
  });
}

export function useCallStats(from: string, to: string, enabled = true) {
  const org = useOrg();
  return useQuery<CallStats>({ queryKey: ['org', org, 'call-stats', from, to], queryFn: async () => (await api.get('/calls/stats', { params: { from, to } })).data, enabled: !!org && enabled });
}

export function useOriginate() {
  return useMutation({ mutationFn: async (number: string) => (await api.post('/calls/originate', { number })).data });
}

export function useExtensions(enabled = true) {
  const org = useOrg();
  return useQuery<Extension[]>({ queryKey: ['org', org, 'pbx-extensions'], queryFn: async () => (await api.get('/telephony/extensions')).data, enabled: !!org && enabled });
}

export function useSetExtension() {
  const qc = useQueryClient(); const org = useOrg();
  return useMutation({
    mutationFn: async ({ userId, ext }: { userId: string; ext: string | null }) => { await api.put(`/telephony/extensions/${userId}`, { ext }); },
    onSuccess: () => { qc.invalidateQueries({ queryKey: ['org', org, 'pbx-extensions'] }); qc.invalidateQueries({ queryKey: ['org', org, 'telephony-status'] }); },
  });
}

export function useConnectPbx() {
  const qc = useQueryClient(); const org = useOrg();
  return useMutation({
    mutationFn: async () => (await api.post('/integrations/pbx/connect')).data as { webhookUrl: string; token?: string | null },
    onSuccess: () => qc.invalidateQueries({ queryKey: ['org', org, 'telephony-status'] }),
  });
}

/** Maxfiy manzil va tokenni almashtirish: eskisi darhol ishlamaydi, ATS/3CX qayta sozlanadi. */
export function useRotatePbx() {
  const qc = useQueryClient(); const org = useOrg();
  return useMutation({
    mutationFn: async () => (await api.post('/integrations/pbx/rotate')).data as { webhookUrl: string; token: string },
    onSuccess: () => qc.invalidateQueries({ queryKey: ['org', org, 'telephony-status'] }),
  });
}

export const fmtSec = (s: number | null | undefined) => (s == null ? '—' : `${Math.floor(s / 60)}:${String(s % 60).padStart(2, '0')}`);

/** 3CX CRM shabloni (XML, korxonaning maxfiy manzili bilan) — yuklab olinadi va 3CX'ga import qilinadi. */
export function useThreeCxTemplate() {
  return useMutation({
    mutationFn: async () => {
      const res = await api.get('/integrations/pbx/3cx-template', { responseType: 'blob' });
      const url = URL.createObjectURL(res.data as Blob);
      const a = document.createElement('a');
      a.href = url; a.download = 'crm-3cx-template.xml';
      document.body.appendChild(a); a.click(); a.remove();
      setTimeout(() => URL.revokeObjectURL(url), 1000);
    },
  });
}
