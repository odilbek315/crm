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
