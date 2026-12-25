import React from 'react';
import { Link } from 'react-router-dom';
import { PhoneIncoming, PhoneOutgoing } from 'lucide-react';
import { useI18n } from '../lib/i18n';
import { useActiveCalls, useTelephonyStatus } from '../frontend/hooks/useTelephony';

/** Kiruvchi/chiquvchi qo'ng'iroq kartasi: kim qo'ng'iroq qilyapti (mijoz/lid) va uning kartasiga havola. */
export function CallPopup() {
  const { t } = useI18n();
  const status = useTelephonyStatus();
  const on = !!status.data?.enabled && !!status.data?.ext;
  const { data: calls = [] } = useActiveCalls(on);
  if (!on || calls.length === 0) return null;
  return (
    <div className="fixed bottom-20 right-4 z-50 space-y-2 w-[min(20rem,calc(100vw-2rem))]" aria-live="polite">
      {calls.slice(0, 3).map((c) => {
        const Icon = c.direction === 'in' ? PhoneIncoming : PhoneOutgoing;
        const href = c.customerId ? `/customers/${c.customerId}` : c.leadId ? `/leads/${c.leadId}` : null;
        const who = c.customerName ?? c.leadName;
        return (
          <div key={c.id} role="status" data-testid="call-popup"
            className="rounded-xl border border-emerald-500/30 bg-black/90 backdrop-blur-xl p-4 shadow-[0_0_25px_rgba(16,185,129,0.25)]">
            <div className="flex items-center gap-2 text-xs text-emerald-300">
              <Icon className={`size-4 ${c.status === 'ringing' ? 'animate-pulse' : ''}`} />
              {t(c.direction === 'in' ? 'tel.incoming' : 'tel.outgoing')} · {t(`tel.st.${c.status}`)}
            </div>
            <p className="mt-1 text-lg font-semibold text-white font-mono">{c.clientNumber ?? '—'}</p>
            {who && href && <Link to={href} className="text-sm text-sky-300 hover:underline">{who}</Link>}
            {!who && <p className="text-sm text-white/50">{t('tel.unknown')}</p>}
            {c.leadCreated && <p className="mt-1 text-xs text-amber-300">{t('tel.newLead')}</p>}
            {c.customerId && <p className="mt-1 text-xs text-white/50">{t('tel.customer')}</p>}
          </div>
        );
      })}
    </div>
  );
}
