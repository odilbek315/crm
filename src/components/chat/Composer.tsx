import { useRef, useState } from 'react';
import { BarChart3, Loader2, Paperclip, Send, Smile, X } from 'lucide-react';
import type { ChatMessage } from '../../frontend/hooks/useChat';
import { useI18n } from '../../lib/i18n';
import { cn } from '../../lib/utils';
import { AttachmentTray } from './AttachmentTray';
import { EmojiPopover } from './EmojiPopover';
import { ReplyDraft } from './ReplyQuote';
import { trayBusy, trayCanSend, trayReadyIds, trayRoom } from './uploadTray';
import type { useAttachmentUploads } from './useAttachmentUploads';

/** Matnni kursor joyiga qo'yadi (tanlangan qism almashtiriladi); yangi kursor o'rnini qaytaradi. */
export function insertAtCaret(value: string, start: number, end: number, insert: string): { value: string; caret: number } {
  const s = Math.max(0, Math.min(start, value.length));
  const e = Math.max(s, Math.min(end, value.length));
  return { value: value.slice(0, s) + insert + value.slice(e), caret: s + insert.length };
}

/** Clipboard'dan fayl olish: faqat matn bo'lmasa (Excel/Word'dan nusxa olinganda rasm ham keladi — u matn sifatida qo'yiladi). */
export function clipboardFiles(dt: DataTransfer | null): File[] {
  if (!dt) return [];
  const text = dt.getData('text/plain');
  if (text && text.trim()) return [];
  return Array.from(dt.files ?? []);
}

export type Uploads = ReturnType<typeof useAttachmentUploads>;

