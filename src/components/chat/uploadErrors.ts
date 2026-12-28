import type { AxiosError } from 'axios';

/** Yuklash xato kodlari (docs/CHAT_MEDIA.md). Qayta urinsa bo'ladiganlari — vaqtinchalik. */
export const UPLOAD_CODES = ['file_too_large', 'blocked_type', 'storage_quota', 'malware_detected', 'executable_blocked', 'macro_blocked',
  'archive_blocked', 'archive_bomb', 'archive_encrypted', 'scan_unavailable', 'rate_limited', 'too_many_pending'] as const;
const RETRYABLE = new Set(['scan_unavailable', 'rate_limited', 'too_many_pending']);

/**
 * Yuklash xatosi matni. O'zbekcha interfeysda server `title`i (sababi aniq: virus, hajm, tur...) — 5xx da ham
 * (masalan, 503 skaner ishlamayapti). Rus/ingliz tilida ma'lum kod tarjima qilinadi (server matni faqat o'zbekcha).
 */
export function uploadError(err: unknown, language: string, tr: (k: string) => string): { text: string; retryable: boolean } {
  const e = err as AxiosError<{ title?: unknown; code?: unknown }>;
  const status = e?.response?.status;
  const data = e?.response?.data;
  const code = typeof data?.code === 'string' ? data.code : status === 413 ? 'file_too_large' : status === 429 ? 'rate_limited' : undefined;
  const title = typeof data?.title === 'string' && data.title.trim() ? data.title : null;
  const known = !!code && (UPLOAD_CODES as readonly string[]).includes(code);
  const retryable = !e?.response || (status !== undefined && status >= 500 && code !== 'malware_detected') || (!!code && RETRYABLE.has(code));
  if (!e?.response) return { text: tr('ch.up.network'), retryable: true };
  const uzbek = language === 'uz' || language === 'uz-Cyrl';
  if (title && uzbek) return { text: title, retryable };
  if (known) return { text: tr(`ch.up.${code}`), retryable };
  if (title) return { text: title, retryable };
  return { text: tr('ch.up.failed'), retryable };
}
