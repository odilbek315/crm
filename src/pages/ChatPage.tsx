import React, { useCallback, useEffect, useLayoutEffect, useMemo, useRef, useState } from 'react';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { Check, CheckCheck, ChevronLeft, Loader2, MessageSquarePlus, Pencil, Send, Trash2, Users, X, WifiOff } from 'lucide-react';
import { api, apiErrorMessage } from '../lib/api';
import { useAuth } from '../lib/core/auth/AuthContext';
import { useMembers } from '../frontend/hooks/useOrgAdmin';
import { useI18n } from '../lib/i18n';
import { ChatConversation, ChatMessage, PAGE, convKey, msgKey, pageVisible, useChatSocket, useConversations, useMessages, useOlderMessages } from '../frontend/hooks/useChat';
import { useConfirm, useDialog } from '../components/ui/dialog';
import { Avatar } from '../components/Avatar';
import { usePeople } from '../frontend/hooks/usePersonName';
import { useLocation, useNavigate } from 'react-router-dom';

/** Suhbat rasmi: shaxsiy suhbatda — suhbatdoshning profil rasmi, guruhda — nomining bosh harflari. */
function ConvAvatar({ c, myId, title, size = 40 }: { c: ChatConversation; myId: string | null; title: string; size?: number }) {
  const people = usePeople();
  const other = c.kind === 'direct' ? c.members.find((m) => m.userId !== myId)?.userId : undefined;
  return <Avatar userId={other ?? c.id} name={c.formerPeer ?? title} avatarV={other ? people(other)?.avatarV : null} size={size} />;
}

const timeOf = (iso: string) => new Date(iso).toLocaleTimeString(undefined, { hour: '2-digit', minute: '2-digit' });
const dayOf = (iso: string) => new Date(iso).toLocaleDateString(undefined, { day: '2-digit', month: '2-digit', year: 'numeric' });

function titleOf(c: ChatConversation, myId: string | null, tr: (k: string, p?: Record<string, string | number>) => string) {
  if (c.kind === 'group') return c.title ?? tr('ch.group');
  const peer = c.members.find((m) => m.userId !== myId)?.name;
  if (peer) return peer;
  if (!isFormerDirect(c, myId)) return tr('ch.chat');
  return c.formerPeer ? tr('ch.formerNamed', { name: c.formerPeer }) : tr('ch.former');
}

/** Shaxsiy suhbatning ikkinchi tomoni korxonadan chiqqan: suhbat faqat tarix (yozib bo'lmaydi; qaytsa yangi suhbat ochiladi). */
function isFormerDirect(c: ChatConversation, myId: string | null) {
  return c.kind === 'direct' && !c.members.some((m) => m.userId !== myId);
}

