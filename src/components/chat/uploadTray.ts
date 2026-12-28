/** Yuborishdan oldingi fayllar navbati (sof holat; birlik testlari: uploadTray.test.ts). */
import type { ChatAttachment } from '../../frontend/hooks/useChat';

export const MAX_ATTACHMENTS = 10;

export type TrayStatus = 'queued' | 'uploading' | 'done' | 'error';
export interface TrayItem {
  key: string;
  file: File;
  name: string;
  size: number;
  type: string;
  /** Faqat `image/*` uchun lokal ko'rinish (blob:), olib tashlanganda bekor qilinadi. */
  preview: string | null;
  status: TrayStatus;
  /** 0..1 */
  progress: number;
  attachment: ChatAttachment | null;
  error: string | null;
  /** Qayta urinsa bo'ladi (tarmoq, skaner ishlamayapti, juda ko'p so'rov). */
  retryable: boolean;
}

export type TrayAction =
  | { type: 'add'; items: TrayItem[] }
  | { type: 'start'; key: string }
  | { type: 'progress'; key: string; progress: number }
  | { type: 'done'; key: string; attachment: ChatAttachment }
  | { type: 'error'; key: string; error: string; retryable: boolean }
  | { type: 'retry'; key: string }
  | { type: 'remove'; key: string }
  | { type: 'clear' };

const patch = (s: TrayItem[], key: string, fn: (i: TrayItem) => TrayItem) => {
  const i = s.findIndex((x) => x.key === key);
  if (i < 0) return s;
  const out = s.slice();
  out[i] = fn(s[i]);
  return out;
};

export function trayReducer(s: TrayItem[], a: TrayAction): TrayItem[] {
  switch (a.type) {
    case 'add': return [...s, ...a.items.slice(0, Math.max(0, MAX_ATTACHMENTS - s.length))];
    case 'start': return patch(s, a.key, (i) => ({ ...i, status: 'uploading', progress: 0, error: null }));
    case 'progress': return patch(s, a.key, (i) => (i.status === 'uploading' ? { ...i, progress: Math.min(1, Math.max(i.progress, a.progress)) } : i));
    case 'done': return patch(s, a.key, (i) => ({ ...i, status: 'done', progress: 1, attachment: a.attachment, error: null }));
    case 'error': return patch(s, a.key, (i) => ({ ...i, status: 'error', error: a.error, retryable: a.retryable }));
    case 'retry': return patch(s, a.key, (i) => (i.status === 'error' ? { ...i, status: 'queued', progress: 0, error: null } : i));
    case 'remove': return s.filter((x) => x.key !== a.key);
    case 'clear': return [];
  }
}

/** Nechta fayl qo'shish mumkin (10 tagacha). */
export const trayRoom = (s: TrayItem[]) => Math.max(0, MAX_ATTACHMENTS - s.length);
/** Hali yuklanayotgan/navbatdagi fayl bor. */
export const trayBusy = (s: TrayItem[]) => s.some((i) => i.status === 'queued' || i.status === 'uploading');
/** Yuboriladigan biriktirmalar (tayyorlari, tartib bo'yicha). Xatolilar yuborilmaydi. */
export const trayReadyIds = (s: TrayItem[]) => s.filter((i) => i.status === 'done' && i.attachment).map((i) => i.attachment!.id);
/** Umumiy yuklanish ulushi (0..1), faqat yuklanayotganlar va tayyorlar bo'yicha. */
export function trayProgress(s: TrayItem[]): number {
  const live = s.filter((i) => i.status !== 'error');
  const total = live.reduce((a, i) => a + Math.max(1, i.size), 0);
  if (total === 0) return 1;
  return live.reduce((a, i) => a + Math.max(1, i.size) * (i.status === 'done' ? 1 : i.progress), 0) / total;
}
/** Yuborish tugmasi: yuklash tugagan, matn yoki kamida bitta tayyor fayl bor. */
export const trayCanSend = (s: TrayItem[], text: string) => !trayBusy(s) && (text.trim().length > 0 || trayReadyIds(s).length > 0);
