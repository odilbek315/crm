import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { api } from '../../lib/api';
import { convKey, pinsKey } from '../../frontend/hooks/useChat';

export type MuteDuration = '1h' | '8h' | '1d' | '1w' | 'forever' | 'off';
export interface GroupSettingsPatch { membersCanEdit?: boolean; membersCanAdd?: boolean; membersCanPin?: boolean; historyVisible?: boolean }

/** Bitta amal: muvaffaqiyatda suhbatlar ro'yxati yangilanadi (WS ham xabar beradi). */
function useAct<V>(orgId: string | null, fn: (v: V) => Promise<unknown>) {
  const qc = useQueryClient();
  return useMutation({ mutationFn: fn, onSuccess: () => qc.invalidateQueries({ queryKey: convKey(orgId) }) });
}

/** Guruhni boshqarish amallari (docs/CHAT_GROUPS.md). Huquqni server tekshiradi; interfeys faqat ko'rsatadi/yashiradi. */
export function useGroupActions(orgId: string | null, conversationId: string) {
  const base = `/chat/conversations/${conversationId}`;
  return {
    updateInfo: useAct(orgId, (v: { title?: string; description?: string }) => api.patch(base, v)),
    updateSettings: useAct(orgId, (v: GroupSettingsPatch) => api.patch(`${base}/settings`, v)),
    addMembers: useAct(orgId, (userIds: string[]) => api.post(`${base}/members`, { userIds })),
    removeMember: useAct(orgId, (userId: string) => api.delete(`${base}/members/${userId}`)),
    setRole: useAct(orgId, (v: { userId: string; admin: boolean }) => api.put(`${base}/members/${v.userId}/role`, { admin: v.admin })),
    archive: useAct(orgId, (archived: boolean) => (archived ? api.post(`${base}/archive`) : api.delete(`${base}/archive`))),
    deleteGroup: useAct(orgId, () => api.delete(base)),
    putPhoto: useAct(orgId, (blob: Blob) => api.put(`${base}/photo`, blob, { headers: { 'Content-Type': blob.type } })),
    deletePhoto: useAct(orgId, () => api.delete(`${base}/photo`)),
    mute: useAct(orgId, (duration: MuteDuration) => api.put(`${base}/mute`, { duration })),
    invite: useInvite(orgId, conversationId),
  };
}

/** Taklif havolasi (faqat a'zo qo'sha oladiganlarga). Token — URL'da faqat `/chat?join=…` sifatida ulashiladi. */
export function useInvite(orgId: string | null, conversationId: string) {
  const qc = useQueryClient();
  const key = ['chat', orgId, 'invite', conversationId];
  const q = useQuery<string | null>({
    queryKey: key,
    queryFn: async () => ((await api.get(`/chat/conversations/${conversationId}/invite`)).data as { token: string | null }).token,
    enabled: false, retry: false,
  });
  const set = useMutation({
    mutationFn: async (revoke: boolean) => ((revoke ? await api.delete(`/chat/conversations/${conversationId}/invite`) : await api.post(`/chat/conversations/${conversationId}/invite`)).data as { token: string | null }).token,
    onSuccess: (token) => { qc.setQueryData(key, token); void qc.invalidateQueries({ queryKey: convKey(orgId) }); },
  });
  return { query: q, set };
}

export const inviteUrl = (token: string) => `${window.location.origin}/chat?join=${encodeURIComponent(token)}`;

/** Xabarni qadash / olish. */
export function usePinAction(orgId: string | null, conversationId: string) {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: async (v: { id: number; pinned: boolean }) => api.post(`/chat/messages/${v.id}/pin`, { pinned: v.pinned }),
    onSuccess: () => qc.invalidateQueries({ queryKey: pinsKey(orgId, conversationId) }),
  });
}
