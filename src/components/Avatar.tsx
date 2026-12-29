import { useState } from 'react';
import { cn } from '../lib/utils';

const COLORS = ['bg-sky-600', 'bg-emerald-600', 'bg-violet-600', 'bg-amber-600', 'bg-rose-600', 'bg-teal-600', 'bg-indigo-600'];

/** Bir xil odam har doim bir xil rangda (ID yoki ism bo'yicha). */
export const avatarColor = (seed: string) => COLORS[[...seed].reduce((a, c) => (a * 31 + c.charCodeAt(0)) >>> 0, 7) % COLORS.length];

/** "Ali Valiyev" → "AV", "ali" → "A". */
export function initials(name: string) {
  const parts = name.trim().split(/\s+/).filter(Boolean);
  const s = parts.length > 1 ? parts[0][0] + parts[1][0] : (parts[0]?.[0] ?? '?');
  return s.toUpperCase();
}

export const avatarUrl = (userId: string, v: number) => `/api/v1/users/${encodeURIComponent(userId)}/avatar?v=${v}`;

/**
 * Profil rasmi: rasm bo'lsa — rasm (server faqat hamkasblarga beradi), aks holda bosh harflar. Rasm yuklanmasa (huquq yo'q,
 * o'chirilgan) bosh harflarga qaytadi. Bezak: ekran o'quvchi uchun ism yonidagi matndan olinadi (aria-hidden).
 */
export function Avatar({ userId, name, avatarV, size = 32, className, src: srcOverride }: {
  userId?: string | null;
  name: string;
  avatarV?: number | null;
  size?: number;
  className?: string;
  /** Profil rasmi o'rniga boshqa rasm (masalan, guruh rasmi) */
  src?: string | null;
}) {
  const [failed, setFailed] = useState<string | null>(null);
  const src = srcOverride ?? (userId && avatarV ? avatarUrl(userId, avatarV) : null);
  const style = { width: size, height: size, fontSize: Math.max(10, Math.round(size * 0.38)) };
  if (src && failed !== src) {
    return (
      <img src={src} alt="" aria-hidden width={size} height={size} loading="lazy" decoding="async" draggable={false}
        onError={() => setFailed(src)} style={style}
        className={cn('rounded-full object-cover shrink-0 bg-white/5 border border-white/10', className)} />
    );
  }
  return (
    <span aria-hidden style={style}
      className={cn('rounded-full inline-flex items-center justify-center text-white font-semibold shrink-0 select-none', avatarColor(userId || name), className)}>
      {initials(name)}
    </span>
  );
}
