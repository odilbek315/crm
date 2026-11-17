/** Server qiymatini (masalan, status) tarjima qiladi; kalit topilmasa — qiymatning o'zi. */
export function tv(t: (k: string, p?: Record<string, string | number>) => string, prefix: string, value: string | null | undefined): string {
  if (!value) return '';
  const r = t(prefix + value);
  return r === prefix + value ? value : r;
}
