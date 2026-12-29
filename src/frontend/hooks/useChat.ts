import { useCallback, useEffect, useRef, useState } from 'react';
import { type QueryClient, useQuery, useQueryClient } from '@tanstack/react-query';
import { api } from '../../lib/api';
import { realtime } from '../../lib/realtime';
import { useRealtime } from './useRealtime';
import { appendMessage, applyEdited, markDeleted, normalizeMessage, setPoll, setReactions } from './chatCache';
import { normalizeAttachment } from '../../components/chat/format';

export interface ChatMember { userId: string; name: string; role: string; lastRead: number; joinedAt?: string | null }
/** Biriktirma (docs/CHAT_MEDIA.md → AttachmentView). */
export interface ChatAttachment {
  id: string; kind: 'image' | 'file'; name: string; contentType: string; size: number;
  width: number | null; height: number | null; hasThumb: boolean;
}
export interface ChatReaction { emoji: string; userIds: string[] }
export interface ChatReplyPreview { id: number; senderId: string; snippet: string; deleted: boolean; kind: 'text' | 'poll'; attachments: number; images?: number }
export interface ChatPollOption { text: string; votes: number | null; voters: string[] | null }
/** Har bir foydalanuvchiga o'z ko'rinishi (ovozlar/natija ko'rinishi unga bog'liq). "Yopish" — xabar muallifi va ochiq bo'lsa. */
export interface ChatPoll {
  kind: 'poll' | 'quiz'; anonymous: boolean; multiple: boolean;
  options: ChatPollOption[]; totalVoters: number | null; myVotes: number[];
  correctOption: number | null; explanation: string | null;
  closesAt: string | null; closed: boolean;
}
/** Tizim xabari (docs/CHAT_GROUPS.md): kim (senderId) nima qildi. users — tegishli a'zolar, text — yangi nom, ref — qadalgan xabar. */
export type SystemEventType = 'created' | 'added' | 'removed' | 'left' | 'joined' | 'admin' | 'unadmin' | 'promoted' | 'title' | 'description'
  | 'photo' | 'photo_removed' | 'settings' | 'archived' | 'unarchived' | 'pinned';
export interface SystemEvent { type: SystemEventType; users: string[]; text: string | null; ref: number | null }
export interface ChatMessage {
  id: number; conversationId: string; senderId: string; body: string; replyTo: number | null; createdAt: string; editedAt: string | null; deleted: boolean;
  kind: 'text' | 'poll' | 'system';
  system?: SystemEvent | null;
  reply: ChatReplyPreview | null;
  attachments: ChatAttachment[];
  reactions: ChatReaction[];
  poll: ChatPoll | null;
}
export interface GroupSettings { membersCanEdit: boolean; membersCanAdd: boolean; membersCanPin: boolean; historyVisible: boolean }
/** Mening huquqlarim (server chat_can() bilan bir xil; baribir server tekshiradi). */
export interface ConversationCan { edit: boolean; add: boolean; pin: boolean; admin: boolean }
export interface ChatConversation { id: string; kind: 'direct' | 'group'; title: string | null; lastMessageAt: string | null; unread: number; last: ChatMessage | null; members: ChatMember[];
  /** Shaxsiy suhbatning ikkinchi tomoni korxonadan chiqqan bo'lsa — uning ismi (suhbat faqat tarix) */
  formerPeer?: string | null;
  description?: string | null;
  /** Guruh rasmi versiyasi (URL ?v=); yo'q — null */
  photoV?: number | null;
  settings?: GroupSettings | null;
  /** Arxivlangan guruh — faqat o'qish */
  archivedAt?: string | null;
  /** Men uchun ovozsiz shu vaqtgacha (9999-yil — doimiy) */
  mutedUntil?: string | null;
  myRole?: string;
  can?: ConversationCan | null;
  hasInvite?: boolean }

export interface ChatMediaItem { messageId: number; senderId: string; createdAt: string; attachment: ChatAttachment }
export interface ChatPin { message: ChatMessage; pinnedBy: string; pinnedAt: string }

