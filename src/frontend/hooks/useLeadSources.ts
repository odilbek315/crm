import { useCallback } from 'react';
import { useI18n } from '../../lib/i18n';
import { dataLabel } from '../../lib/i18n-util';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { api } from '../../lib/api';
import { useAuth } from '../../lib/core/auth/AuthContext';

export type SourceKind = 'website' | 'web_form' | 'telegram' | 'instagram' | 'facebook' | 'whatsapp' | 'phone' | 'referral' | 'event' | 'ads' | 'other';
export const SOURCE_KINDS: SourceKind[] = ['website', 'web_form', 'telegram', 'instagram', 'facebook', 'whatsapp', 'phone', 'referral', 'event', 'ads', 'other'];
export interface LeadSource { id: string; code: string; name: string; kind: SourceKind; isActive: boolean; isSystem: boolean }
export interface SourceRow {
  source: string; name: string | null; kind: SourceKind | null; leads: number; converted: number; conversionRate: number | null;
  wonDeals: number; wonValue: number; spend: number | null; costPerLead: number | null; costPerConversion: number | null; roi: number | null;
}
export interface SourceReport {
  from: string; to: string; rows: SourceRow[];
  campaigns: { source: string; campaign: string; leads: number; converted: number }[];
  totals: { leads: number; converted: number; spend: number | null; wonValue: number };
  dealsVisible: boolean;
}
export interface SpendEntry { source: string; month: string; amount: number; note: string | null }
export interface WebForm {
  id: string; name: string; publicKey: string; source: string; fields: string[]; successMessage: string | null; redirectUrl: string | null;
  allowedOrigins: string[]; isActive: boolean; submissions: number; lastSubmissionAt: string | null; createdAt: string;
}

const useOrgKey = () => useAuth().activeOrgId;

export function useLeadSources() {
  const org = useOrgKey();
  const { t } = useI18n();
  // Korxonaga avtomatik qo'shilgan standart nomlar ("Telefon qo'ng'irog'i"...) joriy tilda; foydalanuvchi bergan nom o'zgarishsiz
  const select = useCallback((list: LeadSource[]) => list.map((s) => ({ ...s, name: dataLabel(t, s.name) })), [t]);
  return useQuery<LeadSource[]>({ queryKey: ['org', org, 'lead-sources'], queryFn: async () => (await api.get('/lead-sources')).data, enabled: !!org, select });
}

export function useSaveLeadSource() {
  const qc = useQueryClient(); const org = useOrgKey();
  return useMutation({
    mutationFn: async ({ id, ...body }: { id?: string; name?: string; code?: string; kind?: SourceKind; isActive?: boolean }) =>
      id ? (await api.patch(`/lead-sources/${id}`, body)).data : (await api.post('/lead-sources', body)).data,
    onSuccess: () => qc.invalidateQueries({ queryKey: ['org', org, 'lead-sources'] }),
  });
}

export function useSourceReport(from: string, to: string, enabled = true) {
  const org = useOrgKey();
  return useQuery<SourceReport>({
    queryKey: ['org', org, 'lead-source-report', from, to],
    queryFn: async () => (await api.get('/lead-sources/report', { params: { from, to } })).data,
    enabled: !!org && enabled,
  });
}

export function useSpend(year: number) {
  const org = useOrgKey();
  return useQuery<SpendEntry[]>({ queryKey: ['org', org, 'ad-spend', year], queryFn: async () => (await api.get('/lead-sources/spend', { params: { year } })).data, enabled: !!org });
}

export function useSetSpend() {
  const qc = useQueryClient(); const org = useOrgKey();
  return useMutation({
    mutationFn: async (b: { source: string; month: string; amount: number; note?: string | null }) => { await api.put('/lead-sources/spend', b); },
    onSuccess: () => {
      qc.invalidateQueries({ queryKey: ['org', org, 'ad-spend'] });
      qc.invalidateQueries({ queryKey: ['org', org, 'lead-source-report'] });
    },
  });
}

export function useWebForms(enabled = true) {
  const org = useOrgKey();
  return useQuery<WebForm[]>({ queryKey: ['org', org, 'web-forms'], queryFn: async () => (await api.get('/web-forms')).data, enabled: !!org && enabled });
}

export function useSaveWebForm() {
  const qc = useQueryClient(); const org = useOrgKey();
  return useMutation({
    mutationFn: async ({ id, ...body }: Partial<Omit<WebForm, 'publicKey' | 'submissions' | 'lastSubmissionAt' | 'createdAt'>>) =>
      id ? (await api.patch(`/web-forms/${id}`, body)).data : (await api.post('/web-forms', body)).data,
    onSuccess: () => qc.invalidateQueries({ queryKey: ['org', org, 'web-forms'] }),
  });
}

export function useDeleteWebForm() {
  const qc = useQueryClient(); const org = useOrgKey();
  return useMutation({
    mutationFn: async (id: string) => { await api.delete(`/web-forms/${id}`); },
    onSuccess: () => qc.invalidateQueries({ queryKey: ['org', org, 'web-forms'] }),
  });
}

export function useConnectTelegram() {
  const qc = useQueryClient(); const org = useOrgKey();
  return useMutation({
    mutationFn: async () => (await api.post('/integrations/telegram_bot/connect')).data as { ok: boolean; username: string | null },
    onSettled: () => qc.invalidateQueries({ queryKey: ['org', org, 'integrations'] }),
  });
}

/** Ommaviy forma manzili: brauzer qaysi hostdan API'ga murojaat qilsa, tashqi sayt ham o'sha manzilga yuboradi. */
export function publicFormUrl(key: string) {
  const base = `${window.location.origin}/api/v1`; // api.ts baseURL bilan bir xil (nisbiy /api/v1)
  return `${base}/public/forms/${key}`;
}

/** Lid formasidagi "Manba" tanlovi: faol kanallar + joriy qiymat (ro'yxatda bo'lmasa ham saqlanib qoladi). */
export function sourceOptions(sources: LeadSource[] | undefined, current: string | null | undefined, emptyLabel: string) {
  const list = (sources ?? []).filter((s) => s.isActive || s.code === current).map((s) => ({ value: s.code, label: s.name }));
  if (current && !list.some((o) => o.value === current)) list.push({ value: current, label: current });
  return [{ value: '', label: emptyLabel }, ...list];
}

export function sourceName(sources: LeadSource[] | undefined, code: string | null | undefined) {
  if (!code) return null;
  return sources?.find((s) => s.code === code)?.name ?? code;
}
