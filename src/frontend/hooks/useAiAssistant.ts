import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { api } from '../../lib/api';
import { useAuth } from '../../lib/core/auth/AuthContext';

export type AiMode = 'off' | 'read' | 'confirm';
export type AiReason = 'plan' | 'org_disabled' | 'mode_off' | 'no_key';
export interface AiTool { name: string; title: string; write: boolean; allowed: boolean }
export interface AiAssistantStatus {
  enabled: boolean;
  reason: AiReason | null;
  reasonText: string | null;
  source: 'platform' | 'own' | null;
  provider: string | null;
  model: string | null;
  mode: AiMode;
  canConfigure: boolean;
  tools: AiTool[];
}
export type AiActionStatus = 'pending' | 'running' | 'done' | 'canceled' | 'failed' | 'expired';
export interface AiAction { id: string; tool: string; summary: string; status: AiActionStatus; result: string | null; link: string | null }
export interface AiMessage { id: string; role: 'user' | 'assistant'; text: string; createdAt: string; actions: AiAction[] }
export interface AiConversationSummary { id: string; title: string; updatedAt: string; messageCount: number }
export interface AiConversation { id: string; title: string; updatedAt: string; messages: AiMessage[] }

export const AI_PROVIDER_NAMES: Record<string, string> = { ai_gemini: 'Google Gemini', ai_openai: 'OpenAI', ai_claude: 'Anthropic Claude' };

const keys = {
  status: (org: string | null) => ['org', org, 'ai-assistant'] as const,
  list: (org: string | null) => ['org', org, 'ai-conversations'] as const,
  conv: (org: string | null, id: string | null) => ['org', org, 'ai-conversation', id] as const,
};

export function useAiAssistantStatus(enabled = true) {
  const { activeOrgId: org } = useAuth();
  return useQuery<AiAssistantStatus>({
    queryKey: keys.status(org), enabled: !!org && enabled, staleTime: 60_000,
    queryFn: async () => (await api.get('/ai/assistant')).data,
  });
}

export function useAiConversations() {
  const { activeOrgId: org } = useAuth();
  return useQuery<AiConversationSummary[]>({ queryKey: keys.list(org), enabled: !!org, queryFn: async () => (await api.get('/ai/conversations')).data });
}

export function useAiConversation(id: string | null) {
  const { activeOrgId: org } = useAuth();
  return useQuery<AiConversation>({
    queryKey: keys.conv(org, id), enabled: !!org && !!id, staleTime: 30_000,
    queryFn: async () => (await api.get(`/ai/conversations/${id}`)).data,
  });
}

export function useAiSetMode() {
  const { activeOrgId: org } = useAuth();
  const qc = useQueryClient();
  return useMutation({
    mutationFn: async (mode: AiMode) => { await api.put('/ai/assistant/settings', { mode }); },
    onSuccess: () => qc.invalidateQueries({ queryKey: keys.status(org) }),
  });
}

export function useAiDeleteConversation() {
  const { activeOrgId: org } = useAuth();
  const qc = useQueryClient();
  return useMutation({
    mutationFn: async (id: string) => { await api.delete(`/ai/conversations/${id}`); return id; },
    onSuccess: (id) => {
      qc.removeQueries({ queryKey: keys.conv(org, id) });
      return qc.invalidateQueries({ queryKey: keys.list(org) });
    },
  });
}

