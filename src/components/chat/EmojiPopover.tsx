import { Suspense, useEffect } from 'react';
import { createPortal } from 'react-dom';
import { Loader2 } from 'lucide-react';
import { useI18n } from '../../lib/i18n';
import { cn } from '../../lib/utils';
import { lazyPage } from '../../lib/lazyPage';
import { useDialog } from '../ui/dialog';

/** frimousse va emoji ma'lumotlari faqat birinchi ochilganda yuklanadi (alohida bo'lak). */
const Panel = lazyPage(() => import('./EmojiPicker'));

/**
 * Emoji tanlagich oynasi. `anchored` — yozish maydoni ustida (ota element `relative`), tashqariga bosilsa yopiladi;
 * `center` — ekran o'rtasida (telefonda pastda) qorong'i fon bilan (reaksiya "+" uchun). Esc yopadi, fokus ichida.
 */
export function EmojiPopover({ mode, onSelect, onClose }: { mode: 'anchored' | 'center'; onSelect: (emoji: string) => void; onClose: () => void }) {
  const { t } = useI18n();
  const ref = useDialog(onClose);

  useEffect(() => {
    if (mode !== 'anchored') return;
    const onDown = (e: PointerEvent) => {
      const el = ref.current;
      const target = e.target as Element | null;
      // Tanlagichni ochgan tugma o'zi yopadi (aks holda yopilib, darhol qayta ochilardi)
      if (el && target && !el.contains(target) && !target.closest?.('[data-emoji-toggle]')) onClose();
    };
    document.addEventListener('pointerdown', onDown);
    return () => document.removeEventListener('pointerdown', onDown);
  }, [mode, onClose, ref]);

  const panel = (
    <div ref={ref} role="dialog" aria-modal={mode === 'center'} aria-label={t('ch.emoji.title')} tabIndex={-1} data-testid="emoji-popover" data-covers-ai-fab
      className={cn('rounded-2xl border border-white/10 bg-surface-raised shadow-2xl outline-none overflow-hidden',
        mode === 'anchored' ? 'absolute bottom-full inset-x-0 mb-2 z-30 sm:right-auto sm:w-[22rem]' : 'w-full max-w-[22rem]')}>
      <Suspense fallback={<div className="h-[min(22rem,60vh)] flex items-center justify-center text-white/50"><Loader2 className="size-6 animate-spin" aria-label={t('ch.emoji.loading')} /></div>}>
        <Panel onSelect={onSelect} />
      </Suspense>
    </div>
  );
  if (mode === 'anchored') return panel;
  return createPortal(
    <div className="fixed inset-0 z-[72] flex items-end sm:items-center justify-center p-2 sm:p-4 bg-black/50" onMouseDown={(e) => { if (e.target === e.currentTarget) onClose(); }}>
      {panel}
    </div>,
    document.body,
  );
}
