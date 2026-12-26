/** Ilova tiliga mos sana/son formati: `toLocale*String()` locale berilmasa, tanlangan til ishlatiladi.
 *  Kodning ko'p joyida locale ko'rsatilmaydi, shuning uchun bitta joyda moslab qo'yildi. */
const MAP: Record<string, string> = { uz: 'uz', 'uz-Cyrl': 'uz-Cyrl', ru: 'ru', en: 'en-GB' };
let current = 'uz';
let patched = false;

export const appLocale = () => MAP[current] ?? 'uz';

export function setAppLocale(lang: string) {
  current = lang;
  if (patched) return;
  patched = true;
  for (const name of ['toLocaleString', 'toLocaleDateString', 'toLocaleTimeString'] as const) {
    const orig = Date.prototype[name] as (l?: Intl.LocalesArgument, o?: Intl.DateTimeFormatOptions) => string;
    (Date.prototype as any)[name] = function (this: Date, l?: Intl.LocalesArgument, o?: Intl.DateTimeFormatOptions) { return orig.call(this, l ?? appLocale(), o); };
  }
  const origNum = Number.prototype.toLocaleString;
  Number.prototype.toLocaleString = function (this: number, l?: Intl.LocalesArgument, o?: Intl.NumberFormatOptions) { return origNum.call(this, l ?? appLocale(), o); };
}

/** Sana-vaqtni ilova tilida qisqa ko'rinishda. */
export const formatDateTime = (iso: string | null | undefined) => (iso ? new Date(iso).toLocaleString(undefined, { dateStyle: 'short', timeStyle: 'short' }) : '—');
/** Faqat sana. "YYYY-MM-DD" mahalliy sana sifatida o'qiladi (UTC emas) — vaqt mintaqasi tufayli bir kun siljimaydi. */
export const formatDate = (iso: string | null | undefined) => {
  if (!iso) return '—';
  const m = /^(\d{4})-(\d{2})-(\d{2})$/.exec(iso);
  const d = m ? new Date(Number(m[1]), Number(m[2]) - 1, Number(m[3])) : new Date(iso);
  return Number.isNaN(d.getTime()) ? '—' : d.toLocaleDateString(undefined, { dateStyle: 'short' });
};
