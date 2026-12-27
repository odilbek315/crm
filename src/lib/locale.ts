/** Ilova tiliga mos sana/son formati: `toLocale*String()` locale berilmasa, tanlangan til ishlatiladi.
 *  Kodning ko'p joyida locale ko'rsatilmaydi, shuning uchun bitta joyda moslab qo'yildi. */
const MAP: Record<string, string> = { uz: 'uz', 'uz-Cyrl': 'uz-Cyrl', ru: 'ru', en: 'en-GB' };
let current = 'uz';
let patched = false;

export const appLocale = () => MAP[current] ?? 'uz';
/** Sonlar uchun: Chrome'ning "uz" ma'lumotlari sonni inglizcha (1,500,000.5) beradi; o'zbek me'yori — bo'shliq va vergul (1 500 000,5), ruscha bilan bir xil. */
const NUM: Record<string, string> = { uz: 'ru', 'uz-Cyrl': 'ru', ru: 'ru', en: 'en-GB' };
export const numberLocale = () => NUM[current] ?? 'ru';

/** Raqamli sana hamma tilda kk.oo.yyyy ko'rinishida (sana maydoni bilan bir xil): "15/01/2027" → "15.01.2027". */
export const dotted = (s: string) => s
  .replace(/\b(\d{2})\/(\d{2})\/(\d{4})\b/g, '$1.$2.$3')
  .replace(/\b(\d{4})-(\d{2})-(\d{2})\b/g, '$3.$2.$1'); // Chrome "uz": 2027-01-15
// Intl'ga tayanilmaydi: Chrome'ning "uz" ma'lumotlari raqamli sanani "2027-01-15" ko'rinishida beradi.
const pad = (n: number) => String(n).padStart(2, '0');
const dmy = (d: Date) => `${pad(d.getDate())}.${pad(d.getMonth() + 1)}.${d.getFullYear()}`;
const hm = (d: Date) => `${pad(d.getHours())}:${pad(d.getMinutes())}`;

export function setAppLocale(lang: string) {
  current = lang;
  if (patched) return;
  patched = true;
  for (const name of ['toLocaleString', 'toLocaleDateString', 'toLocaleTimeString'] as const) {
    const orig = Date.prototype[name] as (l?: Intl.LocalesArgument, o?: Intl.DateTimeFormatOptions) => string;
    (Date.prototype as any)[name] = function (this: Date, l?: Intl.LocalesArgument, o?: Intl.DateTimeFormatOptions) {
      // Til ham, parametr ham berilmagan (eng ko'p uchraydigan holat) — kk.oo.yyyy[, HH:mm]
      if (l === undefined && o === undefined && name !== 'toLocaleTimeString' && !Number.isNaN(this.getTime())) {
        return name === 'toLocaleDateString' ? dmy(this) : `${dmy(this)}, ${hm(this)}`;
      }
      const out = orig.call(this, l ?? appLocale(), o);
      return l === undefined ? dotted(out) : out;
    };
  }
  const origNum = Number.prototype.toLocaleString;
  Number.prototype.toLocaleString = function (this: number, l?: Intl.LocalesArgument, o?: Intl.NumberFormatOptions) { return origNum.call(this, l ?? numberLocale(), o); };
}

/** Sana-vaqtni ilova tilida qisqa ko'rinishda. */
export const formatDateTime = (iso: string | null | undefined) => {
  const d = iso ? new Date(iso) : null;
  return d && !Number.isNaN(d.getTime()) ? `${dmy(d)}, ${hm(d)}` : '—';
};
/** Faqat sana. "YYYY-MM-DD" mahalliy sana sifatida o'qiladi (UTC emas) — vaqt mintaqasi tufayli bir kun siljimaydi. */
export const formatDate = (iso: string | null | undefined) => {
  if (!iso) return '—';
  const m = /^(\d{4})-(\d{2})-(\d{2})$/.exec(iso);
  const d = m ? new Date(Number(m[1]), Number(m[2]) - 1, Number(m[3])) : new Date(iso);
  return Number.isNaN(d.getTime()) ? '—' : dmy(d);
};