/** Huquqlar (eski server javobida bo'lmasa — shaxsiy suhbatda qadash, guruhda faqat admin). */
export function canOf(c: ChatConversation): ConversationCan {
  if (c.can) return c.can;
  if (c.kind === 'direct') return { edit: false, add: false, pin: true, admin: false };
  const admin = c.myRole === 'admin';
  return { edit: admin, add: admin, pin: admin, admin };
}
export const isMuted = (c: ChatConversation, now = Date.now()) => !!c.mutedUntil && new Date(c.mutedUntil).getTime() > now;
export const isArchived = (c: ChatConversation) => !!c.archivedAt;
export const groupPhotoUrl = (c: Pick<ChatConversation, 'id' | 'photoV'>) =>
  c.photoV ? `/api/v1/chat/conversations/${encodeURIComponent(c.id)}/photo?v=${c.photoV}` : null;

type ServerEvent =
  | { type: 'message.new' | 'message.edited'; data: ChatMessage }
  | { type: 'message.deleted'; data: { id: number; conversationId: string } }
  | { type: 'message.reactions'; data: { messageId: number; conversationId: string; reactions: ChatReaction[] } }
  | { type: 'poll.updated'; data: { messageId: number; conversationId: string } }
  | { type: 'read'; data: { conversationId: string; userId: string; messageId: number } }
  | { type: 'typing'; data: { conversationId: string; userId: string } }
  | { type: 'conversation.updated'; data: { conversationId: string } }
  | { type: 'conversation.deleted'; data: { conversationId: string } }
  | { type: 'pins.updated'; data: { conversationId: string } }
  | { type: 'pong' };

export const convKey = (orgId: string | null) => ['chat', orgId, 'conversations'];
export const msgKey = (orgId: string | null, id: string | null) => ['chat', orgId, 'messages', id];
export const pinsKey = (orgId: string | null, id: string | null) => ['chat', orgId, 'pins', id];
export const mediaKey = (orgId: string | null, id: string | null, type: 'media' | 'files') => ['chat', orgId, 'media', id, type];
export const PAGE = 50;
/** Sahifa ko'rinmayotganda (boshqa tab, ekran o'chiq) xabar "o'qildi" deb belgilanmaydi. */
export const pageVisible = () => typeof document === 'undefined' || document.visibilityState === 'visible';

export function useConversations(orgId: string | null) {
  return useQuery<ChatConversation[]>({
    queryKey: convKey(orgId),
    queryFn: async () => ((await api.get('/chat/conversations')).data as ChatConversation[]).map((c) => (c.last ? { ...c, last: normalizeMessage(c.last) } : c)),
    enabled: !!orgId, staleTime: 15_000,
  });
}

/** Xabarlar ro'yxati javobi → to'liq shakl (eski server javobida yangi maydonlar bo'lmasa ham). */
export const normalizeList = (data: unknown): ChatMessage[] => (Array.isArray(data) ? data.map(normalizeMessage) : []);

/**
 * So'rovnomaning joriy foydalanuvchiga mos ko'rinishini qayta olib keshga yozadi (WS `poll.updated`, muallifning yangi so'rovnomasi).
 * Bir xabar uchun bir vaqtda bitta so'rov: kutish paytida yana hodisa kelsa — tugagach yana bir marta olinadi.
 */
const pollInflight = new Map<string, boolean>();
export async function refreshPoll(qc: QueryClient, orgId: string | null, conversationId: string, messageId: number): Promise<void> {
  const key = `${orgId}:${messageId}`;
  if (pollInflight.has(key)) { pollInflight.set(key, true); return; }
  pollInflight.set(key, false);
  try {
    for (;;) {
      try {
        const poll = (await api.get(`/chat/messages/${messageId}/poll`)).data as ChatPoll;
        qc.setQueryData<ChatMessage[]>(msgKey(orgId, conversationId), (old) => setPoll(old, messageId, poll));
      } catch { /* xabar o'chirilgan yoki ulanish uzilgan — keyingi hodisa/qayta ulanishda yangilanadi */ }
      if (!pollInflight.get(key)) break;
      pollInflight.set(key, false);
    }
  } finally { pollInflight.delete(key); }
}

export function useMessages(orgId: string | null, conversationId: string | null) {
  return useQuery<ChatMessage[]>({
    queryKey: msgKey(orgId, conversationId),
    queryFn: async () => normalizeList((await api.get(`/chat/conversations/${conversationId}/messages`, { params: { limit: PAGE } })).data),
    enabled: !!orgId && !!conversationId,
  });
}

/** Eskiroq xabarlar: `before` kursori (eng eski yuklangan xabar id'si) bilan, keshning boshiga qo'shiladi.
 *  Qaytadi: yana eskiroq xabar bormi. */