function NewChatDialog({ orgId, myId, onClose, onCreated }: { orgId: string; myId: string; onClose: () => void; onCreated: (id: string) => void }) {
  const { t: tr } = useI18n();
  const { data: members = [] } = useMembers(orgId);
  const [group, setGroup] = useState(false);
  const [title, setTitle] = useState('');
  const [picked, setPicked] = useState<string[]>([]);
  const create = useMutation({
    mutationFn: async (body: object) => (await api.post('/chat/conversations', body)).data as { id: string },
    onSuccess: (d) => { onCreated(d.id); onClose(); },
  });
  const others = members.filter((m) => m.userId !== myId && m.status === 'active');
  const dialogRef = useDialog(onClose);

  return (
    <div ref={dialogRef} tabIndex={-1} className="absolute inset-0 z-20 outline-none bg-black/60 backdrop-blur-sm flex items-center justify-center p-4" role="dialog" aria-modal="true" aria-label={tr('ch.newChat')}>
      <div className="w-full max-w-md rounded-2xl bg-surface-raised border border-white/10 p-4 space-y-3 shadow-2xl">
        <div className="flex items-center justify-between">
          <h3 className="text-white font-semibold">{group ? tr('ch.newGroup') : tr('ch.newChat')}</h3>
          <button onClick={onClose} aria-label={tr('ch.close')} className="text-white/60 hover:text-white"><X className="size-5" /></button>
        </div>
        {create.error && <p role="alert" className="text-sm text-red-300">{apiErrorMessage(create.error)}</p>}
        {group && <input className="w-full bg-black/40 border border-white/10 rounded-lg px-3 py-2 text-sm text-white outline-none focus:border-sky-500/50" placeholder={tr('ch.groupName')} maxLength={100} value={title} onChange={(e) => setTitle(e.target.value)} />}
        <ul className="max-h-72 overflow-y-auto divide-y divide-white/5">
          {others.length === 0 && <li className="py-3 text-sm text-white/50">{tr('ch.noOthers')}</li>}
          {others.map((m) => (
            <li key={m.userId}>
              <button className="w-full flex items-center gap-3 py-2 px-1 hover:bg-white/5 rounded-lg text-left"
                onClick={() => group ? setPicked((p) => p.includes(m.userId) ? p.filter((x) => x !== m.userId) : [...p, m.userId]) : create.mutate({ kind: 'direct', userId: m.userId })}>
                <Avatar userId={m.userId} name={m.name} avatarV={m.avatarV} size={36} />
                <span className="flex-1 min-w-0"><span className="block text-sm text-white truncate">{m.name}</span><span className="block text-xs text-white/50 truncate">{m.email}</span></span>
                {group && picked.includes(m.userId) && <Check className="size-4 text-sky-400" />}
              </button>
            </li>
          ))}
        </ul>
        <div className="flex justify-between items-center pt-1">
          <button className="text-sm text-sky-400 hover:text-sky-300" onClick={() => { setGroup(!group); setPicked([]); }}>{group ? tr('ch.toDirect') : tr('ch.createGroup')}</button>
          {group && <button disabled={!title.trim() || picked.length === 0 || create.isPending} className="px-4 py-1.5 rounded-lg bg-sky-500/80 text-white text-sm disabled:opacity-40"
            onClick={() => create.mutate({ kind: 'group', title: title.trim(), memberIds: picked })}>{tr('ch.create')}</button>}
        </div>
      </div>
    </div>
  );
}

function MessageBubble({ m, mine, senderName, showSender, read, onEdit, onDelete }: {
  m: ChatMessage; mine: boolean; senderName: string; showSender: boolean; read: boolean; onEdit: () => void; onDelete: () => void;
}) {
  const { t: tr } = useI18n();
  return (
    <div className={`group flex ${mine ? 'justify-end' : 'justify-start'}`}>
      <div className={`relative max-w-[78%] rounded-2xl px-3 py-1.5 text-sm shadow ${mine ? 'bg-sky-600/80 text-white rounded-br-md' : 'bg-white/10 text-white rounded-bl-md'}`}>
        {showSender && !mine && <p className={`text-xs font-semibold mb-0.5 ${'text-sky-300'}`}>{senderName}</p>}
        {m.deleted
          ? <p className="italic text-white/50">{tr('ch.deleted')}</p>
          : <p className="whitespace-pre-wrap break-words">{m.body}</p>}
        <p className={`text-[11px] mt-0.5 flex items-center gap-1 justify-end ${mine ? 'text-white/70' : 'text-white/40'}`}>
          {m.editedAt && !m.deleted && <span>{tr('ch.edited')}</span>}
          <span>{timeOf(m.createdAt)}</span>
          {mine && !m.deleted && (read ? <CheckCheck className="size-3.5 text-emerald-300" aria-label={tr('ch.read')} /> : <Check className="size-3.5" aria-label={tr('ch.sent')} />)}
        </p>
        {mine && !m.deleted && (
          <span className="absolute -left-14 top-1 flex gap-1 [@media(hover:hover)]:hidden [@media(hover:hover)]:group-hover:flex [@media(hover:hover)]:group-focus-within:flex">
            <button onClick={onEdit} aria-label={tr('ch.edit')} className="p-1 rounded bg-black/50 text-white/70 hover:text-white"><Pencil className="size-3.5" /></button>
            <button onClick={onDelete} aria-label={tr('ch.delete')} className="p-1 rounded bg-black/50 text-red-300 hover:text-red-200"><Trash2 className="size-3.5" /></button>
          </span>
        )}
      </div>
    </div>
  );
}