export function Composer({ text, setText, inputRef, uploads, editing, onCancelEdit, replyTo, replySender, onCancelReply, onSubmit, sending, onOpenPoll, onTyping, onNotice, error }: {
  text: string;
  setText: (v: string | ((cur: string) => string)) => void;
  inputRef: React.RefObject<HTMLTextAreaElement | null>;
  uploads: Uploads;
  editing: ChatMessage | null;
  onCancelEdit: () => void;
  replyTo: ChatMessage | null;
  replySender: string;
  onCancelReply: () => void;
  onSubmit: () => void;
  sending: boolean;
  onOpenPoll: () => void;
  onTyping: () => void;
  onNotice: (text: string) => void;
  error: string;
}) {
  const { t } = useI18n();
  const fileRef = useRef<HTMLInputElement>(null);
  const [emoji, setEmoji] = useState(false);
  const sel = useRef<{ start: number; end: number } | null>(null);
  const items = uploads.items;
  const busy = trayBusy(items);
  // Tahrirlashda: matn bo'sh bo'lsa ham fayli bor xabar izohini o'chirsa bo'ladi
  const canSend = !sending && (editing ? text.trim().length > 0 || editing.attachments.length > 0 : trayCanSend(items, text));

  const add = (files: File[]) => {
    if (files.length === 0) return;
    if (editing) { onNotice(t('ch.att.noEdit')); return; }
    const over = uploads.addFiles(files);
    if (over > 0) onNotice(t('ch.att.limit', { n: over }));
  };

  const insertEmoji = (e: string) => {
    const el = inputRef.current;
    const at = sel.current ?? (el ? { start: el.selectionStart ?? text.length, end: el.selectionEnd ?? text.length } : { start: text.length, end: text.length });
    const next = insertAtCaret(text, at.start, at.end, e);
    if (next.value.length > 4000) return;
    setText(next.value);
    sel.current = { start: next.caret, end: next.caret };
    requestAnimationFrame(() => { const x = inputRef.current; if (x) x.setSelectionRange(next.caret, next.caret); });
  };
  const rememberSel = () => { const el = inputRef.current; if (el) sel.current = { start: el.selectionStart ?? 0, end: el.selectionEnd ?? 0 }; };

  const iconBtn = 'size-10 shrink-0 inline-flex items-center justify-center rounded-full text-white/60 hover:text-white hover:bg-white/10 disabled:opacity-40';
  return (
    <footer className="p-3 border-t border-white/10 space-y-2" data-testid="chat-composer" data-covers-ai-fab>
      {error && <p role="alert" className="text-xs text-red-300">{error}</p>}
      {editing && (
        <div className="flex items-center justify-between text-xs text-sky-300">
          <span>{t('ch.editing')}</span>
          <button onClick={onCancelEdit} aria-label={t('ch.cancel')} className="size-8 inline-flex items-center justify-center rounded-full hover:bg-white/10"><X className="size-4" /></button>
        </div>
      )}
      {!editing && replyTo && <ReplyDraft message={replyTo} senderName={replySender} onCancel={onCancelReply} />}
      {!editing && <AttachmentTray items={items} onRemove={uploads.remove} onRetry={uploads.retry} />}
      <div className="relative flex items-end gap-1.5">
        {!editing && (
          <>
            <input ref={fileRef} type="file" multiple hidden data-testid="chat-file-input"
              onChange={(e) => { add(Array.from(e.target.files ?? [])); e.target.value = ''; }} />
            <button type="button" onClick={() => fileRef.current?.click()} disabled={trayRoom(items) === 0} aria-label={t('ch.att.add')} title={t('ch.att.add')} className={iconBtn} data-testid="chat-attach">
              <Paperclip className="size-5" />
            </button>
            <button type="button" onClick={onOpenPoll} aria-label={t('ch.poll.create')} title={t('ch.poll.create')} className={iconBtn} data-testid="chat-poll-open">
              <BarChart3 className="size-5" />
            </button>
          </>
        )}
        <textarea ref={inputRef} value={text} rows={1} maxLength={4000} placeholder={items.length && !editing ? t('ch.captionPh') : t('ch.placeholder')} aria-label={t('ch.message')}
          onChange={(e) => { setText(e.target.value); sel.current = null; if (e.target.value) onTyping(); }}
          onSelect={rememberSel} onBlur={rememberSel}
          onPaste={(e) => { const files = clipboardFiles(e.clipboardData); if (files.length) { e.preventDefault(); add(files); } }}
          onKeyDown={(e) => { if (e.key === 'Enter' && !e.shiftKey && !e.nativeEvent.isComposing) { e.preventDefault(); if (canSend) onSubmit(); } }}
          className="flex-1 min-w-0 resize-none max-h-32 min-h-10 bg-white/5 border border-white/10 rounded-2xl px-4 py-2 text-sm text-white placeholder:text-white/30 outline-none focus:border-sky-500/50" />
        <button type="button" data-emoji-toggle onClick={() => { if (!emoji) rememberSel(); setEmoji((v) => !v); }} aria-label={t('ch.emoji.open')} aria-expanded={emoji} title={t('ch.emoji.open')}
          className={cn(iconBtn, emoji && 'text-sky-300 bg-white/10')} data-testid="chat-emoji-open">
          <Smile className="size-5" />
        </button>
        <button type="button" onClick={onSubmit} disabled={!canSend} aria-label={busy ? t('ch.att.waiting') : t('ch.send')} title={busy ? t('ch.att.waiting') : undefined}
          className="size-10 shrink-0 inline-flex items-center justify-center rounded-full bg-sky-500 text-white disabled:opacity-40 hover:bg-sky-400 transition-colors" data-testid="chat-send">
          {busy || sending ? <Loader2 className="size-4 animate-spin" /> : <Send className="size-4" />}
        </button>
        {emoji && <EmojiPopover mode="anchored" onSelect={insertEmoji} onClose={() => setEmoji(false)} />}
      </div>
      {!editing && trayReadyIds(items).length > 0 && busy && <p className="sr-only" aria-live="polite">{t('ch.att.waiting')}</p>}
    </footer>
  );
}
