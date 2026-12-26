import { useState } from 'react';
import { Link, useLocation } from 'react-router-dom';
import { AlertTriangle, X } from 'lucide-react';
import { useCurrencies } from '../frontend/hooks/useCurrencies';
import { useI18n } from '../lib/i18n';
import { useAuth } from '../lib/core/auth/AuthContext';

/** Summa (jami) ko'rsatiladigan sahifalar — ogohlantirish faqat shu yerda kerak. */
const MONEY_ROUTES = [/^\/$/, /^\/analytics/, /^\/sales/, /^\/deals\//, /^\/customers/, /^\/leads/, /^\/lead-sources/, /^\/finance/, /^\/reports/, /^\/warehouse/, /^\/approvals/];
export const isMoneyRoute = (path: string) => MONEY_ROUTES.some((r) => r.test(path));

const KEY = 'crm-fx-dismissed';

/**
 * Kursi yo'q valyuta jami summalarga kirmaydi — buni foydalanuvchi ko'rishi kerak.
 * Yopilsa, shu sessiya davomida shu valyutalar ro'yxati uchun qayta chiqmaydi (yangi valyuta qo'shilsa — yana chiqadi).
 */
export function FxWarning() {
  const { t } = useI18n();
  const { pathname } = useLocation();
  const { data } = useCurrencies();
  const { activeOrgId } = useAuth();
  const list = data?.missing.join(', ') ?? '';
  const stamp = `${activeOrgId ?? ''}|${list}`; // korxona bo'yicha alohida
  const [dismissed, setDismissed] = useState<string | null>(() => { try { return sessionStorage.getItem(KEY); } catch { return null; } });
  if (!data?.missing.length || !isMoneyRoute(pathname) || dismissed === stamp) return null;
  const dismiss = () => { try { sessionStorage.setItem(KEY, stamp); } catch { /* saqlab bo'lmasa ham yopiladi */ } setDismissed(stamp); };
  return (
    <div role="alert" data-testid="fx-warning" className="mb-4 flex items-start sm:items-center gap-3 rounded-lg border border-amber-500/30 bg-surface bg-[linear-gradient(rgb(245_158_11/0.14),rgb(245_158_11/0.14))] px-3 sm:px-4 py-2 text-sm text-amber-200">
      <AlertTriangle className="size-4 shrink-0 mt-0.5 sm:mt-0" />
      <span className="flex-1 min-w-0">{t('fx.missing', { list, base: data.base })} <Link to="/settings?tab=org" className="underline whitespace-nowrap">{t('fx.openSettings')}</Link></span>
      <button type="button" onClick={dismiss} aria-label={t('fx.dismiss')} title={t('fx.dismiss')} data-testid="fx-dismiss"
        className="shrink-0 -m-1 p-1 rounded hover:bg-amber-500/20 focus:outline-none focus-visible:ring-2 focus-visible:ring-amber-400">
        <X className="size-4" />
      </button>
    </div>
  );
}
