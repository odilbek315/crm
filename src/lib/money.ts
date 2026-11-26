import { useAuth } from './core/auth/AuthContext';
import { useMyAccess } from '../frontend/hooks/useOrgAdmin';
import { useI18n } from './i18n';

/** Valyutaning kasr xonalari (KWD: 3, JPY: 0). */
function fractionDigits(currency: string): number {
  try { return new Intl.NumberFormat('en', { style: 'currency', currency }).resolvedOptions().maximumFractionDigits ?? 2; } catch { return 2; }
}

/** Summani berilgan valyutada ko'rsatadi (konvertatsiya qilmaydi — u serverda). */
export function formatMoney(value: number | null | undefined, currency: string, language: string, compact = false): string {
  const v = Number(value ?? 0);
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
