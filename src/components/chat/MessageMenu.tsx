import { createPortal } from 'react-dom';
import { Copy, Pencil, Pin, PinOff, Plus, Reply, SmilePlus, Trash2 } from 'lucide-react';
import { useI18n } from '../../lib/i18n';
import { cn } from '../../lib/utils';
import { useDialog } from '../ui/dialog';
import { QUICK_REACTIONS } from './emojiRecent';

export interface MessageActionSet {
  react: boolean; reply: boolean; edit: boolean; del: boolean; copy: boolean;
  /** Qadash/olish (huquq bo'lsa); pinned — hozir qadalganmi */
  pin?: boolean; pinned?: boolean;
}
interface Handlers {
  reacted: (emoji: string) => boolean;
  onReact: (emoji: string) => void;
  onMoreEmoji: () => void;
  onReply: () => void;
  onEdit: () => void;
  onDelete: () => void;
  onCopy: () => void;
  onPin?: () => void;
}

/**
 * Sichqoncha ustida turganda xabar tepasida chiqadigan panel (faqat hover qurilmalarda). Klaviatura va telefon uchun —
 * xuddi shu amallar `MessageSheet` oynasida (Enter / kontekst menyu / uzoq bosish), shuning uchun bu tugmalar Tab tartibida emas.
 */
// Kun ajratgichi har doim birinchi xabar tepasida, shuning uchun panel tepada sig'adi (pastda bo'lsa reaksiyalarni yopib qo'yardi)
export function HoverBar({ actions, mine, h }: { actions: MessageActionSet; mine: boolean; h: Handlers }) {
  const { t } = useI18n();
  const b = 'size-8 inline-flex items-center justify-center rounded-full hover:bg-white/15 text-white/80 hover:text-white';
  // Amal yo'q (masalan, arxivlangan guruh) — bo'sh panel chizilmaydi
  if (!actions.react && !actions.reply && !actions.edit && !actions.del) return null;
  return (
    <div role="toolbar" aria-label={t('ch.actions')} data-testid="chat-hover-bar"
      className={cn('absolute z-20 hidden [@media(hover:hover)]:flex items-center gap-0.5 rounded-full border border-white/10 bg-surface-raised px-1 py-0.5 shadow-xl',
        'opacity-0 pointer-events-none group-hover/msg:opacity-100 group-hover/msg:pointer-events-auto transition-opacity',
        'bottom-[calc(100%-4px)]', mine ? 'right-0' : 'left-0')}>
      {/* Tor oynada (sichqonchali, < 640px) panel xabardan chiqib qirqilmasin: 3 ta tezkor reaksiya + "boshqa" (UAT AB26) */}
      {actions.react && QUICK_REACTIONS.map((e, i) => (
        <button key={e} type="button" tabIndex={-1} onClick={() => h.onReact(e)} aria-label={t('ch.react.with', { emoji: e })} aria-pressed={h.reacted(e)}
          className={cn(b, 'text-lg', h.reacted(e) && 'bg-sky-500/25', i >= 3 && 'max-sm:hidden')}>{e}</button>
      ))}
      {actions.react && <button type="button" tabIndex={-1} onClick={h.onMoreEmoji} aria-label={t('ch.react.more')} className={b}><Plus className="size-4" /></button>}
      {actions.reply && <button type="button" tabIndex={-1} onClick={h.onReply} aria-label={t('ch.reply')} className={b}><Reply className="size-4" /></button>}
      {actions.edit && <button type="button" tabIndex={-1} onClick={h.onEdit} aria-label={t('ch.edit')} className={b}><Pencil className="size-3.5" /></button>}
      {actions.del && <button type="button" tabIndex={-1} onClick={h.onDelete} aria-label={t('ch.delete')} className={cn(b, 'text-red-300 hover:text-red-200')}><Trash2 className="size-3.5" /></button>}
    </div>
  );
}

/** Xabar amallari oynasi: telefonda pastdan chiqadi, kompyuterda o'rtada. Tezkor reaksiyalar + ro'yxat. */
export function MessageSheet({ actions, preview, h, onClose }: { actions: MessageActionSet; preview: string; h: Handlers; onClose: () => void }) {
  const { t } = useI18n();
  const ref = useDialog(onClose);
  const run = (fn: () => void) => () => { onClose(); fn(); };
  const row = 'w-full flex items-center gap-3 h-12 px-4 text-left text-sm text-white hover:bg-white/5 focus-visible:bg-white/10 outline-none';
  return createPortal(
    <div className="fixed inset-0 z-[72] flex items-end sm:items-center justify-center bg-black/50 p-0 sm:p-4" onMouseDown={(e) => { if (e.target === e.currentTarget) onClose(); }}>
      <div ref={ref} role="dialog" aria-modal="true" aria-label={t('ch.actions')} tabIndex={-1} data-testid="chat-message-sheet"
        className="w-full sm:max-w-sm rounded-t-2xl sm:rounded-2xl border border-white/10 bg-surface-raised shadow-2xl outline-none pb-[env(safe-area-inset-bottom)]">
        {preview && <p className="px-4 pt-3 pb-1 text-xs text-white/50 truncate">{preview}</p>}
        {actions.react && (
          <div className="flex items-center justify-between gap-1 px-3 py-2 border-b border-white/10" role="group" aria-label={t('ch.react.quick')}>
            {QUICK_REACTIONS.map((e) => (
              <button key={e} type="button" onClick={run(() => h.onReact(e))} aria-label={t('ch.react.with', { emoji: e })} aria-pressed={h.reacted(e)}
                className={cn('size-11 inline-flex items-center justify-center rounded-full text-2xl hover:bg-white/10', h.reacted(e) && 'bg-sky-500/25')}>{e}</button>
            ))}
            <button type="button" onClick={run(h.onMoreEmoji)} aria-label={t('ch.react.more')} className="size-11 inline-flex items-center justify-center rounded-full text-white/70 hover:bg-white/10"><SmilePlus className="size-5" /></button>
          </div>
        )}
        <div className="py-1">
          {actions.reply && <button type="button" data-autofocus className={row} onClick={run(h.onReply)}><Reply className="size-4 text-white/60" />{t('ch.reply')}</button>}
          {actions.copy && <button type="button" className={row} onClick={run(h.onCopy)}><Copy className="size-4 text-white/60" />{t('ch.copy')}</button>}
          {actions.pin && h.onPin && (
            <button type="button" className={row} onClick={run(h.onPin)} data-testid="chat-pin-action">
              {actions.pinned ? <PinOff className="size-4 text-white/60" /> : <Pin className="size-4 text-white/60" />}{actions.pinned ? t('ch.unpin') : t('ch.pin')}
            </button>
          )}
          {actions.edit && <button type="button" className={row} onClick={run(h.onEdit)}><Pencil className="size-4 text-white/60" />{t('ch.edit')}</button>}
          {actions.del && <button type="button" className={cn(row, 'text-red-300')} onClick={run(h.onDelete)}><Trash2 className="size-4" />{t('ch.delete')}</button>}
          <button type="button" className={cn(row, 'sm:hidden text-white/60')} onClick={onClose}>{t('ch.cancel')}</button>
        </div>
      </div>
    </div>,
    document.body,
  );
}
