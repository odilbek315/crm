import { useCallback, useEffect, useRef, useState } from 'react';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { api } from '../../lib/api';

export interface ChatMember { userId: string; name: string; role: string; lastRead: number }
export interface ChatMessage { id: number; conversationId: string; senderId: string; body: string; replyTo: number | null; createdAt: string; editedAt: string | null; deleted: boolean }
export interface ChatConversation { id: string; kind: 'direct' | 'group'; title: string | null; lastMessageAt: string | null; unread: number; last: ChatMessage | null; members: ChatMember[] }

type ServerEvent =
  | { type: 'message.new' | 'message.edited'; data: ChatMessage }
  | { type: 'message.deleted'; data: { id: number; conversationId: string } }
  | { type: 'read'; data: { conversationId: string; userId: string; messageId: number } }
  | { type: 'typing'; data: { conversationId: string; userId: string } }
  | { type: 'conversation.updated'; data: { conversationId: string } }
  | { type: 'pong' };

const convKey = (orgId: string | null) => ['chat', orgId, 'conversations'];
const msgKey = (orgId: string | null, id: string | null) => ['chat', orgId, 'messages', id];

export function useConversations(orgId: string | null) {
  return useQuery<ChatConversation[]>({ queryKey: convKey(orgId), queryFn: async () => (await api.get('/chat/conversations')).data, enabled: !!orgId, staleTime: 15_000 });
}

export function useMessages(orgId: string | null, conversationId: string | null) {
  return useQuery<ChatMessage[]>({
    queryKey: msgKey(orgId, conversationId),
    queryFn: async () => (await api.get(`/chat/conversations/${conversationId}/messages`, { params: { limit: 50 } })).data,
    enabled: !!orgId && !!conversationId,
  });
}

/**
 * Real vaqt ulanishi: avtomatik qayta ulanish (eksponensial kutish), 25 s da ping.
 * Server Origin va cookie sessiyani tekshiradi; token JavaScript'ga ko'rinmaydi.
 */
export function useChatSocket(orgId: string | null, activeConversation: string | null, myId: string | null) {
  const qc = useQueryClient();
  const [connected, setConnected] = useState(false);
  const [typing, setTyping] = useState<Record<string, { userId: string; until: number }>>({});
  const wsRef = useRef<WebSocket | null>(null);
  const activeRef = useRef(activeConversation);
  activeRef.current = activeConversation;

  const handle = useCallback((e: ServerEvent) => {
    if (e.type === 'message.new') {
      const m = e.data;
      qc.setQueryData<ChatMessage[]>(msgKey(orgId, m.conversationId), (old) => (old && !old.some((x) => x.id === m.id) ? [...old, m] : old));
      qc.invalidateQueries({ queryKey: convKey(orgId) });
      if (activeRef.current === m.conversationId && m.senderId !== myId) {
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

  useEffect(() => {
    if (!orgId) return;
    let closed = false;
    let attempt = 0;
    let timer: ReturnType<typeof setTimeout> | undefined;
    let ping: ReturnType<typeof setInterval> | undefined;

    const connect = () => {
      const url = `${location.protocol === 'https:' ? 'wss' : 'ws'}://${location.host}/api/v1/chat/ws`;
      const ws = new WebSocket(url);
      wsRef.current = ws;
      ws.onopen = () => {
        attempt = 0; setConnected(true);
        ping = setInterval(() => ws.readyState === WebSocket.OPEN && ws.send('{"type":"ping"}'), 25_000);
        qc.invalidateQueries({ queryKey: ['chat', orgId] }); // uzilish vaqtida o'tkazib yuborilganlarni qayta yuklash
      };
      ws.onmessage = (ev) => { try { handle(JSON.parse(ev.data)); } catch { /* buzuq kadr e'tiborsiz */ } };
      ws.onclose = () => {
        setConnected(false); clearInterval(ping);
        if (!closed) { timer = setTimeout(connect, Math.min(30_000, 1000 * 2 ** attempt++)); }
      };
      ws.onerror = () => ws.close();
    };
    connect();
    return () => { closed = true; clearTimeout(timer); clearInterval(ping); wsRef.current?.close(); };
  }, [orgId, handle, qc]);

  // "Yozmoqda…" 3.5 s dan keyin o'chadi
  useEffect(() => {
    const t = setInterval(() => setTyping((cur) => {
      const now = Date.now(); const next = Object.fromEntries(Object.entries(cur).filter(([, v]) => v.until > now));
      return Object.keys(next).length === Object.keys(cur).length ? cur : next;
    }), 1000);
    return () => clearInterval(t);
  }, []);

  const sendTyping = useCallback((conversationId: string) => {
    const ws = wsRef.current;
    if (ws?.readyState === WebSocket.OPEN) ws.send(JSON.stringify({ type: 'typing', conversationId }));
  }, []);

  return { connected, typing, sendTyping };
}
