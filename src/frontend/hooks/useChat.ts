import { useCallback, useEffect, useRef, useState } from 'react';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { api } from '../../lib/api';
import { realtime } from '../../lib/realtime';
import { useRealtime } from './useRealtime';

export interface ChatMember { userId: string; name: string; role: string; lastRead: number }
export interface ChatMessage { id: number; conversationId: string; senderId: string; body: string; replyTo: number | null; createdAt: string; editedAt: string | null; deleted: boolean }
export interface ChatConversation { id: string; kind: 'direct' | 'group'; title: string | null; lastMessageAt: string | null; unread: number; last: ChatMessage | null; members: ChatMember[];
  /** Shaxsiy suhbatning ikkinchi tomoni korxonadan chiqqan bo'lsa — uning ismi (suhbat faqat tarix) */
  formerPeer?: string | null }

type ServerEvent =
  | { type: 'message.new' | 'message.edited'; data: ChatMessage }
  | { type: 'message.deleted'; data: { id: number; conversationId: string } }
  | { type: 'read'; data: { conversationId: string; userId: string; messageId: number } }
  | { type: 'typing'; data: { conversationId: string; userId: string } }
  | { type: 'conversation.updated'; data: { conversationId: string } }
  | { type: 'pong' };

export const convKey = (orgId: string | null) => ['chat', orgId, 'conversations'];
export const msgKey = (orgId: string | null, id: string | null) => ['chat', orgId, 'messages', id];
export const PAGE = 50;
/** Sahifa ko'rinmayotganda (boshqa tab, ekran o'chiq) xabar "o'qildi" deb belgilanmaydi. */
export const pageVisible = () => typeof document === 'undefined' || document.visibilityState === 'visible';

export function useConversations(orgId: string | null) {
  return useQuery<ChatConversation[]>({ queryKey: convKey(orgId), queryFn: async () => (await api.get('/chat/conversations')).data, enabled: !!orgId, staleTime: 15_000 });
}

export function useMessages(orgId: string | null, conversationId: string | null) {
  return useQuery<ChatMessage[]>({
    queryKey: msgKey(orgId, conversationId),
    queryFn: async () => (await api.get(`/chat/conversations/${conversationId}/messages`, { params: { limit: PAGE } })).data,
    enabled: !!orgId && !!conversationId,
  });
}

/** Eskiroq xabarlar: `before` kursori (eng eski yuklangan xabar id'si) bilan, keshning boshiga qo'shiladi.
 *  Qaytadi: yana eskiroq xabar bormi. */
export function useOlderMessages(orgId: string | null) {
  const qc = useQueryClient();
  return useCallback(async (conversationId: string, beforeId: number): Promise<boolean> => {
    const older: ChatMessage[] = (await api.get(`/chat/conversations/${conversationId}/messages`, { params: { limit: PAGE, before: beforeId } })).data;
    qc.setQueryData<ChatMessage[]>(msgKey(orgId, conversationId), (old = []) => {
      const have = new Set(old.map((m) => m.id));
      return [...older.filter((m) => !have.has(m.id)), ...old];
    });
    return older.length >= PAGE;
  }, [qc, orgId]);
}

/** Chat hodisalari umumiy real vaqt ulanishidan (src/lib/realtime.ts) olinadi. */
export function useChatSocket(orgId: string | null, activeConversation: string | null, myId: string | null) {
  const qc = useQueryClient();
  const [typing, setTyping] = useState<Record<string, { userId: string; until: number }>>({});
  const activeRef = useRef(activeConversation);
  activeRef.current = activeConversation;

  const handle = useCallback((e: ServerEvent) => {
    if (e.type === 'message.new') {
      const m = e.data;
      qc.setQueryData<ChatMessage[]>(msgKey(orgId, m.conversationId), (old) => (old && !old.some((x) => x.id === m.id) ? [...old, m] : old));
      qc.invalidateQueries({ queryKey: convKey(orgId) });
      if (activeRef.current === m.conversationId && m.senderId !== myId && pageVisible()) {
        api.post(`/chat/conversations/${m.conversationId}/read`, { messageId: m.id }).catch(() => {});
      }
    } else if (e.type === 'message.edited') {
      qc.setQueryData<ChatMessage[]>(msgKey(orgId, e.data.conversationId), (old) => old?.map((x) => (x.id === e.data.id ? { ...x, body: e.data.body, editedAt: e.data.editedAt } : x)));
      qc.invalidateQueries({ queryKey: convKey(orgId) });
    } else if (e.type === 'message.deleted') {
      qc.setQueryData<ChatMessage[]>(msgKey(orgId, e.data.conversationId), (old) => old?.map((x) => (x.id === e.data.id ? { ...x, body: '', deleted: true } : x)));
      qc.invalidateQueries({ queryKey: convKey(orgId) });
    } else if (e.type === 'conversation.updated' || e.type === 'read') {
      qc.invalidateQueries({ queryKey: convKey(orgId) });
    } else if (e.type === 'typing') {
      const { conversationId, userId } = e.data;
      setTyping((t) => ({ ...t, [conversationId]: { userId, until: Date.now() + 3500 } }));
    }
  }, [qc, orgId, myId]);

  const connected = useRealtime(orgId, (e) => {
    if (e.type === 'open') qc.invalidateQueries({ queryKey: ['chat', orgId] }); // uzilish vaqtida o'tkazib yuborilganlarni qayta yuklash
    else handle(e as ServerEvent);
  });

  // "Yozmoqda…" 3.5 s dan keyin o'chadi
  useEffect(() => {
    const t = setInterval(() => setTyping((cur) => {
      const now = Date.now(); const next = Object.fromEntries(Object.entries(cur).filter(([, v]) => v.until > now));
      return Object.keys(next).length === Object.keys(cur).length ? cur : next;
    }), 1000);
    return () => clearInterval(t);
  }, []);

  const sendTyping = useCallback((conversationId: string) => realtime.send({ type: 'typing', conversationId }), []);

  return { connected, typing, sendTyping };
}
