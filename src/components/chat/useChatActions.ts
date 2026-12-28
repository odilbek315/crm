import { useMutation, useQueryClient } from '@tanstack/react-query';
import { api, apiErrorMessage } from '../../lib/api';
import { useToast } from '../ui/dialog';
import { type ChatMessage, type ChatPoll, type ChatReaction, msgKey } from '../../frontend/hooks/useChat';
import { patchMessage, setPoll, setReactions, toggleReaction } from '../../frontend/hooks/chatCache';

/**
 * Reaksiya: optimistik (darhol ko'rinadi), xatoda faqat shu xabarning reaksiyalari avvalgi holatga qaytadi
 * (orada WS orqali kelgan boshqa o'zgarishlar bosib ketilmaydi), muvaffaqiyatda server ro'yxati yoziladi.
 */
export function useReactionToggle(orgId: string | null, myId: string | null) {
  const qc = useQueryClient();
  const toast = useToast();
  return useMutation({
    mutationFn: async (v: { message: ChatMessage; emoji: string; active: boolean }) =>
      (await api.post(`/chat/messages/${v.message.id}/reactions`, { emoji: v.emoji, active: v.active })).data as { reactions: ChatReaction[] },
    onMutate: (v) => {
      const key = msgKey(orgId, v.message.conversationId);
      const before = qc.getQueryData<ChatMessage[]>(key)?.find((m) => m.id === v.message.id)?.reactions ?? v.message.reactions;
      if (myId) qc.setQueryData<ChatMessage[]>(key, (old) => patchMessage(old, v.message.id, (m) => ({ ...m, reactions: toggleReaction(m.reactions, v.emoji, myId, v.active) })));
      return { before };
    },
    onError: (e, v, ctx) => {
      if (ctx) qc.setQueryData<ChatMessage[]>(msgKey(orgId, v.message.conversationId), (old) => setReactions(old, v.message.id, ctx.before));
      toast.error(apiErrorMessage(e));
    },
    onSuccess: (d, v) => {
      if (Array.isArray(d?.reactions)) qc.setQueryData<ChatMessage[]>(msgKey(orgId, v.message.conversationId), (old) => setReactions(old, v.message.id, d.reactions));
    },
  });
}

/** Ovoz berish / qaytarib olish (bo'sh massiv) va yopish: javob — joriy foydalanuvchiga mos PollView. */
export function usePollActions(orgId: string | null) {
  const qc = useQueryClient();
  const toast = useToast();
  const write = (m: ChatMessage, p: ChatPoll) => qc.setQueryData<ChatMessage[]>(msgKey(orgId, m.conversationId), (old) => setPoll(old, m.id, p));
  const vote = useMutation({
    mutationFn: async (v: { message: ChatMessage; options: number[] }) => (await api.post(`/chat/messages/${v.message.id}/vote`, { options: v.options })).data as ChatPoll,
    onSuccess: (p, v) => write(v.message, p),
    onError: (e) => toast.error(apiErrorMessage(e)),
  });
  const close = useMutation({
    mutationFn: async (v: { message: ChatMessage }) => (await api.post(`/chat/messages/${v.message.id}/poll/close`)).data as ChatPoll,
    onSuccess: (p, v) => write(v.message, p),
    onError: (e) => toast.error(apiErrorMessage(e)),
  });
  return { vote, close };
}
