import { useEffect, useRef, useState } from 'react';
import { createPortal } from 'react-dom';
import { ChevronLeft, ChevronRight, Download, Loader2, X } from 'lucide-react';
import type { ChatAttachment } from '../../frontend/hooks/useChat';
import { useI18n } from '../../lib/i18n';
import { useDialog } from '../ui/dialog';
import { attachmentUrl, downloadUrl } from './format';

/**
 * To'liq ekranli rasm ko'rish: ←/→ (va telefonda surish) shu xabarning rasmlari bo'ylab, Esc yopadi, yuklab olish tugmasi.
 * Har doim to'q fon (`on-dark`: yorug' mavzuda ham matn oq qoladi). Fokus oyna ichida (useDialog).
 */
export function Lightbox({ images, index, onClose }: { images: ChatAttachment[]; index: number; onClose: () => void }) {
  const { t } = useI18n();
  const ref = useDialog(onClose);
  const [i, setI] = useState(Math.min(Math.max(0, index), images.length - 1));
  const [loaded, setLoaded] = useState<ReadonlySet<string>>(() => new Set());
  const n = images.length;
  const a = images[i];
  // Javoblar `no-store` (HTTP kesh yo'q): ko'rilgan rasmlar DOMda qoladi (yashirin) — strelka bilan qaytganda qayta yuklanmaydi
  const [seen, setSeen] = useState<readonly string[]>(() => (a ? [a.id] : []));
  if (a && !seen.includes(a.id)) setSeen([...seen, a.id]);
  const go = (d: number) => setI((x) => (n ? (x + d + n) % n : 0));
  const goRef = useRef(go);
  goRef.current = go;

  useEffect(() => {
    const onKey = (e: KeyboardEvent) => {
      if (e.key === 'ArrowLeft') { e.preventDefault(); goRef.current(-1); }
      else if (e.key === 'ArrowRight') { e.preventDefault(); goRef.current(1); }
    };
    document.addEventListener('keydown', onKey);
    return () => document.removeEventListener('keydown', onKey);
  }, []);

  // Telefonda gorizontal surish
  const start = useRef<{ x: number; y: number } | null>(null);
  const onPointerDown = (e: React.PointerEvent) => { if (e.pointerType !== 'mouse') start.current = { x: e.clientX, y: e.clientY }; };
  const onPointerUp = (e: React.PointerEvent) => {
    const s = start.current; start.current = null;
    if (!s) return;
    const dx = e.clientX - s.x; const dy = e.clientY - s.y;
    if (Math.abs(dx) > 50 && Math.abs(dx) > Math.abs(dy) * 1.5) go(dx < 0 ? 1 : -1);
  };

  if (!a) return null;
  const btn = 'size-11 shrink-0 inline-flex items-center justify-center rounded-full bg-white/10 hover:bg-white/20 text-white focus-visible:outline-2 focus-visible:outline-white';
  return createPortal(
    <div ref={ref} role="dialog" aria-modal="true" aria-label={t('ch.lb.title', { i: i + 1, n })} tabIndex={-1} data-testid="chat-lightbox"
      className="on-dark fixed inset-0 z-[75] flex flex-col bg-black text-white outline-none select-none">
      <div className="flex items-center gap-2 p-2 sm:p-3 shrink-0">
        <p className="flex-1 min-w-0 text-sm truncate" aria-live="polite">
          {n > 1 && <span className="text-white/60 mr-2">{i + 1} / {n}</span>}{a.name}
        </p>
        <a href={downloadUrl(a.id)} download={a.name} className={btn} aria-label={t('ch.lb.download')} data-testid="chat-lightbox-download"><Download className="size-5" /></a>
        <button type="button" onClick={onClose} className={btn} aria-label={t('ch.close')}><X className="size-5" /></button>
      </div>
      <div className="relative flex-1 min-h-0 flex items-center justify-center px-2 pb-4 touch-pan-y"
        onPointerDown={onPointerDown} onPointerUp={onPointerUp} onPointerCancel={() => { start.current = null; }}
        onClick={(e) => { if (e.target === e.currentTarget) onClose(); }}>
        {!loaded.has(a.id) && <Loader2 className="absolute size-8 animate-spin text-white/60" aria-hidden />}
        {images.filter((im) => seen.includes(im.id)).map((im) => (
          <img key={im.id} src={attachmentUrl(im.id)} alt={im.id === a.id ? im.name : ''} aria-hidden={im.id !== a.id || undefined} draggable={false}
            onLoad={() => setLoaded((prev) => new Set(prev).add(im.id))}
            className={im.id === a.id ? 'max-h-full max-w-full object-contain rounded-md' : 'hidden'} />
        ))}
        {n > 1 && (
          <>
            <button type="button" onClick={() => go(-1)} className={`${btn} absolute left-2 top-1/2 -translate-y-1/2`} aria-label={t('ch.lb.prev')}><ChevronLeft className="size-6" /></button>
            <button type="button" onClick={() => go(1)} className={`${btn} absolute right-2 top-1/2 -translate-y-1/2`} aria-label={t('ch.lb.next')}><ChevronRight className="size-6" /></button>
          </>
        )}
      </div>
    </div>,
    document.body,
  );
}