export function useOlderMessages(orgId: string | null) {
  const qc = useQueryClient();
  return useCallback(async (conversationId: string, beforeId: number): Promise<boolean> => {
    const older = normalizeList((await api.get(`/chat/conversations/${conversationId}/messages`, { params: { limit: PAGE, before: beforeId } })).data);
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
      const m = normalizeMessage(e.data);
      qc.setQueryData<ChatMessage[]>(msgKey(orgId, m.conversationId), (old) => appendMessage(old, m));
      qc.invalidateQueries({ queryKey: convKey(orgId) });
      // WS'dagi so'rovnoma neytral ko'rinishda; muallif natijani (viktorinada to'g'ri javobni) doim ko'radi — o'zinikini olamiz
      if (m.kind === 'poll' && m.senderId === myId) void refreshPoll(qc, orgId, m.conversationId, m.id);
      if (m.attachments.length > 0) qc.invalidateQueries({ queryKey: ['chat', orgId, 'media', m.conversationId] });
      if (activeRef.current === m.conversationId && m.senderId !== myId && pageVisible()) {
        api.post(`/chat/conversations/${m.conversationId}/read`, { messageId: m.id }).catch(() => {});
      }
    } else if (e.type === 'message.edited') {
      const m = normalizeMessage(e.data);
      qc.setQueryData<ChatMessage[]>(msgKey(orgId, m.conversationId), (old) => applyEdited(old, m));
      qc.invalidateQueries({ queryKey: convKey(orgId) });
    } else if (e.type === 'message.deleted') {
      qc.setQueryData<ChatMessage[]>(msgKey(orgId, e.data.conversationId), (old) => markDeleted(old, e.data.id));
      qc.invalidateQueries({ queryKey: convKey(orgId) });
      qc.invalidateQueries({ queryKey: pinsKey(orgId, e.data.conversationId) });
      qc.invalidateQueries({ queryKey: ['chat', orgId, 'media', e.data.conversationId] });
    } else if (e.type === 'message.reactions') {
      const { messageId, conversationId, reactions } = e.data;
      qc.setQueryData<ChatMessage[]>(msgKey(orgId, conversationId), (old) => setReactions(old, messageId, Array.isArray(reactions) ? reactions : []));
    } else if (e.type === 'poll.updated') {
      const { messageId, conversationId } = e.data;
      // Faqat yuklangan suhbatdagi xabar uchun (aks holda suhbat ochilganda baribir yangisi keladi)
      if (qc.getQueryData<ChatMessage[]>(msgKey(orgId, conversationId))?.some((x) => x.id === messageId)) void refreshPoll(qc, orgId, conversationId, messageId);
    } else if (e.type === 'conversation.updated' || e.type === 'read') {
      qc.invalidateQueries({ queryKey: convKey(orgId) });
    } else if (e.type === 'conversation.deleted') {
      qc.removeQueries({ queryKey: msgKey(orgId, e.data.conversationId) });
      qc.removeQueries({ queryKey: pinsKey(orgId, e.data.conversationId) });
      qc.invalidateQueries({ queryKey: convKey(orgId) });
    } else if (e.type === 'pins.updated') {
      qc.invalidateQueries({ queryKey: pinsKey(orgId, e.data.conversationId) });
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

/** Qadalgan xabarlar (yangidan eskiga). */
export function usePins(orgId: string | null, conversationId: string | null) {
  return useQuery<ChatPin[]>({
    queryKey: pinsKey(orgId, conversationId),
    queryFn: async () => ((await api.get(`/chat/conversations/${conversationId}/pins`)).data as ChatPin[]).map((p) => ({ ...p, message: normalizeMessage(p.message) })),
    enabled: !!orgId && !!conversationId, staleTime: 30_000,
  });
}

/** Suhbatdagi rasmlar ("media") yoki fayllar ("files"), yangidan eskiga. */
export function useMedia(orgId: string | null, conversationId: string | null, type: 'media' | 'files', enabled = true) {
  return useQuery<ChatMediaItem[]>({
    queryKey: mediaKey(orgId, conversationId, type),
    queryFn: async () => ((await api.get(`/chat/conversations/${conversationId}/media`, { params: { type, limit: 100 } })).data as ChatMediaItem[])
      .map((x) => ({ ...x, attachment: normalizeAttachment(x.attachment) })),
    enabled: enabled && !!orgId && !!conversationId, staleTime: 30_000,
  });
}
