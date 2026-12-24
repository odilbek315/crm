import React, { useState } from 'react';
import { useQueryClient } from '@tanstack/react-query';
import type { MyAccess } from '../../frontend/hooks/useOrgAdmin';
import {
  useDataExports, useRequestExport, downloadExport, useDataSettings, useSaveDataSettings, useRequestOrgDeletion,
} from '../../frontend/hooks/useDataRights';
import { saveBlob, formatBytes } from '../../frontend/hooks/useDocuments';
import { useAuth } from '../../lib/core/auth/AuthContext';
import { useI18n } from '../../lib/i18n';
import { formatDateTime } from '../../lib/locale';
import { Section, Notice, inputClass, selectClass, btnPrimary, btnGhost, btnDanger } from './ui';

function ExportSection({ access }: { access: MyAccess }) {
  const { t } = useI18n();
  const allowed = 'org.export' in access.permissions;
  const { data } = useDataExports(allowed);
  const request = useRequestExport();
  const [ok, setOk] = useState<string | null>(null);
  const [dlError, setDlError] = useState<unknown>(null);
  const days = data?.retentionDays ?? 7;
  return (
    <Section title={t('dr.export.title')} hint={t('dr.export.hint', { days })}>
      {!allowed ? <p className="text-sm text-white/50">{t('dr.export.noPerm')}</p> : (
        <>
          <Notice error={request.error ?? dlError} ok={ok} />
          <button type="button" className={btnPrimary} disabled={request.isPending} data-testid="export-request"
            onClick={() => { setOk(null); request.mutate(undefined, { onSuccess: () => setOk(t('dr.export.requested')) }); }}>
            {t('dr.export.request')}
          </button>
          <table className="w-full text-sm" data-testid="export-list"><tbody>
            {(data?.items ?? []).map((x) => (
              <tr key={x.id} className="border-t border-white/5">
                <td className="py-2 pr-2 text-white/60 whitespace-nowrap">{formatDateTime(x.createdAt)}</td>
                <td className="pr-2 text-white/70">{x.requestedBy ?? ''}</td>
                <td className="pr-2 text-white">{t(`dr.export.st.${x.status}`)}</td>
                <td className="pr-2 text-white/50">{x.size ? formatBytes(x.size) : ''}</td>
                <td className="pr-2 text-white/40 text-xs">{x.status === 'ready' && x.expiresAt ? t('dr.export.expires', { date: formatDateTime(x.expiresAt) }) : ''}</td>
                <td className="text-right">
                  {x.status === 'ready' && (
                    <button type="button" className={btnGhost} onClick={async () => {
                      setDlError(null);
                      try { saveBlob(await downloadExport(x.id), `crm-export-${x.createdAt.slice(0, 10)}.zip`); } catch (e) { setDlError(e); }
                    }}>{t('dr.export.download')}</button>
                  )}
                </td>
              </tr>
            ))}
            {data && data.items.length === 0 && <tr><td className="text-white/40 py-2">{t('dr.export.none')}</td></tr>}
          </tbody></table>
        </>
      )}
    </Section>
  );
}

function RetentionSection() {
  const { t } = useI18n();
  const { data } = useDataSettings();
  const save = useSaveDataSettings();
  const [value, setValue] = useState<string | null>(null);
  const [ok, setOk] = useState<string | null>(null);
  if (!data) return null;
  const current = value ?? (data.auditRetentionYears == null ? '' : String(data.auditRetentionYears));
  return (
    <Section title={t('dr.retention.title')} hint={t('dr.retention.hint')}>
      <Notice error={save.error} ok={ok} />
      <div className="flex flex-wrap gap-2 items-center">
        <select className={selectClass} value={current} disabled={!data.isOwner} aria-label={t('dr.retention.title')} data-testid="retention-select"
          onChange={(e) => { setValue(e.target.value); setOk(null); }}>
          <option value="" className="bg-[#0a0a0a]">{t('dr.retention.forever')}</option>
          {data.retentionOptions.map((n) => <option key={n} value={n} className="bg-[#0a0a0a]">{t('dr.retention.years', { n })}</option>)}
        </select>
        {data.isOwner && (
          <button type="button" className={btnPrimary} disabled={save.isPending || value == null}
            onClick={() => save.mutate(current === '' ? null : Number(current), { onSuccess: () => { setOk(t('dr.saved')); setValue(null); } })}>
            {t('dr.save')}
          </button>
        )}
      </div>
      {!data.isOwner && <p className="text-xs text-white/40">{t('dr.retention.ownerOnly')}</p>}
    </Section>
  );
}

function DeleteOrgSection({ access }: { access: MyAccess }) {
  const { t } = useI18n();
  const { user, organizations, activeOrgId, refreshMe } = useAuth();
  const qc = useQueryClient();
  const { data: settings } = useDataSettings();
  const del = useRequestOrgDeletion();
  const [password, setPassword] = useState('');
  const [code, setCode] = useState('');
  const [confirmName, setConfirmName] = useState('');
  const [done, setDone] = useState<string | null>(null);
  const orgName = organizations.find((o) => o.id === activeOrgId)?.name ?? '';
  const days = settings?.deletionGraceDays ?? 30;
  return (
    <Section title={t('dr.del.title')} hint={t('dr.del.hint', { days })}>
      {!access.isOwner ? <p className="text-sm text-white/50">{t('dr.del.ownerOnly')}</p> : done ? <Notice ok={done} /> : (
        <form className="space-y-3" data-testid="org-delete-form" onSubmit={(e) => {
          e.preventDefault();
          del.mutate({ password, code: code || undefined, confirmName }, {
            onSuccess: async (r) => {
              setDone(t('dr.del.done', { date: formatDateTime(r.purgeAfter) }));
              setPassword(''); setCode('');
              await refreshMe();
              qc.invalidateQueries({ queryKey: ['org'] });
              qc.invalidateQueries({ queryKey: ['account', 'org-deletions'] });
            },
          });
        }}>
          <p className="text-xs text-amber-300">{t('dr.del.exportFirst')}</p>
          <Notice error={del.error} />
          <label className="block text-xs text-white/60">
            {t('dr.del.confirmName', { name: orgName })}
            <input className={`${inputClass} w-full mt-1`} value={confirmName} onChange={(e) => setConfirmName(e.target.value)} autoComplete="off" data-testid="org-delete-name" />
          </label>
          <div className="flex flex-wrap gap-2">
            <input type="password" required autoComplete="current-password" placeholder={t('dr.password')} aria-label={t('dr.password')}
              className={inputClass} value={password} onChange={(e) => setPassword(e.target.value)} data-testid="org-delete-password" />
            {user?.mfaEnabled && (
              <input inputMode="numeric" autoComplete="one-time-code" placeholder={t('dr.code')} aria-label={t('dr.code')}
                className={`${inputClass} w-44`} value={code} onChange={(e) => setCode(e.target.value)} />
            )}
          </div>
          <button type="submit" className={btnDanger} data-testid="org-delete-submit"
            disabled={del.isPending || !password || confirmName.trim() !== orgName.trim() || !orgName}>
            {t('dr.del.button')}
          </button>
        </form>
      )}
    </Section>
  );
}

/** Sozlamalar → Ma'lumotlar: to'liq eksport, audit saqlash muddati, korxonani o'chirish. */
export function DataTab({ access }: { access: MyAccess }) {
  return (
    <div className="space-y-6">
      <ExportSection access={access} />
      <RetentionSection />
      <DeleteOrgSection access={access} />
    </div>
  );
}
