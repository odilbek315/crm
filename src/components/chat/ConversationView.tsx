import React, { useCallback, useEffect, useLayoutEffect, useMemo, useRef, useState } from 'react';
import { createPortal } from 'react-dom';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { Archive, BellOff, ChevronLeft, Info, Loader2, Upload } from 'lucide-react';
import { api, apiErrorMessage } from '../../lib/api';
import { useI18n } from '../../lib/i18n';
import { useConfirm, useToast } from '../ui/dialog';
import { usePeople } from '../../frontend/hooks/usePersonName';
import { type ChatAttachment, type ChatConversation, type ChatMessage, PAGE, canOf, convKey, isArchived, isMuted, msgKey, pageVisible, useMessages, useOlderMessages, usePins } from '../../frontend/hooks/useChat';
import { addOwnMessage, applyEdited, hasReacted, markDeleted, normalizeMessage } from '../../frontend/hooks/chatCache';
import { ConvAvatar, isFormerDirect, titleOf, useNameCtx } from './conversation';
import { GroupInfoModal, PinnedBar } from './GroupInfoModal';
import { SystemNotice } from './SystemNotice';
import { usePinAction, useGroupActions } from './useGroupActions';
import { Composer } from './Composer';
import { EmojiPopover } from './EmojiPopover';
import { Lightbox } from './Lightbox';
import { type BubbleHandlers, MessageBubble } from './MessageBubble';
import { PollCreateModal } from './PollCreateModal';
import { useAttachmentUploads } from './useAttachmentUploads';
import { useReactionToggle } from './useChatActions';
import { trayReadyIds } from './uploadTray';

const dayOf = (iso: string) => new Date(iso).toLocaleDateString(undefined, { day: '2-digit', month: '2-digit', year: 'numeric' });
/** Javob berilgan xabarni topish uchun ko'pi bilan shuncha eski sahifa yuklanadi. */
const JUMP_PAGES = 10;

/**
 * Ochiq suhbat (sarlavha, xabarlar, yozish maydoni). Suhbat almashganda qayta o'rnatiladi (`key`), shuning uchun
 * qoralama, yuklanayotgan fayllar, javob/tahrir holati shu suhbatga tegishli; yopilganda yuborilmagan fayllar o'chiriladi.
 */
