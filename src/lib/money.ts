import { useAuth } from './core/auth/AuthContext';
import { useMyAccess } from '../frontend/hooks/useOrgAdmin';
import { useI18n } from './i18n';

/** Valyutaning kasr xonalari (KWD: 3, JPY: 0). */
function fractionDigits(currency: string): number {
  try { return new Intl.NumberFormat('en', { style: 'currency', currency }).resolvedOptions().maximumFractionDigits ?? 2; } catch { return 2; }
}

/** Summani berilgan valyutada ko'rsatadi (konvertatsiya qilmaydi — u serverda). */
/** O'zbekcha qisqa yozuv (brauzerlarda uz uchun compact notation yo'q, ru-RU esa "тыс." beradi). */
const UZ_UNITS: Record<string, [number, string][]> = {
  uz: [[1e12, 'trln'], [1e9, 'mlrd'], [1e6, 'mln'], [1e3, 'ming']],
  'uz-Cyrl': [[1e12, 'трлн'], [1e9, 'млрд'], [1e6, 'млн'], [1e3, 'минг']],
};

function uzCompact(v: number, language: string): string | null {
  const units = UZ_UNITS[language];
  if (!units) return null;
  const abs = Math.abs(v);
  for (const [n, unit] of units) {
    if (abs >= n) return `${new Intl.NumberFormat('ru-RU', { maximumFractionDigits: 1 }).format(v / n)} ${unit}`;
  }
  return new Intl.NumberFormat('ru-RU', { maximumFractionDigits: 1 }).format(v);
}

export function formatMoney(value: number | null | undefined, currency: string, language: string, compact = false): string {
  const v = Number(value ?? 0);
  if (compact) {
    const short = uzCompact(v, language);
    if (short !== null) {
      if (currency === 'UZS') return `${short} ${language === 'uz-Cyrl' ? 'сўм' : "so'm"}`;
      let symbol = currency;
      try {
        symbol = new Intl.NumberFormat('en-US', { style: 'currency', currency, currencyDisplay: 'narrowSymbol' })
          .formatToParts(0).find((p) => p.type === 'currency')?.value ?? currency;
      } catch { /* noma'lum kod — o'zi qoladi */ }
      return `${short} ${symbol}`;
    }
  }
  const locale = language === 'en' ? 'en-US' : 'ru-RU'; // brauzerlarda o'zbekcha pul formati to'liq emas
  const digits: Intl.NumberFormatOptions = compact
    ? { notation: 'compact', maximumFractionDigits: 1 }
    : { minimumFractionDigits: 0, maximumFractionDigits: Number.isInteger(v) ? 0 : fractionDigits(currency) };
  // So'm: "UZS" kodi o'rniga tanish nom
  if (currency === 'UZS') {
    const unit = { uz: "so'm", 'uz-Cyrl': 'сўм', ru: 'сум', en: 'UZS' }[language] ?? "so'm";
    return `${new Intl.NumberFormat(locale, digits).format(v)} ${unit}`;
  }
  try {
    return new Intl.NumberFormat(locale, { style: 'currency', currency, currencyDisplay: 'narrowSymbol', ...digits }).format(v);
  } catch {
    return `${new Intl.NumberFormat(locale, digits).format(v)} ${currency}`;
  }
}

export function useMoney() {
  const { activeOrgId } = useAuth();
  const { language } = useI18n();
  const currency = useMyAccess(activeOrgId).data?.currency ?? 'USD';
  return {
    currency,
    /** code berilmasa asosiy valyuta (jami summalar), yozuv summasi uchun yozuvning valyutasi. */
    money: (v: number | null | undefined, code?: string | null) => formatMoney(v, code || currency, language),
    compact: (v: number) => formatMoney(v, currency, language, true),
  };
}
