import { memo, useState } from 'react';
import { Check, CheckCheck, Pin } from 'lucide-react';
import type { ChatAttachment, ChatMessage } from '../../frontend/hooks/useChat';
import { hasReacted } from '../../frontend/hooks/chatCache';
import { useI18n } from '../../lib/i18n';
import { cn } from '../../lib/utils';
import { messageSnippet } from './format';
import { MessageAttachments } from './MessageAttachments';
import { HoverBar, MessageSheet, type MessageActionSet } from './MessageMenu';
import { PollCard } from './PollCard';
import { Reactions, useLongPress } from './Reactions';
import { ReplyQuote } from './ReplyQuote';

const timeOf = (iso: string) => new Date(iso).toLocaleTimeString(undefined, { hour: '2-digit', minute: '2-digit' });

export interface BubbleHandlers {
  onReply: (m: ChatMessage) => void;
  onEdit: (m: ChatMessage) => void;
  onDelete: (m: ChatMessage) => void;
  onJump: (id: number) => void;
  onOpenImages: (images: ChatAttachment[], index: number) => void;
  onReact: (m: ChatMessage, emoji: string, active: boolean) => void;
  onPickEmoji: (m: ChatMessage) => void;
  onCopy: (m: ChatMessage) => void;
  onPin: (m: ChatMessage, pinned: boolean) => void;
}

/**
 * Bitta xabar. Amallar: sichqonchada — tepadagi panel; telefonda — uzoq bosish; klaviaturada — xabarga fokus + Enter
 * (yoki kontekst menyu tugmasi). Uchalasi ham bir xil `MessageSheet`ni ochadi.
 */
