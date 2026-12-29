import { useEffect, useRef, useState } from 'react';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { Archive, BellOff, Check, MessageSquarePlus, Users, X, WifiOff } from 'lucide-react';
import { api, apiErrorMessage } from '../lib/api';
import { useAuth } from '../lib/core/auth/AuthContext';
import { useMembers } from '../frontend/hooks/useOrgAdmin';
import { useI18n } from '../lib/i18n';
import { convKey, groupPhotoUrl, isArchived, isMuted, useChatSocket, useConversations } from '../frontend/hooks/useChat';
import { Modal, useDialog } from '../components/ui/dialog';
import { Avatar } from '../components/Avatar';
import { ConvAvatar, titleOf } from '../components/chat/conversation';
import { usePeople } from '../frontend/hooks/usePersonName';
import { isInviteToken, takePendingJoin } from '../components/chat/pendingJoin';
import { ConversationView } from '../components/chat/ConversationView';
import { messageSnippet } from '../components/chat/format';
import { useLocation, useNavigate } from 'react-router-dom';

const timeOf = (iso: string) => new Date(iso).toLocaleTimeString(undefined, { hour: '2-digit', minute: '2-digit' });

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

interface InvitePreview { id: string; title: string; members: number; isMember: boolean; photoV: number | null }

