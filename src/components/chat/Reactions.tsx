import { useEffect, useRef, useState } from 'react';
import type { ChatReaction } from '../../frontend/hooks/useChat';
import { useI18n } from '../../lib/i18n';
import { cn } from '../../lib/utils';

/** Uzoq bosish (telefon): 450 ms barmoq qimirlamasa. Keyingi "click" bekor qilinadi. */
export function useLongPress(onLong: () => void, ms = 450) {
  const timer = useRef<ReturnType<typeof setTimeout> | undefined>(undefined);
  const start = useRef<{ x: number; y: number } | null>(null);
  const fired = useRef(false);
  const cb = useRef(onLong);
  cb.current = onLong;
  useEffect(() => () => clearTimeout(timer.current), []);
  const cancel = () => { clearTimeout(timer.current); start.current = null; };
  return {
    fired,
    handlers: {
      onPointerDown: (e: React.PointerEvent) => {
        fired.current = false;
        if (e.pointerType === 'mouse') return;
        start.current = { x: e.clientX, y: e.clientY };
        clearTimeout(timer.current);
        timer.current = setTimeout(() => { fired.current = true; start.current = null; cb.current(); }, ms);
      },
      onPointerMove: (e: React.PointerEvent) => {
        const s = start.current;
        if (s && (Math.abs(e.clientX - s.x) > 10 || Math.abs(e.clientY - s.y) > 10)) cancel();
      },
      onPointerUp: cancel,
      onPointerCancel: cancel,
      onPointerLeave: cancel,
    },
  };
}

/**
 * Xabar ostidagi reaksiyalar: `emoji soni`, menikisi ajratilgan (aria-pressed), bosilsa yoqiladi/o'chiriladi.
 * Kim qo'ygani — sichqoncha ustida turganda, fokusda yoki telefonda uzoq bosilganda.
 */
export function Reactions({ reactions, myId, nameOf, onToggle, align }: {
  reactions: ChatReaction[];
  myId: string | null;
  nameOf: (userId: string) => string;
  onToggle: (emoji: string, active: boolean) => void;
  align: 'start' | 'end';
}) {
  if (reactions.length === 0) return null;
  return (
    <div className={cn('flex flex-wrap gap-1 mt-1', align === 'end' ? 'justify-end' : 'justify-start')} data-testid="chat-reactions">
      {reactions.map((r) => <Chip key={r.emoji} r={r} mine={!!myId && r.userIds.includes(myId)} nameOf={nameOf} onToggle={onToggle} align={align} />)}
    </div>
  );
}

function Chip({ r, mine, nameOf, onToggle, align }: { r: ChatReaction; mine: boolean; nameOf: (id: string) => string; onToggle: (emoji: string, active: boolean) => void; align: 'start' | 'end' }) {
  const { t } = useI18n();
  const [who, setWho] = useState(false);
  const hover = useRef<ReturnType<typeof setTimeout> | undefined>(undefined);
  const lp = useLongPress(() => setWho(true));
  useEffect(() => () => clearTimeout(hover.current), []);
  // Telefonda ochilgan ro'yxat tashqariga bosilganda yopiladi
  useEffect(() => {
    if (!who) return;
    const off = () => setWho(false);
    const id = setTimeout(() => document.addEventListener('pointerdown', off, { once: true }), 0);
    return () => { clearTimeout(id); document.removeEventListener('pointerdown', off); };
  }, [who]);
  const names = r.userIds.map(nameOf);
  const shown = names.slice(0, 12);
  const label = t('ch.react.chip', { emoji: r.emoji, n: r.userIds.length, names: names.join(', ') });
  return (
    <span className="relative">
      <button type="button" aria-pressed={mine} aria-label={label} data-testid="chat-reaction" data-emoji={r.emoji}
        {...lp.handlers}
        onContextMenu={(e) => e.preventDefault()}
        onClick={() => { if (lp.fired.current) { lp.fired.current = false; return; } onToggle(r.emoji, !mine); }}
        onMouseEnter={() => { clearTimeout(hover.current); hover.current = setTimeout(() => setWho(true), 350); }}
        onMouseLeave={() => { clearTimeout(hover.current); setWho(false); }}
        onFocus={(e) => { if (e.currentTarget.matches(':focus-visible')) setWho(true); }}
        onBlur={() => setWho(false)}
        className={cn('inline-flex items-center gap-1 h-8 min-w-11 px-2 rounded-full text-sm border transition-colors select-none [@media(hover:none)]:h-9',
          mine ? 'bg-sky-500/25 border-sky-400/60 text-white' : 'bg-white/5 border-white/10 text-white/80 hover:bg-white/10')}>
        <span aria-hidden className="text-base leading-none">{r.emoji}</span>
        <span aria-hidden className="tabular-nums text-xs font-medium">{r.userIds.length}</span>
      </button>
      {who && (
        <span role="tooltip" className={cn('pointer-events-none absolute bottom-full mb-1.5 z-30 w-max max-w-[14rem] rounded-lg border border-white/10 bg-surface-raised px-2.5 py-1.5 text-xs text-white shadow-xl', align === 'end' ? 'right-0' : 'left-0')}>
          <span className="block font-medium mb-0.5">{r.emoji} {r.userIds.length}</span>
          {shown.map((n, i) => <span key={i} className="block truncate text-white/70">{n}</span>)}
          {names.length > shown.length && <span className="block text-white/50">{t('ch.react.others', { n: names.length - shown.length })}</span>}
        </span>
      )}
    </span>
  );
}