/** Xabar yuborish: server foydalanuvchi xabari va AI javobini saqlab, javobni qaytaradi. Kesh shu yerda yangilanadi. */
export function useAiSend() {
  const { activeOrgId: org } = useAuth();
  const qc = useQueryClient();
  return useMutation({
    mutationFn: async (v: { conversationId: string | null; message: string }) =>
      (await api.post('/ai/chat', { conversationId: v.conversationId ?? undefined, message: v.message }, { timeout: 120_000 })).data as { conversationId: string; message: AiMessage },
    onSuccess: (r, v) => {
      const userMsg: AiMessage = { id: `local-${Date.now()}`, role: 'user', text: v.message, createdAt: new Date().toISOString(), actions: [] };
      qc.setQueryData<AiConversation>(keys.conv(org, r.conversationId), (old) => old
        ? { ...old, updatedAt: r.message.createdAt, messages: [...old.messages, userMsg, r.message] }
        : { id: r.conversationId, title: v.message.slice(0, 80), updatedAt: r.message.createdAt, messages: [userMsg, r.message] });
      void qc.invalidateQueries({ queryKey: keys.list(org) });
    },
  });
}

/** Amal kartasini keshda yangilaydi (tasdiq/bekor javobidan keyin). */
function patchAction(qc: ReturnType<typeof useQueryClient>, org: string | null, conversationId: string | null, patch: Partial<AiAction> & { id: string }) {
  qc.setQueryData<AiConversation>(keys.conv(org, conversationId), (old) => old && {
    ...old,
    messages: old.messages.map((m) => ({ ...m, actions: m.actions.map((a) => (a.id === patch.id ? { ...a, ...patch } : a)) })),
  });
}

export function useAiActionDecision(conversationId: string | null) {
  const { activeOrgId: org } = useAuth();
  const qc = useQueryClient();
  return useMutation({
    mutationFn: async (v: { id: string; decision: 'confirm' | 'cancel' }) =>
      (await api.post(`/ai/actions/${v.id}/${v.decision}`, {}, { timeout: 60_000 })).data as Partial<AiAction> & { id: string },
    onMutate: (v) => { if (v.decision === 'confirm') patchAction(qc, org, conversationId, { id: v.id, status: 'running' }); },
    onSuccess: (r, v) => {
      patchAction(qc, org, conversationId, { ...r, id: r.id ?? v.id });
      // Amal CRM ma'lumotini o'zgartirdi: ro'yxatlar yangilansin (suhbat keshi allaqachon to'g'ri)
      if (v.decision === 'confirm' && r.status === 'done') {
        void qc.invalidateQueries({ predicate: (q) => !(q.queryKey[0] === 'org' && q.queryKey[2] === 'ai-conversation') });
      }
    },
    // Xato (masalan, 409 — allaqachon hal qilingan/muddati o'tgan): haqiqiy holatni serverdan olamiz
    onError: () => qc.invalidateQueries({ queryKey: keys.conv(org, conversationId) }),
  });
}

type ErrLike = { response?: { status?: number; data?: { title?: string; code?: string } }; code?: string } | null | undefined;

/** Server xatosini foydalanuvchiga tushunarli matnga aylantiradi. `t` — useI18n().t */
export function aiErrorText(err: unknown, t: (k: string) => string): string {
  const e = err as ErrLike;
  const status = e?.response?.status;
  const code = e?.response?.data?.code;
  const title = e?.response?.data?.title;
  if (code === 'ai_rate_limited') return t('aic.err.rate');
  if (code === 'ai_org_rate_limited') return t('aic.err.orgRate');
  if (code === 'ai_unavailable') return t('aic.err.unavailable');
  if (code === 'ai_own_key_failed') return t('aic.err.ownKey');
  if (code === 'ai_disabled') return t('aic.err.disabled');
  if (code === 'ai_chat_off') return t('aic.err.chatOff');
  if (code === 'ai_actions_disabled') return t('aic.err.actionsOff');
  if (code === 'ai_action_expired') return t('aic.err.expired');
  if (code === 'ai_action_closed') return t('aic.err.closed');
  if (status === 402) return t('aic.err.plan');
  if (status === 403) return title && !title.includes('CSRF') ? title : t('aic.err.forbidden');
  if (!e?.response) return e?.code === 'ECONNABORTED' ? t('aic.err.timeout') : t('aic.err.network');
  return title || t('aic.err.generic');
}
