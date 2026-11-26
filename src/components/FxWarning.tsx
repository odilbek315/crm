import React from 'react';
import { Link } from 'react-router-dom';
import { AlertTriangle } from 'lucide-react';
import { useCurrencies } from '../frontend/hooks/useCurrencies';
import { useI18n } from '../lib/i18n';

/** Kursi yo'q valyuta jami summalarga kirmaydi — buni foydalanuvchi albatta ko'rishi kerak. */
export function FxWarning() {
  const { t } = useI18n();
  const { data } = useCurrencies();
  if (!data?.missing.length) return null;
  return (
    <div role="alert" className="mb-4 flex items-center gap-3 rounded-lg border border-amber-500/30 bg-amber-500/10 px-4 py-2 text-sm text-amber-200">
      <AlertTriangle className="size-4 shrink-0" />
      <span>{t('fx.missing', { list: data.missing.join(', '), base: data.base })} <Link to="/settings?tab=org" className="underline">{t('fx.openSettings')}</Link></span>
    </div>
  );
}