export const MessageBubble = memo(function MessageBubble({ m, mine, myId, orgId, senderName, showSender, read, highlighted, readOnly, original, replySender, nameOf, h,
  canPin = false, pinned = false, archived = false }: {
  m: ChatMessage; mine: boolean; myId: string | null; orgId: string | null; senderName: string; showSender: boolean; read: boolean;
  highlighted: boolean; readOnly: boolean; original: ChatMessage | undefined; replySender: string;
  nameOf: (id: string) => string; h: BubbleHandlers;
  /** Guruh arxivlangan: tahrir va o'chirish ham yo'q */
  archived?: boolean;
  /** Qadash huquqi (suhbat arxivlanmagan bo'lsa) va xabar hozir qadalganmi */
  canPin?: boolean; pinned?: boolean;
}) {
  const { t } = useI18n();
  const [sheet, setSheet] = useState(false);
  const lp = useLongPress(() => { if (!m.deleted) setSheet(true); });
  const images = m.attachments.filter((a) => a.kind === 'image');
  const hasMedia = images.length > 0;
  const isPoll = m.kind === 'poll' && !!m.poll;
  const actions: MessageActionSet = {
    react: !m.deleted && !readOnly,
    reply: !m.deleted && !readOnly,
    // Faqat o'qish (arxiv yoki sobiq suhbat) — tahrir yo'q; o'chirish faqat arxivda yo'q (sobiq suhbatda o'z xabarini o'chirish mumkin). Server ham shunday
    edit: mine && !m.deleted && m.kind === 'text' && !readOnly,
    del: mine && !m.deleted && !archived,
    copy: !m.deleted && m.body.trim().length > 0,
    pin: canPin && !m.deleted && !readOnly,
    pinned,
  };
  const any = actions.react || actions.reply || actions.edit || actions.del || actions.copy || !!actions.pin;
  const handlers = {
    reacted: (e: string) => hasReacted(m.reactions, e, myId),
    onReact: (e: string) => h.onReact(m, e, !hasReacted(m.reactions, e, myId)),
    onMoreEmoji: () => h.onPickEmoji(m),
    onReply: () => h.onReply(m),
    onEdit: () => h.onEdit(m),
    onDelete: () => h.onDelete(m),
    onCopy: () => h.onCopy(m),
    onPin: () => h.onPin(m, !pinned),
  };
  const label = `${mine ? t('ch.you').replace(/:\s*$/, '') : senderName}, ${timeOf(m.createdAt)}: ${messageSnippet(m, t)}`;

  return (
    <div id={`msg-${m.id}`} data-mid={m.id} data-testid="chat-message" className={cn('flex', mine ? 'justify-end' : 'justify-start')}>
      <div className={cn('relative max-w-[78%] min-w-0 group/msg', mine ? 'items-end' : 'items-start', 'flex flex-col')}>
        <div
          role="article"
          tabIndex={any ? 0 : -1}
          aria-label={label}
          aria-keyshortcuts={any ? 'Enter' : undefined}
          onKeyDown={(e) => { if (any && e.target === e.currentTarget && (e.key === 'Enter' || e.key === 'ContextMenu' || (e.shiftKey && e.key === 'F10'))) { e.preventDefault(); setSheet(true); } }}
          onContextMenu={(e) => { if (!any || m.deleted) return; e.preventDefault(); setSheet(true); }}
          {...(any ? lp.handlers : {})}
          onClickCapture={(e) => { if (lp.fired.current) { lp.fired.current = false; e.preventDefault(); e.stopPropagation(); } }}
          className={cn('relative min-w-0 rounded-2xl text-sm shadow outline-none transition-[box-shadow,background-color] duration-500',
            'focus-visible:ring-2 focus-visible:ring-sky-400 [@media(hover:none)]:select-none [-webkit-touch-callout:none]',
            hasMedia ? 'p-1' : 'px-3 py-1.5',
            mine ? 'bg-sky-600/80 text-white rounded-br-md' : 'bg-white/10 text-white rounded-bl-md',
            highlighted && 'ring-2 ring-amber-300 bg-amber-400/25')}
          data-highlighted={highlighted || undefined}>
          {showSender && !mine && <p className={cn('text-xs font-semibold mb-0.5 text-sky-300', hasMedia && 'px-2 pt-1')}>{senderName}</p>}
          {m.reply && !m.deleted && (
            <div className={cn(hasMedia && 'px-1 pt-1')}><ReplyQuote reply={m.reply} original={original} senderName={replySender} mine={mine} onJump={h.onJump} /></div>
          )}
          {m.deleted ? (
            <p className="italic text-white/50">{t('ch.deleted')}</p>
          ) : (
            <>
              {m.attachments.length > 0 && <MessageAttachments attachments={m.attachments} onOpenImage={(i) => h.onOpenImages(images, i)} />}
              {isPoll ? (
                <PollCard message={m} poll={m.poll!} myId={myId} orgId={orgId} nameOf={nameOf} mine={mine} readOnly={readOnly} />
              ) : (
                m.body && <p className={cn('whitespace-pre-wrap break-words', hasMedia && 'px-2 pt-1')} data-testid="chat-message-body">{m.body}</p>
              )}
            </>
          )}
          <p className={cn('text-[11px] mt-0.5 flex items-center gap-1 justify-end', hasMedia && 'px-2 pb-0.5', mine ? 'text-white/70' : 'text-white/40')}>
            {pinned && !m.deleted && <Pin className="size-3" aria-label={t('ch.pinned')} />}
            {m.editedAt && !m.deleted && <span>{t('ch.edited')}</span>}
            <span>{timeOf(m.createdAt)}</span>
            {mine && !m.deleted && (read ? <CheckCheck className="size-3.5 text-emerald-300" aria-label={t('ch.read')} /> : <Check className="size-3.5" aria-label={t('ch.sent')} />)}
          </p>
          {any && <HoverBar actions={actions} mine={mine} h={handlers} />}
        </div>
        {!m.deleted && (
          <Reactions reactions={m.reactions} myId={myId} nameOf={nameOf} align={mine ? 'end' : 'start'}
            onToggle={(emoji, active) => { if (!readOnly) h.onReact(m, emoji, active); }} />
        )}
      </div>
      {sheet && <MessageSheet actions={actions} preview={messageSnippet(m, t)} h={handlers} onClose={() => setSheet(false)} />}
    </div>
  );
});
