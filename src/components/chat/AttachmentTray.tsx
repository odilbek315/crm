import { AlertCircle, Check, RotateCw, X } from 'lucide-react';
import { useI18n } from '../../lib/i18n';
import { cn } from '../../lib/utils';
import { formatBytes, truncateMiddle } from './format';
import { FileIcon, useByteUnits } from './MessageAttachments';
import { MAX_ATTACHMENTS, type TrayItem } from './uploadTray';

/** Yuborishdan oldingi fayllar: kichik rasm/belgi, yuklanish foizi, xato (server matni), olib tashlash va qayta urinish. */
export function AttachmentTray({ items, onRemove, onRetry }: { items: TrayItem[]; onRemove: (key: string) => void; onRetry: (key: string) => void }) {
  const { t } = useI18n();
  const units = useByteUnits();
  if (items.length === 0) return null;
  const failed = items.filter((i) => i.status === 'error').length;
  return (
    <div className="space-y-1" data-testid="chat-tray" data-covers-ai-fab>
      <ul className="flex gap-2 overflow-x-auto pt-2 pr-2 pb-1 custom-scrollbar" aria-label={t('ch.tray.label', { n: items.length, max: MAX_ATTACHMENTS })}>
        {items.map((i) => {
          const pct = Math.round(i.progress * 100);
          const state = i.status === 'error' ? t('ch.tray.failed') : i.status === 'done' ? t('ch.tray.ready') : i.status === 'queued' ? t('ch.tray.queued') : t('ch.tray.uploading', { p: pct });
          return (
            <li key={i.key} data-testid="chat-tray-item" data-status={i.status}
              className={cn('relative shrink-0 w-36 rounded-xl border bg-white/5 p-1.5 flex flex-col gap-1', i.status === 'error' ? 'border-red-400/60' : 'border-white/10')}>
              <div className="relative h-16 rounded-lg overflow-hidden bg-white/5 flex items-center justify-center">
                {i.preview
                  ? <img src={i.preview} alt="" className={cn('size-full object-cover', i.status === 'error' && 'opacity-40')} />
                  : <FileIcon name={i.name} type={i.type} className="size-7 text-white/60" />}
                {i.status === 'done' && <span className="absolute bottom-1 left-1 size-5 rounded-full bg-emerald-500 text-white inline-flex items-center justify-center" aria-hidden><Check className="size-3.5" /></span>}
                {i.status === 'error' && <span className="absolute bottom-1 left-1 size-5 rounded-full bg-red-600 text-white inline-flex items-center justify-center" aria-hidden><AlertCircle className="size-3.5" /></span>}
              </div>
              <p className="text-[11px] text-white truncate" title={i.name}>{truncateMiddle(i.name, 22)}</p>
              <p className="text-[10px] text-white/50 flex justify-between gap-1"><span>{formatBytes(i.size, units)}</span><span className="sr-only">{state}</span>{i.status === 'uploading' && <span aria-hidden className="tabular-nums">{pct}%</span>}</p>
              {(i.status === 'uploading' || i.status === 'queued') && (
                <div className="h-1 rounded-full bg-white/10 overflow-hidden" role="progressbar" aria-label={i.name} aria-valuemin={0} aria-valuemax={100} aria-valuenow={pct}>
                  <div className="h-full bg-sky-400 transition-[width]" style={{ width: `${pct}%` }} />
                </div>
              )}
              {i.status === 'error' && (
                <div role="alert" className="text-[11px] leading-snug text-red-300" data-testid="chat-tray-error">
                  <p className="line-clamp-3 break-words">{i.error}</p>
                  {i.retryable && (
                    <button type="button" onClick={() => onRetry(i.key)} className="mt-1 inline-flex items-center gap-1 min-h-8 text-sky-300 hover:text-sky-200">
                      <RotateCw className="size-3" aria-hidden />{t('ch.tray.retry')}
                    </button>
                  )}
                </div>
              )}
              <button type="button" onClick={() => onRemove(i.key)} aria-label={t('ch.tray.remove', { name: i.name })} data-testid="chat-tray-remove"
                className="absolute -top-1.5 -right-1.5 size-8 inline-flex items-center justify-center rounded-full bg-surface-raised border border-white/15 text-white/70 hover:text-white shadow">
                <X className="size-4" />
              </button>
            </li>
          );
        })}
      </ul>
      {failed > 0 && <p className="text-[11px] text-red-300" data-testid="chat-tray-excluded">{t('ch.tray.excluded', { n: failed })}</p>}
    </div>
  );
}