export function ConversationView({ orgId, myId, conversation: active, connected, typingName, sendTyping, onBack, onGone }: {
  orgId: string | null; myId: string | null; conversation: ChatConversation; connected: boolean; typingName: string;
  sendTyping: (conversationId: string) => void; onBack: () => void;
  /** Guruhdan chiqildi yoki u o'chirildi — suhbat yopiladi */
  onGone: () => void;
}) {
  const { t: tr } = useI18n();
  const qc = useQueryClient();
  const toast = useToast();
  const confirm = useConfirm();
  const people = usePeople();
  const conversationId = active.id;
  const key = useMemo(() => msgKey(orgId, conversationId), [orgId, conversationId]);
  const { data: messages = [] } = useMessages(orgId, conversationId);
  const loadOlderFn = useOlderMessages(orgId);
  const uploads = useAttachmentUploads(conversationId);
  const react = useReactionToggle(orgId, myId);

  const [text, setText] = useState('');
  const [editing, setEditing] = useState<ChatMessage | null>(null);
  const [replyTo, setReplyTo] = useState<ChatMessage | null>(null);
  const [error, setError] = useState('');
  const [loadingOlder, setLoadingOlder] = useState(false);
  const [noOlderAt, setNoOlderAt] = useState<number | null>(null);
  const [highlight, setHighlight] = useState<number | null>(null);
  const [jumpTick, setJumpTick] = useState(0);
  const [lightbox, setLightbox] = useState<{ images: ChatAttachment[]; index: number } | null>(null);
  const [pollOpen, setPollOpen] = useState(false);
  const [pickFor, setPickFor] = useState<ChatMessage | null>(null);
  const [info, setInfo] = useState<null | 'info' | 'pins'>(null);
  const [dragging, setDragging] = useState(false);
  const dragDepth = useRef(0);
  const endRef = useRef<HTMLDivElement>(null);
  const logRef = useRef<HTMLDivElement>(null);
  const inputRef = useRef<HTMLTextAreaElement>(null);
  const keepScroll = useRef<number | null>(null);
  const pendingJump = useRef<number | null>(null);
  const mounted = useRef(true);
  useEffect(() => { mounted.current = true; return () => { mounted.current = false; }; }, []);

  const archived = isArchived(active);
  const readOnly = isFormerDirect(active, myId) || archived;
  const can = canOf(active);
  const { data: pins = [] } = usePins(orgId, conversationId);
  const pinnedIds = useMemo(() => new Set(pins.map((p) => p.message.id)), [pins]);
  const pinAct = usePinAction(orgId, conversationId);
  const groupAct = useGroupActions(orgId, conversationId);
  const nameCtx = useNameCtx(active, myId, tr);
  const members = active.members;
  const nameOf = useCallback((id: string) => members.find((m) => m.userId === id)?.name ?? people(id)?.name ?? tr('ch.someone'), [members, people, tr]);
  const byId = useMemo(() => new Map(messages.map((m) => [m.id, m])), [messages]);

  // Ochilganda oxirgi xabargacha o'qilgan deb belgilanadi — faqat sahifa ko'rinib turganda (boshqa tabda emas)
  const lastId = messages[messages.length - 1]?.id;
  const markRead = useCallback(() => {
    const last = messages[messages.length - 1];
    // Oxirgisi o'z xabarim bo'lsa ham, undan oldin o'qilmaganlar qolgan bo'lsa belgilanadi (UAT: soni o'chmay qolgan edi)
    if (!last || !pageVisible() || (last.senderId === myId && !(active.unread > 0))) return;
    api.post(`/chat/conversations/${conversationId}/read`, { messageId: last.id }).then(() => qc.invalidateQueries({ queryKey: convKey(orgId) })).catch(() => {});
  }, [conversationId, messages, myId, orgId, qc, active.unread]);
  useEffect(() => { markRead(); }, [lastId]); // eslint-disable-line react-hooks/exhaustive-deps
  useEffect(() => {
    const on = () => { if (pageVisible()) markRead(); };
    document.addEventListener('visibilitychange', on);
    return () => document.removeEventListener('visibilitychange', on);
  }, [markRead]);

  // Yangi xabar kelganda pastga; eski xabarlar yuklanganda joriy joy saqlanadi; javobdagi iqtibosdan o'tishda — o'sha xabarga
  useLayoutEffect(() => {
    const el = logRef.current;
    if (keepScroll.current !== null && el) { el.scrollTop = el.scrollHeight - keepScroll.current; keepScroll.current = null; return; }
    if (pendingJump.current !== null) return;
    endRef.current?.scrollIntoView({ block: 'end' });
  }, [lastId, messages.length]);
  useEffect(() => {
    const id = pendingJump.current;
    if (id === null) return;
    const el = document.getElementById(`msg-${id}`);
    if (!el) return;
    pendingJump.current = null;
    el.scrollIntoView({ block: 'center', behavior: window.matchMedia('(prefers-reduced-motion: reduce)').matches ? 'auto' : 'smooth' });
  }, [jumpTick, messages]);
  useEffect(() => {
    if (highlight === null) return;
    const h = setTimeout(() => setHighlight(null), 1800);
    return () => clearTimeout(h);
  }, [highlight]);

  const oldestId = messages[0]?.id;
  const mayHaveOlder = messages.length >= PAGE && oldestId !== undefined && noOlderAt !== oldestId;
  const loadOlderOnce = async (): Promise<boolean> => {
    const list = qc.getQueryData<ChatMessage[]>(key) ?? [];
    const oldest = list[0]?.id;
    if (oldest === undefined) return false;
    keepScroll.current = logRef.current ? logRef.current.scrollHeight - logRef.current.scrollTop : null;
    try {
      const more = await loadOlderFn(conversationId, oldest);
      if (!more && mounted.current) setNoOlderAt((qc.getQueryData<ChatMessage[]>(key) ?? [])[0]?.id ?? oldest);
      return more;
    } catch (e) { keepScroll.current = null; throw e; }
  };
  const loadOlder = async () => {
    if (loadingOlder) return;
    setLoadingOlder(true); setError('');
    try { await loadOlderOnce(); } catch (e) { setError(apiErrorMessage(e)); } finally { if (mounted.current) setLoadingOlder(false); }
  };

  /** Iqtibosdan asl xabarga: yuklanmagan bo'lsa eski sahifalar (≤10) yuklanadi, topilmasa — xabarnoma. */
  const jumpTo = async (id: number) => {
    const has = () => (qc.getQueryData<ChatMessage[]>(key) ?? []).some((m) => m.id === id);
    if (!has()) {
      setLoadingOlder(true);
      try {
        for (let i = 0; i < JUMP_PAGES && mounted.current && !has(); i++) {
          const oldest = (qc.getQueryData<ChatMessage[]>(key) ?? [])[0]?.id;
          if (oldest === undefined || id > oldest) break; // yuklangan oraliqda bo'lishi kerak edi — yo'q
          if (!(await loadOlderOnce())) break;
        }
      } catch (e) { toast.error(apiErrorMessage(e)); return; }
      finally { if (mounted.current) setLoadingOlder(false); }
    }
    if (!mounted.current) return;
    if (!has()) { toast.info(tr('ch.reply.notFound')); return; }
    pendingJump.current = id;
    setHighlight(id);
    setJumpTick((n) => n + 1);
  };

  type SendVars = { editing: ChatMessage | null; body: string; replyTo: number | null; attachmentIds: string[]; keys: string[] };
  const send = useMutation({
    mutationFn: async ({ editing: ed, body, replyTo: rt, attachmentIds }: SendVars) => {
      if (ed) return normalizeMessage((await api.patch(`/chat/messages/${ed.id}`, { body })).data);
      const payload: Record<string, unknown> = { body };
      if (rt !== null) payload.replyTo = rt;
      if (attachmentIds.length) payload.attachmentIds = attachmentIds;
      return normalizeMessage((await api.post(`/chat/conversations/${conversationId}/messages`, payload)).data);
    },
    onSuccess: (m, v) => {
      qc.setQueryData<ChatMessage[]>(key, (old) => (v.editing ? applyEdited(old, m) : addOwnMessage(old, m)));
      qc.invalidateQueries({ queryKey: convKey(orgId) });
      if (!mounted.current) return;
      setText((cur) => (cur === v.body ? '' : cur));
      if (v.editing) setEditing(null);
      else { setReplyTo((r) => (r?.id === v.replyTo ? null : r)); uploads.consume(v.keys); }
      setError('');
    },
    onError: (e) => { if (mounted.current) setError(apiErrorMessage(e, tr('ch.sendFail'))); },
  });

  const submit = () => {
    if (send.isPending) return;
    if (editing) {
      if (!text.trim() && editing.attachments.length === 0) return;
      send.mutate({ editing, body: text, replyTo: null, attachmentIds: [], keys: [] });
      return;
    }
    const ids = trayReadyIds(uploads.items);
    if (!text.trim() && ids.length === 0) return;
    uploads.commit(ids);
    send.mutate({ editing: null, body: text, replyTo: replyTo?.id ?? null, attachmentIds: ids, keys: uploads.items.filter((i) => i.status === 'done' || i.status === 'error').map((i) => i.key) });
  };

  const remove = useMutation({
    mutationFn: async (id: number) => api.delete(`/chat/messages/${id}`),
    onSuccess: (_r, id) => {
      qc.setQueryData<ChatMessage[]>(key, (old) => markDeleted(old, id));
      qc.invalidateQueries({ queryKey: convKey(orgId) });
    },
    onError: (e) => toast.error(apiErrorMessage(e)),
  });

  // Bubble'lar memo: ishlovchilar bitta barqaror obyekt orqali (ichida doim oxirgi holat)
  const latest = useRef({ editing, setEditing, setReplyTo, setText, remove, react, confirm, tr, toast, pinAct });
  latest.current = { editing, setEditing, setReplyTo, setText, remove, react, confirm, tr, toast, pinAct };
  const focusInput = () => requestAnimationFrame(() => inputRef.current?.focus());
  const handlers = useMemo<BubbleHandlers>(() => ({
    onReply: (m) => { const l = latest.current; if (l.editing) { l.setEditing(null); l.setText(''); } l.setReplyTo(m); focusInput(); },
    onEdit: (m) => { const l = latest.current; l.setReplyTo(null); l.setEditing(m); l.setText(m.body); focusInput(); },
    onDelete: async (m) => {
      const l = latest.current;
      if (await l.confirm({ message: l.tr('ch.deleteConfirm'), danger: true, confirmLabel: l.tr('ch.delete') })) {
        l.remove.mutate(m.id);
        l.setReplyTo((r) => (r?.id === m.id ? null : r));
        if (l.editing?.id === m.id) { l.setEditing(null); l.setText(''); }
      }
    },
    onJump: (id) => { void jumpRef.current(id); },
    onOpenImages: (images, index) => setLightbox({ images, index }),
    onReact: (m, emoji, active) => latest.current.react.mutate({ message: m, emoji, active }),
    onPickEmoji: (m) => setPickFor(m),
    onCopy: (m) => {
      const l = latest.current;
      navigator.clipboard?.writeText(m.body).then(() => l.toast.success(l.tr('ch.copied')), () => l.toast.error(l.tr('ch.copyFail')));
    },
    onPin: (m, pinned) => {
      const l = latest.current;
      l.pinAct.mutate({ id: m.id, pinned }, {
        onSuccess: () => l.toast.success(pinned ? l.tr('ch.pinnedToast') : l.tr('ch.unpinnedToast')),
        onError: (e) => l.toast.error(apiErrorMessage(e)),
      });
    },
  }), []);
  const jumpRef = useRef(jumpTo);
  jumpRef.current = jumpTo;

  const othersReadUpTo = useMemo(() => Math.max(0, ...members.filter((m) => m.userId !== myId).map((m) => m.lastRead)), [members, myId]);
  const title = titleOf(active, myId, tr);

  // Fayllarni suhbat ustiga tashlash
  const acceptsDrop = !readOnly && !editing;
  const hasFiles = (e: React.DragEvent) => Array.from(e.dataTransfer?.types ?? []).includes('Files');
  const dropHandlers = {
    onDragEnter: (e: React.DragEvent) => { if (!hasFiles(e)) return; e.preventDefault(); dragDepth.current++; setDragging(true); },
    onDragOver: (e: React.DragEvent) => { if (!hasFiles(e)) return; e.preventDefault(); e.dataTransfer.dropEffect = acceptsDrop ? 'copy' : 'none'; },
    onDragLeave: (e: React.DragEvent) => { if (!hasFiles(e)) return; dragDepth.current = Math.max(0, dragDepth.current - 1); if (dragDepth.current === 0) setDragging(false); },
    onDrop: (e: React.DragEvent) => {
      if (!hasFiles(e)) return;
      e.preventDefault(); dragDepth.current = 0; setDragging(false);
      if (readOnly) return;
      if (editing) { toast.info(tr('ch.att.noEdit')); return; }
      const over = uploads.addFiles(Array.from(e.dataTransfer.files));
      if (over > 0) toast.info(tr('ch.att.limit', { n: over }));
    },
  };

  return (
    <div className="relative flex-1 flex flex-col min-h-0 min-w-0" {...dropHandlers} data-testid="chat-conversation">
      <header className="px-4 py-2.5 border-b border-white/10 flex items-center gap-3">
        <button className="md:hidden text-white/70 size-10 -ml-2 inline-flex items-center justify-center" onClick={onBack} aria-label={tr('ch.back')}><ChevronLeft className="size-5" /></button>
        <button type="button" onClick={() => setInfo('info')} className="flex items-center gap-3 min-w-0 flex-1 text-left rounded-lg -my-1 py-1 hover:bg-white/5"
          aria-label={tr('ch.gi.open', { name: title })} data-testid="chat-header-info">
          <ConvAvatar c={active} myId={myId} title={title} size={36} />
          <span className="min-w-0">
            <span className="flex items-center gap-1.5 text-white font-medium">
              <span className="truncate">{title}</span>
              {isMuted(active) && <BellOff className="size-3.5 text-white/40 shrink-0" aria-label={tr('ch.muted')} />}
              {archived && <Archive className="size-3.5 text-amber-300 shrink-0" aria-label={tr('ch.archived')} />}
            </span>
            <span className="block text-xs text-white/50 h-4">{typingName ? tr('ch.typing', { name: typingName }) : active.kind === 'group' ? tr('ch.membersCount', { n: active.members.length }) : connected ? tr('ch.online') : tr('ch.connecting')}</span>
          </span>
        </button>
        <button type="button" onClick={() => setInfo('info')} aria-label={tr('ch.gi.open', { name: title })} className="size-10 shrink-0 inline-flex items-center justify-center rounded-lg text-white/60 hover:bg-white/10 hover:text-white">
          <Info className="size-5" />
        </button>
      </header>
      <PinnedBar orgId={orgId} myId={myId} c={active} onJump={(id) => { void jumpRef.current(id); }} onOpenList={() => setInfo('pins')} />
      <div ref={logRef} className="flex-1 overflow-y-auto overflow-x-hidden px-4 py-3 space-y-1.5" role="log" aria-live="polite" aria-label={tr('ch.messages')}>
        {mayHaveOlder && (
          <div className="text-center py-1">
            <button type="button" onClick={loadOlder} disabled={loadingOlder} data-testid="chat-load-older"
              className="inline-flex items-center gap-2 text-xs text-sky-300 hover:text-sky-200 bg-white/5 rounded-full px-3 py-1 min-h-8 disabled:opacity-50">
              {loadingOlder && <Loader2 className="size-3.5 animate-spin" />}{tr('ch.loadOlder')}
            </button>
          </div>
        )}
        {messages.map((m, i) => {
          const prev = messages[i - 1];
          const newDay = !prev || dayOf(prev.createdAt) !== dayOf(m.createdAt);
          return (
            <React.Fragment key={m.id}>
              {newDay && <div className="text-center my-2"><span className="text-xs text-white/50 bg-white/5 rounded-full px-3 py-0.5">{dayOf(m.createdAt)}</span></div>}
              {m.kind === 'system' ? <SystemNotice m={m} ctx={nameCtx} onJump={handlers.onJump} /> : <MessageBubble m={m} mine={m.senderId === myId} myId={myId} orgId={orgId} senderName={nameOf(m.senderId)}
                showSender={active.kind === 'group' && (prev?.senderId !== m.senderId || prev?.kind === 'system' || newDay)} read={m.id <= othersReadUpTo}
                highlighted={highlight === m.id} readOnly={readOnly} archived={archived}
                original={m.reply ? byId.get(m.reply.id) : undefined} replySender={m.reply ? nameOf(m.reply.senderId) : ''}
                nameOf={nameOf} h={handlers} canPin={can.pin && !archived} pinned={pinnedIds.has(m.id)} />}
            </React.Fragment>
          );
        })}
        <div ref={endRef} />
      </div>
      {archived ? (
        <footer className="p-3 border-t border-white/10 text-xs text-white/60 text-center space-y-2" data-testid="chat-archived" data-covers-ai-fab>
          <p className="flex items-center justify-center gap-1.5"><Archive className="size-3.5 text-amber-300" aria-hidden />{tr('ch.gi.archivedNote')}</p>
          {can.admin && (
            <button type="button" className="text-sky-300 hover:text-sky-200 min-h-8 px-3 rounded-lg bg-white/5" disabled={groupAct.archive.isPending}
              onClick={() => groupAct.archive.mutate(false, { onError: (e) => toast.error(apiErrorMessage(e)) })} data-testid="chat-unarchive">{tr('ch.gi.unarchive')}</button>
          )}
        </footer>
      ) : readOnly ? (
        <footer className="p-3 border-t border-white/10 text-xs text-white/50 text-center" data-testid="chat-former" data-covers-ai-fab>{tr('ch.formerNote')}</footer>
      ) : (
        <Composer text={text} setText={setText} inputRef={inputRef} uploads={uploads}
          editing={editing} onCancelEdit={() => { setEditing(null); setText(''); }}
          replyTo={replyTo} replySender={replyTo ? nameOf(replyTo.senderId) : ''} onCancelReply={() => setReplyTo(null)}
          onSubmit={submit} sending={send.isPending} onOpenPoll={() => setPollOpen(true)}
          onTyping={() => sendTyping(conversationId)} onNotice={(x) => toast.info(x)} error={error} />
      )}
      {dragging && (
        <div className="absolute inset-0 z-30 m-2 rounded-2xl border-2 border-dashed border-sky-400/70 bg-sky-500/10 backdrop-blur-[1px] flex flex-col items-center justify-center gap-2 text-sky-200 pointer-events-none" data-testid="chat-drop">
          <Upload className="size-8" aria-hidden />
          <p className="text-sm font-medium">{acceptsDrop ? tr('ch.att.drop') : readOnly ? tr('ch.formerNote') : tr('ch.att.noEdit')}</p>
        </div>
      )}
      {info && (
        <GroupInfoModal orgId={orgId} myId={myId} c={active} initialTab={info} onClose={() => setInfo(null)}
          onJump={(id) => { void jumpRef.current(id); }} onGone={() => { setInfo(null); onGone(); }}
          onOpenImages={(images, index) => setLightbox({ images, index })} />
      )}
      {lightbox && <Lightbox images={lightbox.images} index={lightbox.index} onClose={() => setLightbox(null)} />}
      {pickFor && (
        <EmojiPopover mode="center" onClose={() => setPickFor(null)}
          onSelect={(e) => { const m = pickFor; setPickFor(null); react.mutate({ message: m, emoji: e, active: !hasReacted(byId.get(m.id)?.reactions ?? m.reactions, e, myId) }); }} />
      )}
      {pollOpen && createPortal(
        <PollCreateModal conversationId={conversationId} onClose={() => setPollOpen(false)}
          onCreated={(m) => { qc.setQueryData<ChatMessage[]>(key, (old) => addOwnMessage(old, m)); qc.invalidateQueries({ queryKey: convKey(orgId) }); }} />,
        document.body,
      )}
    </div>
  );
}
