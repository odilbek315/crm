import { Reply, X } from 'lucide-react';
import type { ChatMessage, ChatReplyPreview } from '../../frontend/hooks/useChat';
import { useI18n } from '../../lib/i18n';
import { cn } from '../../lib/utils';
import { messageSnippet, replySnippet } from './format';

/** Xabardagi iqtibos: bosilsa asl xabarga o'tadi va u qisqa yoritiladi. */
export function ReplyQuote({ reply, original, senderName, mine, onJump }: {
  reply: ChatReplyPreview; original: ChatMessage | undefined; senderName: string; mine: boolean; onJump: (id: number) => void;
}) {
  const { t } = useI18n();
  const text = replySnippet(reply, original, t);
  return (
    <button type="button" onClick={() => onJump(reply.id)} data-testid="chat-reply-quote"
      aria-label={t('ch.reply.jump', { name: senderName, text })}
      className={cn('mb-1 w-full min-w-0 text-left rounded-lg border-l-[3px] px-2 py-1 text-xs transition-colors',
        mine ? 'border-white/70 bg-black/15 hover:bg-black/25' : 'border-sky-400 bg-white/5 hover:bg-white/10')}>
      <span className={cn('block font-semibold truncate', mine ? 'text-white' : 'text-sky-300')}>{senderName}</span>
      <span className={cn('block truncate', reply.deleted && 'italic', mine ? 'text-white/80' : 'text-white/70')}>{text}</span>
    </button>
  );
}

/** Yozish maydoni ustidagi "kimga javob" ko'rinishi. */
export function ReplyDraft({ message, senderName, onCancel }: { message: ChatMessage; senderName: string; onCancel: () => void }) {
  const { t } = useI18n();
  return (
    <div className="flex items-center gap-2 rounded-xl bg-white/5 border-l-[3px] border-sky-400 pl-2 pr-1 py-1" data-testid="chat-reply-draft">
      <Reply className="size-4 shrink-0 text-sky-300" aria-hidden />
      <div className="flex-1 min-w-0 text-xs">
        <p className="font-semibold text-sky-300 truncate">{t('ch.reply.to', { name: senderName })}</p>
        <p className="text-white/70 truncate">{messageSnippet(message, t)}</p>
      </div>
      <button type="button" onClick={onCancel} aria-label={t('ch.reply.cancel')} className="size-10 shrink-0 inline-flex items-center justify-center rounded-full text-white/60 hover:text-white hover:bg-white/10"><X className="size-4" /></button>
    </div>
  );
}
