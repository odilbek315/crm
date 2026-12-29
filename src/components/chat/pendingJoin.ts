/**
 * Taklif havolasi tizimga kirmagan holda ochilsa — token kirishgacha sessionStorage'da saqlanadi (faqat shu tab, bir marta o'qiladi).
 * Faqat token shakli (32 bayt base64url = 43 belgi) qabul qilinadi; boshqa hech qanday manzil/yo'naltirish saqlanmaydi.
 */
const KEY = 'crm.chat.join';
export const isInviteToken = (s: string) => /^[A-Za-z0-9_-]{43}$/.test(s);

export function rememberPendingJoin(search: string): boolean {
  const t = new URLSearchParams(search).get('join');
  if (!t || !isInviteToken(t)) return false;
  try { sessionStorage.setItem(KEY, t); return true; } catch { return false; }
}

export function hasPendingJoin(): boolean {
  try { return !!sessionStorage.getItem(KEY); } catch { return false; }
}

export function takePendingJoin(): string | null {
  try {
    const t = sessionStorage.getItem(KEY);
    sessionStorage.removeItem(KEY);
    return t && isInviteToken(t) ? t : null;
  } catch { return null; }
}