/** Taklif havolasi orqali kirish: avval guruh nomi ko'rsatiladi, qo'shilish faqat "Qo'shilish" tugmasi bilan (havola bosilishining o'zi qo'shmaydi). */
function JoinDialog({ token, onClose, onJoined }: { token: string; onClose: () => void; onJoined: (id: string) => void }) {
  const { t: tr } = useI18n();
  const [pv, setPv] = useState<InvitePreview | null>(null);
  const [err, setErr] = useState('');
  useEffect(() => {
    let alive = true;
    api.get(`/chat/invites/${encodeURIComponent(token)}`)
      .then((r) => { if (alive) setPv(r.data as InvitePreview); })
      .catch(() => { if (alive) setErr(tr('ch.join.invalid')); });
    return () => { alive = false; };
  }, [token, tr]);
  const join = useMutation({
    mutationFn: async () => (await api.post(`/chat/invites/${encodeURIComponent(token)}/join`)).data as { conversationId: string },
    onSuccess: (d) => onJoined(d.conversationId),
    onError: (e) => setErr(apiErrorMessage(e, tr('ch.join.invalid'))),
  });
  return (
    <Modal title={tr('ch.join.title')} onClose={onClose}>
      <div className="p-5 space-y-4" data-testid="chat-join">
        {err && <p role="alert" className="text-sm text-red-300">{err}</p>}
        {!pv && !err && <p className="text-sm text-white/50">{tr('c.loading')}</p>}
        {pv && (
          <div className="flex items-center gap-3">
            <Avatar userId={pv.id} name={pv.title} size={56} src={groupPhotoUrl({ id: pv.id, photoV: pv.photoV })} />
            <div className="min-w-0">
              <p className="text-white font-semibold break-words">{pv.title}</p>
              <p className="text-xs text-white/50">{tr('ch.membersCount', { n: pv.members })}</p>
            </div>
          </div>
        )}
        {pv && <p className="text-sm text-white/70">{pv.isMember ? tr('ch.join.already') : tr('ch.join.ask')}</p>}
        <div className="flex justify-end gap-2">
          <button type="button" className="px-4 min-h-9 rounded-lg bg-white/5 hover:bg-white/10 text-white text-sm" onClick={onClose}>{tr('ch.cancel')}</button>
          {pv && (
            <button type="button" className="px-4 min-h-9 rounded-lg bg-sky-500/80 hover:bg-sky-500 text-white text-sm disabled:opacity-40" disabled={join.isPending}
              onClick={() => (pv.isMember ? onJoined(pv.id) : join.mutate())} data-testid="chat-join-confirm">
              {pv.isMember ? tr('ch.join.open') : tr('ch.join.confirm')}
            </button>
          )}
        </div>
      </div>
    </Modal>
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
  const [error, setError] = useState('');

  const { data: conversations = [], isLoading } = useConversations(orgId);
  const people = usePeople();
  const nameIn = (c: (typeof conversations)[number]) => (id: string) => c.members.find((m) => m.userId === id)?.name ?? people(id)?.name ?? tr('ch.someone');

  // Ochiq suhbat ro'yxatdan yo'qolsa (guruh o'chirildi, meni chiqarishdi) — yopiladi. Yangi yaratilgan (hali ro'yxatda yo'q) suhbatga tegilmaydi.
  const seen = useRef<Set<string>>(new Set());
  useEffect(() => {
    const ids = new Set(conversations.map((c) => c.id));
    if (activeId && seen.current.has(activeId) && !ids.has(activeId)) setActiveId(null);
    seen.current = ids;
  }, [conversations, activeId]);

  // Hamkasb kartochkasidagi "Chatda yozish": router holatida { dm: userId } keladi (URL'da emas — begona havola suhbat ochtira olmaydi).
  // Shaxsiy suhbat ochiladi (mavjud bo'lsa — o'sha), so'ng holat tozalanadi.
  const location = useLocation();
  const navigate = useNavigate();
  const dm = (location.state as { dm?: string } | null)?.dm ?? null;
  // Taklif havolasi: /chat?join=TOKEN (yoki kirishdan oldin saqlangan). URL darhol tozalanadi — token tarixda/ekranda qolmasin
  const [joinToken, setJoinToken] = useState<string | null>(null);
  useEffect(() => {
    const q = new URLSearchParams(location.search).get('join');
    const token = q ?? takePendingJoin();
    if (q !== null) navigate('/chat', { replace: true, state: null });
    if (token && isInviteToken(token)) setJoinToken(token);
  }, [location.search, navigate]);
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
  const { connected, typing, sendTyping } = useChatSocket(orgId, activeId, myId);
  const active = conversations.find((c) => c.id === activeId) ?? null;
  const typingNow = active && typing[active.id] && typing[active.id].userId !== myId
    ? active.members.find((m) => m.userId === typing[active.id].userId)?.name ?? '' : '';

  return (
    <div className="relative h-[calc(100vh-9rem)] min-h-[480px] rounded-2xl border border-white/10 bg-black/70 backdrop-blur-xl overflow-hidden flex">
      {/* Suhbatlar ro'yxati */}
      <aside className={`${activeId ? 'hidden md:flex' : 'flex'} w-full md:w-80 shrink-0 flex-col border-r border-white/10`}>
        <div className="p-3 flex items-center justify-between border-b border-white/10">
          <h1 className="text-white font-semibold">{tr('nav.chat')}</h1>
          <div className="flex items-center gap-2">
            {!connected && <span title={tr('ch.connecting')} className="text-amber-300"><WifiOff className="size-4" /></span>}
            <button onClick={() => setShowNew(true)} aria-label={tr('ch.newChat')} className="size-10 inline-flex items-center justify-center rounded-lg text-sky-300 hover:bg-white/10"><MessageSquarePlus className="size-5" /></button>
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
                <button onClick={() => setActiveId(c.id)} className={`w-full flex items-center gap-3 px-3 py-2.5 text-left hover:bg-white/5 ${c.id === activeId ? 'bg-white/10' : ''}`}>
                  <ConvAvatar c={c} myId={myId} title={title} />
                  <span className="flex-1 min-w-0">
                    <span className="flex items-center justify-between gap-2">
                      <span className="text-sm font-medium text-white truncate flex items-center gap-1">{c.kind === 'group' && <Users className="size-3.5 text-white/50 shrink-0" />}<span className="truncate">{title}</span>
                        {isMuted(c) && <BellOff className="size-3 text-white/40 shrink-0" aria-label={tr('ch.muted')} />}
                        {isArchived(c) && <Archive className="size-3 text-amber-300/80 shrink-0" aria-label={tr('ch.archived')} />}
                      </span>
                      {c.last && <span className="text-[11px] text-white/40 shrink-0">{timeOf(c.last.createdAt)}</span>}
                    </span>
                    <span className="flex items-center justify-between gap-2">
                      <span className="text-xs text-white/50 truncate" data-testid="chat-conv-preview">{c.last ? `${c.last.senderId === myId && !c.last.deleted && c.last.kind !== 'system' ? tr('ch.you') : ''}${messageSnippet(c.last, tr, { myId, nameOf: nameIn(c) })}` : tr('ch.noMessages')}</span>
                      {c.unread > 0 && <span data-testid="chat-unread" className={`min-w-5 h-5 px-1.5 rounded-full text-white text-[11px] flex items-center justify-center ${isMuted(c) ? 'bg-white/25' : 'bg-sky-500'}`}>{c.unread > 99 ? '99+' : c.unread}</span>}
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
          <ConversationView key={`${orgId}:${active.id}`} orgId={orgId} myId={myId} conversation={active} connected={connected}
            typingName={typingNow} sendTyping={sendTyping} onBack={() => setActiveId(null)}
            onGone={() => { setActiveId(null); qc.invalidateQueries({ queryKey: convKey(orgId) }); }} />
        )}
      </section>

      {joinToken && orgId && (
        <JoinDialog token={joinToken} onClose={() => setJoinToken(null)}
          onJoined={(id) => { setJoinToken(null); setActiveId(id); qc.invalidateQueries({ queryKey: convKey(orgId) }); }} />
      )}
      {showNew && orgId && myId && <NewChatDialog orgId={orgId} myId={myId} onClose={() => setShowNew(false)} onCreated={(id) => { setActiveId(id); qc.invalidateQueries({ queryKey: ['chat', orgId, 'conversations'] }); }} />}
    </div>
  );
}