export function ChatPage() {
  const { t: tr } = useI18n();
  const { user, activeOrgId } = useAuth();
  const orgId = activeOrgId;
  const myId = user?.id ?? null;
  const qc = useQueryClient();
  const [activeId, setActiveId] = useState<string | null>(null);
  const [showNew, setShowNew] = useState(false);
  const [text, setText] = useState('');
  const [editing, setEditing] = useState<ChatMessage | null>(null);
  const [error, setError] = useState('');
  const endRef = useRef<HTMLDivElement>(null);
  const logRef = useRef<HTMLDivElement>(null);
  const confirm = useConfirm();
  const loadOlderFn = useOlderMessages(orgId);
  const [loadingOlder, setLoadingOlder] = useState(false);
  // Suhbat bo'yicha: shu id'dan eskiroq xabar yo'q (kesh qayta yuklansa, tugma yana chiqadi)
  const [noOlderAt, setNoOlderAt] = useState<Record<string, number>>({});
  const keepScroll = useRef<number | null>(null);

  const { data: conversations = [], isLoading } = useConversations(orgId);

  // Hamkasb kartochkasidagi "Chatda yozish": router holatida { dm: userId } keladi (URL'da emas — begona havola suhbat ochtira olmaydi).
  // Shaxsiy suhbat ochiladi (mavjud bo'lsa — o'sha), so'ng holat tozalanadi.
  const location = useLocation();
  const navigate = useNavigate();
  const dm = (location.state as { dm?: string } | null)?.dm ?? null;
  // Holat tozalangach effekt qayta ishlaydi — so'rov javobi shu sababli bekor bo'lmasligi kerak (UAT Z12):
  // natija faqat sahifa yopilgan yoki korxona almashgan bo'lsa tashlab yuboriladi.
  const mounted = useRef(true);
  useEffect(() => { mounted.current = true; return () => { mounted.current = false; }; }, []);
  const orgRef = useRef(orgId);
  useEffect(() => { orgRef.current = orgId; }, [orgId]);
  useEffect(() => {
    if (!dm || !orgId || dm === myId) return;
    navigate('/chat', { replace: true, state: null });
    const startedIn = orgId;
    api.post('/chat/conversations', { kind: 'direct', userId: dm })
      .then((r) => {
        if (!mounted.current || orgRef.current !== startedIn) return;
        setActiveId((r.data as { id: string }).id);
        qc.invalidateQueries({ queryKey: convKey(startedIn) });
      })
      .catch((e) => { if (mounted.current && orgRef.current === startedIn) setError(apiErrorMessage(e, tr('ch.sendFail'))); });
  }, [dm, orgId, myId, qc, navigate, tr]);
  const { data: messages = [] } = useMessages(orgId, activeId);
  const { connected, typing, sendTyping } = useChatSocket(orgId, activeId, myId);
  const active = conversations.find((c) => c.id === activeId) ?? null;
  const nameOf = (id: string) => active?.members.find((m) => m.userId === id)?.name ?? '';

  // Ochilganda oxirgi xabargacha o'qilgan deb belgilanadi — faqat sahifa ko'rinib turganda (boshqa tabda emas)
  const lastId = messages[messages.length - 1]?.id;
  const markRead = useCallback(() => {
    const last = messages[messages.length - 1];
    if (!activeId || !last || last.senderId === myId || !pageVisible()) return;
    api.post(`/chat/conversations/${activeId}/read`, { messageId: last.id }).then(() => qc.invalidateQueries({ queryKey: convKey(orgId) })).catch(() => {});
  }, [activeId, messages, myId, orgId, qc]);
  useEffect(() => { markRead(); }, [activeId, lastId]); // eslint-disable-line react-hooks/exhaustive-deps
  useEffect(() => {
    const on = () => { if (pageVisible()) markRead(); };
    document.addEventListener('visibilitychange', on);
    return () => document.removeEventListener('visibilitychange', on);
  }, [markRead]);

  // Yangi xabar kelganda pastga; eski xabarlar yuklanganda joriy joy saqlanadi
  useLayoutEffect(() => {
    const el = logRef.current;
    if (keepScroll.current !== null && el) { el.scrollTop = el.scrollHeight - keepScroll.current; keepScroll.current = null; return; }
    endRef.current?.scrollIntoView({ block: 'end' });
  }, [lastId, activeId, messages.length]);

  const oldestId = messages[0]?.id;
  const mayHaveOlder = !!activeId && messages.length >= PAGE && oldestId !== undefined && noOlderAt[activeId] !== oldestId;
  const loadOlder = async () => {
    if (!activeId || oldestId === undefined || loadingOlder) return;
    const conv = activeId;
    setLoadingOlder(true); setError('');
    keepScroll.current = logRef.current ? logRef.current.scrollHeight - logRef.current.scrollTop : null;
    try {
      const more = await loadOlderFn(conv, oldestId);
      if (!more) setNoOlderAt((s) => ({ ...s, [conv]: (qc.getQueryData<ChatMessage[]>(msgKey(orgId, conv)) ?? [])[0]?.id ?? oldestId }));
    } catch (e) { keepScroll.current = null; setError(apiErrorMessage(e)); }
    finally { setLoadingOlder(false); }
  };

  // Suhbat va tahrirlanayotgan xabar mutatsiya o'zgaruvchilari orqali: yuborish paytida boshqa suhbatga o'tilsa ham xabar to'g'ri suhbatga tushadi
  type SendVars = { conversationId: string; editing: ChatMessage | null; body: string };
  const send = useMutation({
    mutationFn: async ({ conversationId, editing: ed, body }: SendVars) => {
      if (ed) return (await api.patch(`/chat/messages/${ed.id}`, { body })).data as ChatMessage;
      return (await api.post(`/chat/conversations/${conversationId}/messages`, { body })).data as ChatMessage;
    },
    onSuccess: (m, v) => {
      qc.setQueryData<ChatMessage[]>(msgKey(orgId, v.conversationId), (old = []) => v.editing ? old.map((x) => x.id === m.id ? { ...x, body: m.body, editedAt: m.editedAt } : x) : old.some((x) => x.id === m.id) ? old : [...old, m]);
      if (activeIdRef.current === v.conversationId) { setText((cur) => (cur === v.body ? '' : cur)); setEditing(null); setError(''); }
      qc.invalidateQueries({ queryKey: convKey(orgId) });
    },
    onError: (e, v) => { if (activeIdRef.current === v.conversationId) setError(apiErrorMessage(e, tr('ch.sendFail'))); },
  });
  const activeIdRef = useRef(activeId);
  useEffect(() => { activeIdRef.current = activeId; }, [activeId]);
  const remove = useMutation({
    mutationFn: async ({ id }: { id: number; conversationId: string }) => api.delete(`/chat/messages/${id}`),
    onSuccess: (_r, v) => {
      qc.setQueryData<ChatMessage[]>(msgKey(orgId, v.conversationId), (old) => old?.map((x) => (x.id === v.id ? { ...x, body: '', deleted: true } : x)));
      qc.invalidateQueries({ queryKey: convKey(orgId) });
    },
    onError: (e) => setError(apiErrorMessage(e)),
  });
  const removeMessage = async (m: ChatMessage) => {
    if (await confirm({ message: tr('ch.deleteConfirm'), danger: true, confirmLabel: tr('ch.delete') })) remove.mutate({ id: m.id, conversationId: m.conversationId });
  };

  // Boshqa a'zolar o'qib bo'lgan eng katta xabar id'si ("o'qildi" belgisi uchun)
  const othersReadUpTo = useMemo(() => Math.max(0, ...(active?.members.filter((m) => m.userId !== myId).map((m) => m.lastRead) ?? [])), [active, myId]);
  const typingNow = activeId && typing[activeId] && typing[activeId].userId !== myId ? nameOf(typing[activeId].userId) : '';

  const submit = () => { if (text.trim() && activeId && !send.isPending) send.mutate({ conversationId: activeId, editing, body: text }); };

  return (
    <div className="relative h-[calc(100vh-9rem)] min-h-[480px] rounded-2xl border border-white/10 bg-black/70 backdrop-blur-xl overflow-hidden flex">
      {/* Suhbatlar ro'yxati */}
      <aside className={`${activeId ? 'hidden md:flex' : 'flex'} w-full md:w-80 shrink-0 flex-col border-r border-white/10`}>
        <div className="p-3 flex items-center justify-between border-b border-white/10">
          <h1 className="text-white font-semibold">{tr('nav.chat')}</h1>
          <div className="flex items-center gap-2">
            {!connected && <span title={tr('ch.connecting')} className="text-amber-300"><WifiOff className="size-4" /></span>}
            <button onClick={() => setShowNew(true)} aria-label={tr('ch.newChat')} className="p-1.5 rounded-lg text-sky-300 hover:bg-white/10"><MessageSquarePlus className="size-5" /></button>
          </div>
        </div>
        {/* Suhbat ochilmagan holatdagi xato (masalan, kartochkadan "Chatda yozish" muvaffaqiyatsiz) — telefonda ham ko'rinsin */}
        {error && !activeId && <p role="alert" className="md:hidden px-3 py-2 text-sm text-red-300 border-b border-white/10">{error}</p>}
        <ul className="flex-1 overflow-y-auto">
          {isLoading && <li className="p-4 text-sm text-white/50">{tr('c.loading')}</li>}
          {!isLoading && conversations.length === 0 && <li className="p-4 text-sm text-white/50">{tr('ch.noChats')}</li>}
          {conversations.map((c) => {
            const title = titleOf(c, myId, tr);
            return (
              <li key={c.id}>
                <button onClick={() => { setActiveId(c.id); setEditing(null); setText(''); }} className={`w-full flex items-center gap-3 px-3 py-2.5 text-left hover:bg-white/5 ${c.id === activeId ? 'bg-white/10' : ''}`}>
                  <ConvAvatar c={c} myId={myId} title={title} />
                  <span className="flex-1 min-w-0">
                    <span className="flex items-center justify-between gap-2">
                      <span className="text-sm font-medium text-white truncate flex items-center gap-1">{c.kind === 'group' && <Users className="size-3.5 text-white/50 shrink-0" />}{title}</span>
                      {c.last && <span className="text-[11px] text-white/40 shrink-0">{timeOf(c.last.createdAt)}</span>}
                    </span>
                    <span className="flex items-center justify-between gap-2">
                      <span className="text-xs text-white/50 truncate">{c.last ? (c.last.deleted ? tr('ch.deleted') : `${c.last.senderId === myId ? tr('ch.you') : ''}${c.last.body}`) : tr('ch.noMessages')}</span>
                      {c.unread > 0 && <span className="min-w-5 h-5 px-1.5 rounded-full bg-sky-500 text-white text-[11px] flex items-center justify-center">{c.unread > 99 ? '99+' : c.unread}</span>}
                    </span>
                  </span>
                </button>
              </li>
            );
          })}
        </ul>
      </aside>

      {/* Suhbat */}
      <section className={`${activeId ? 'flex' : 'hidden md:flex'} flex-1 flex-col min-w-0`}>
        {!active ? (
          <div className="flex-1 flex flex-col gap-2 items-center justify-center text-white/40 text-sm p-4 text-center">
            {error && <p role="alert" className="text-sm text-red-300">{error}</p>}
            {tr('ch.pick')}
          </div>
        ) : (
          <>
            <header className="px-4 py-2.5 border-b border-white/10 flex items-center gap-3">
              <button className="md:hidden text-white/70 p-1 -ml-1" onClick={() => setActiveId(null)} aria-label={tr('ch.back')}><ChevronLeft className="size-5" /></button>
              <ConvAvatar c={active} myId={myId} title={titleOf(active, myId, tr)} size={36} />
              <div className="min-w-0">
                <p className="text-white font-medium truncate">{titleOf(active, myId, tr)}</p>
                <p className="text-xs text-white/50 h-4">{typingNow ? tr('ch.typing', { name: typingNow }) : active.kind === 'group' ? tr('ch.membersCount', { n: active.members.length }) : connected ? tr('ch.online') : tr('ch.connecting')}</p>
              </div>
            </header>
            <div ref={logRef} className="flex-1 overflow-y-auto px-4 py-3 space-y-1.5" role="log" aria-live="polite" aria-label={tr('ch.messages')}>
              {mayHaveOlder && (
                <div className="text-center py-1">
                  <button type="button" onClick={loadOlder} disabled={loadingOlder} data-testid="chat-load-older"
                    className="inline-flex items-center gap-2 text-xs text-sky-300 hover:text-sky-200 bg-white/5 rounded-full px-3 py-1 disabled:opacity-50">
                    {loadingOlder && <Loader2 className="size-3.5 animate-spin" />}{tr('ch.loadOlder')}
                  </button>
                </div>
              )}
              {messages.map((m, i) => {
                const prev = messages[i - 1];
                return (
                  <React.Fragment key={m.id}>
                    {(!prev || dayOf(prev.createdAt) !== dayOf(m.createdAt)) && <div className="text-center my-2"><span className="text-xs text-white/50 bg-white/5 rounded-full px-3 py-0.5">{dayOf(m.createdAt)}</span></div>}
                    <MessageBubble m={m} mine={m.senderId === myId} senderName={nameOf(m.senderId)} showSender={active.kind === 'group' && prev?.senderId !== m.senderId}
                      read={m.id <= othersReadUpTo} onEdit={() => { setEditing(m); setText(m.body); }} onDelete={() => removeMessage(m)} />
                  </React.Fragment>
                );
              })}
              <div ref={endRef} />
            </div>
            {isFormerDirect(active, myId) ? (
              <footer className="p-3 border-t border-white/10 text-xs text-white/50 text-center" data-testid="chat-former">{tr('ch.formerNote')}</footer>
            ) : (
            <footer className="p-3 border-t border-white/10 space-y-1">
              {error && <p role="alert" className="text-xs text-red-300">{error}</p>}
              {editing && <div className="flex items-center justify-between text-xs text-sky-300"><span>{tr('ch.editing')}</span><button onClick={() => { setEditing(null); setText(''); }} aria-label={tr('ch.cancel')}><X className="size-4" /></button></div>}
              <div className="flex items-end gap-2">
                <textarea value={text} rows={1} maxLength={4000} placeholder={tr('ch.placeholder')} aria-label={tr('ch.message')}
                  onChange={(e) => { setText(e.target.value); if (activeId && e.target.value) sendTyping(activeId); }}
                  onKeyDown={(e) => { if (e.key === 'Enter' && !e.shiftKey) { e.preventDefault(); submit(); } }}
                  className="flex-1 resize-none max-h-32 bg-white/5 border border-white/10 rounded-2xl px-4 py-2 text-sm text-white placeholder:text-white/30 outline-none focus:border-sky-500/50" />
                <button onClick={submit} disabled={!text.trim() || send.isPending} aria-label={tr('ch.send')} className="p-2.5 rounded-full bg-sky-500 text-white disabled:opacity-40 hover:bg-sky-400 transition-colors"><Send className="size-4" /></button>
              </div>
            </footer>
            )}
          </>
        )}
      </section>

      {showNew && orgId && myId && <NewChatDialog orgId={orgId} myId={myId} onClose={() => setShowNew(false)} onCreated={(id) => { setActiveId(id); qc.invalidateQueries({ queryKey: ['chat', orgId, 'conversations'] }); }} />}
    </div>
  );
}
