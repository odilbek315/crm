import { useAuth } from './core/auth/AuthContext';
import { useMyAccess } from '../frontend/hooks/useOrgAdmin';
import { useI18n } from './i18n';

/** Korxona valyutasi (istalgan ISO 4217 kodi). Summalar konvertatsiya QILINMAYDI — faqat shu valyutada ko'rsatiladi. */
export function formatMoney(value: number | null | undefined, currency: string, language: string, compact = false): string {
  const v = Number(value ?? 0);
  const locale = language === 'en' ? 'en-US' : 'ru-RU'; // brauzerlarda o'zbekcha pul formati to'liq emas
  const digits: Intl.NumberFormatOptions = compact
    ? { notation: 'compact', maximumFractionDigits: 1 }
    : { minimumFractionDigits: 0, maximumFractionDigits: Number.isInteger(v) ? 0 : 2 };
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
    money: (v: number | null | undefined) => formatMoney(v, currency, language),
    compact: (v: number) => formatMoney(v, currency, language, true),
  };
}
