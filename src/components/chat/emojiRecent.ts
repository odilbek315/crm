/** So'nggi ishlatilgan emojilar (localStorage). Birlik testlari: emojiRecent.test.ts. */
export const RECENT_KEY = 'crm-chat-emoji-recent';
export const RECENT_MAX = 24;
/** Tezkor reaksiyalar paneli (docs/CHAT_MEDIA.md bo'yicha 6 ta). */
export const QUICK_REACTIONS = ['👍', '❤️', '😂', '😮', '😢', '🙏'] as const;

/** Ro'yxat boshiga qo'shadi, takrorini olib tashlaydi, uzunligini cheklaydi. */
export function pushRecent(list: readonly string[], emoji: string, max = RECENT_MAX): string[] {
  if (!emoji) return [...list];
  return [emoji, ...list.filter((e) => e !== emoji)].slice(0, max);
}

/** localStorage'dan o'qish: buzuq qiymat — bo'sh ro'yxat. Faqat qisqa satrlar (emoji) qabul qilinadi. */
export function parseRecent(raw: string | null): string[] {
  if (!raw) return [];
  try {
    const v: unknown = JSON.parse(raw);
    return Array.isArray(v) ? v.filter((x): x is string => typeof x === 'string' && x.length > 0 && x.length <= 32).slice(0, RECENT_MAX) : [];
  } catch { return []; }
}

export function loadRecent(): string[] {
  try { return parseRecent(localStorage.getItem(RECENT_KEY)); } catch { return []; }
}

export function rememberEmoji(emoji: string): string[] {
  const next = pushRecent(loadRecent(), emoji);
  try { localStorage.setItem(RECENT_KEY, JSON.stringify(next)); } catch { /* xususiy rejim / to'lgan */ }
  return next;
}
