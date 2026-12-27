const PHONE_RE = /^\+?[0-9(][0-9 ()-]{5,30}$/;

/** Server bilan bir xil qoida (ProfileEndpoints.ValidPhone): raqam, bo'shliq, ( ) -, boshida "+"; 7–15 raqam, ≤32 belgi. */
export function validPhone(p: string) {
  const s = p.trim().replace(/\s+/g, ' ');
  const digits = s.replace(/\D/g, '').length;
  return s.length <= 32 && PHONE_RE.test(s) && digits >= 7 && digits <= 15;
}

/** tel: havolasi uchun: faqat raqamlar va boshidagi "+". */
export const telHref = (p: string) => `tel:${p.trim().startsWith('+') ? '+' : ''}${p.replace(/\D/g, '')}`;
