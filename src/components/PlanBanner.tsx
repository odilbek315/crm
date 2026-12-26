import React from 'react';
import { Link } from 'react-router-dom';
import { Clock } from 'lucide-react';
import { daysLeft, useBilling } from '../frontend/hooks/useBilling';
import { useI18n } from '../lib/i18n';

/** Sinov muddati oxirlab qolganda yoki tugaganda ko'rinadi. */
export function PlanBanner() {
  const { t } = useI18n();
  const { data } = useBilling();
  if (!data) return null;
  const p = data.plan;
  const days = daysLeft(p.trialEndsAt);
  if (!(p.status === 'expired' || (p.status === 'trial' && days <= 7))) return null;
  return (
    <div role="status" data-testid="plan-banner" className="mb-4 flex items-center gap-3 rounded-lg border border-sky-500/30 bg-surface bg-[linear-gradient(rgb(14_165_233/0.14),rgb(14_165_233/0.14))] px-4 py-2 text-sm text-sky-100">
      <Clock className="size-4 shrink-0" />
      <span>
        {p.status === 'expired' ? t('bl.bannerExpired', { plan: p.name }) : t('bl.bannerTrial', { days: String(days) })}{' '}
        <Link to="/settings?tab=billing" className="underline">{t('bl.open')}</Link>
      </span>
    </div>
  );
}
