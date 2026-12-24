import React, { useState } from 'react';
import { useQueryClient } from '@tanstack/react-query';
import { usePendingOrgDeletions, useCancelOrgDeletion } from '../frontend/hooks/useDataRights';
import { useAuth } from '../lib/core/auth/AuthContext';
import { useI18n } from '../lib/i18n';
import { formatDateTime } from '../lib/locale';
import { Notice, inputClass, btnPrimary } from '../pages/settings/ui';

/**
 * O'chirishga qo'yilgan korxonalar (faqat Owner ko'radi): kutish muddati ichida parol (+2FA) bilan bekor qilish.
 * Korxona o'chirilayotganda unga kirib bo'lmaydi, shuning uchun bu blok a'zolik/xavfsizlik sahifalarida ko'rsatiladi.
 */
export function PendingOrgDeletions() {
  const { t } = useI18n();
  const { user, refreshMe } = useAuth();
  const { data = [] } = usePendingOrgDeletions();
  const cancel = useCancelOrgDeletion();
  const qc = useQueryClient();
  const [pick, setPick] = useState<string | null>(null);
  const [password, setPassword] = useState('');
  const [code, setCode] = useState('');
  const [ok, setOk] = useState<string | null>(null);
  if (data.length === 0 && !ok) return null;
  return (
    <div className="rounded-xl border border-amber-500/30 bg-amber-500/5 p-4 space-y-3 text-left" data-testid="pending-org-deletions">
      <h3 className="text-amber-200 font-semibold text-sm">{t('dr.pending.title')}</h3>
      <Notice error={cancel.error} ok={ok} />
      {data.map((o) => (
        <div key={o.id} className="space-y-2">
          <p className="text-sm text-white/80">{t('dr.pending.item', { name: o.name, date: formatDateTime(o.purgeAfter) })}</p>
          {pick === o.id ? (
            <form className="flex flex-wrap gap-2 items-center" onSubmit={(e) => {
              e.preventDefault(); setOk(null);
              cancel.mutate({ orgId: o.id, password, code }, {
                onSuccess: async () => { setOk(t('dr.pending.canceled')); setPick(null); setPassword(''); setCode(''); await refreshMe(); qc.invalidateQueries({ queryKey: ['org'] }); },
              });
            }}>
              <input type="password" required autoComplete="current-password" placeholder={t('dr.password')} aria-label={t('dr.password')}
                className={inputClass} value={password} onChange={(e) => setPassword(e.target.value)} />
              {user?.mfaEnabled && (
                <input inputMode="numeric" autoComplete="one-time-code" placeholder={t('dr.code')} aria-label={t('dr.code')}
                  className={`${inputClass} w-44`} value={code} onChange={(e) => setCode(e.target.value)} />
              )}
              <button type="submit" className={btnPrimary} disabled={cancel.isPending || !password}>{t('dr.pending.cancel')}</button>
            </form>
          ) : (
            <button type="button" className={btnPrimary} onClick={() => { setPick(o.id); setOk(null); }}>{t('dr.pending.cancel')}</button>
          )}
        </div>
      ))}
    </div>
  );
}
