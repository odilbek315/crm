import React, { useState } from 'react';
import { api } from '../../lib/api';
import { useI18n } from '../../lib/i18n';
import { useAuth } from '../../lib/core/auth/AuthContext';
import { MyAccess, useMembers, useOrgMutation, useOrgSettings } from '../../frontend/hooks/useOrgAdmin';
import { CurrencySetting } from './CurrencySetting';
import { RatesSetting } from './RatesSetting';
import { StockSetting } from './StockSetting';
import { VatSetting } from './VatSetting';
import { SmsSetting } from './SmsSetting';
import { useRefreshMoney } from '../../frontend/hooks/useCurrencies';
import { Section, Notice, selectClass, inputClass, btnDanger } from './ui';
import { Link } from 'react-router-dom';
import { useAiStatus } from '../../frontend/hooks/useIntegrations';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { RequisitesForm } from '../../components/RequisitesForm';
import { askConfirm } from '../../components/ui/dialog';

/** Sotuvchi rekvizitlari — e-faktura uchun. */
function OrgRequisites({ canEdit }: { canEdit: boolean }) {
  const { t } = useI18n();
  const qc = useQueryClient();
  const { data } = useQuery({ queryKey: ['org', 'requisites'], queryFn: async () => (await api.get('/org/requisites')).data as Record<string, string | null> });
  return (
    <Section title={t('rq.orgTitle')} hint={t('rq.orgHint')}>
      <RequisitesForm fields={['tin', 'legalName', 'legalAddress', 'bankAccount', 'bankMfo', 'vatRegCode', 'director', 'accountant']}
        initial={data ?? {}} canEdit={canEdit}
        onSave={async (b) => { await api.put('/org/requisites', b); await qc.invalidateQueries({ queryKey: ['org', 'requisites'] }); }} />
    </Section>
  );
}

const AI_NAMES: Record<string, string> = { ai_gemini: 'Google Gemini', ai_openai: 'OpenAI', ai_claude: 'Anthropic Claude' };

function AiSource() {
  const { t: tr } = useI18n();
  const { data } = useAiStatus();
  if (!data?.enabled) return null;
  return (
    <p className="pb-2 text-xs text-white/60" data-testid="ai-source">
      {data.source === 'own'
        ? tr('ai.sourceOwn').replace('{name}', AI_NAMES[data.provider ?? ''] ?? data.provider ?? '')
        : tr('ai.sourcePlatform').replace('{n}', String(data.hourlyLimit ?? ''))}{' '}
      <Link to={data.source === 'own' ? `/integrations?provider=${data.provider}` : '/marketplace'} className="text-sky-400 hover:underline">{tr('ai.sourceLink')}</Link>
    </p>
  );
}

function Toggle({ label, hint, checked, disabled, onChange }: { label: string; hint: string; checked: boolean; disabled: boolean; onChange: (v: boolean) => void }) {
  return (
    <label className="flex items-start justify-between gap-4 py-2 cursor-pointer">
      <span><span className="block text-sm text-white">{label}</span><span className="block text-xs text-white/50">{hint}</span></span>
      <input type="checkbox" className="mt-1 size-4 accent-sky-500" checked={checked} disabled={disabled} onChange={(e) => onChange(e.target.checked)} />
    </label>
  );
}

export function OrganizationTab({ access }: { access: MyAccess }) {
  const { t: tr } = useI18n();
  const { activeOrgId, user, refreshMe } = useAuth();
  const { data: settings } = useOrgSettings(activeOrgId);
  const { data: members = [] } = useMembers(activeOrgId);
  const canSettings = 'org.settings' in access.permissions;
  const refreshMoney = useRefreshMoney();
  const patch = useOrgMutation(activeOrgId, async (body: object) => api.patch('/org/settings', body), ['settings', 'access']);
  const [target, setTarget] = useState('');
  const [password, setPassword] = useState('');
  const [code, setCode] = useState('');
  const mfa = !!user?.mfaEnabled;
  const transfer = useOrgMutation(activeOrgId, async () => api.post('/org/transfer-ownership', { userId: target, password, ...(mfa ? { code: code.trim() } : {}) }), ['members', 'access']);
  const leave = useOrgMutation(activeOrgId, async () => api.post('/org/leave'), []);

  return (
    <div className="space-y-6">
      {canSettings && <Section title={tr('org.settings')}>
        <Notice error={patch.error} />
        {settings && (
          <div className="divide-y divide-white/5">
            <Toggle label={tr('org.mfa')} hint={tr('org.mfaHint')}
              checked={settings.mfaRequired} disabled={!canSettings} onChange={(v) => patch.mutate({ mfaRequired: v })} />
            <Toggle label={tr('org.crossTasks')} hint={tr('org.crossTasksHint')}
              checked={settings.crossOrgTasksEnabled} disabled={!canSettings} onChange={(v) => patch.mutate({ crossOrgTasksEnabled: v })} />
            <Toggle label={tr('org.teamChildren')} hint={tr('org.teamChildrenHint')}
              checked={settings.teamScopeIncludesChildren} disabled={!canSettings} onChange={(v) => patch.mutate({ teamScopeIncludesChildren: v })} />
            <Toggle label={tr('org.ai')} hint={tr('org.aiHint')}
              checked={settings.aiEnabled} disabled={!canSettings} onChange={(v) => patch.mutate({ aiEnabled: v })} />
            <AiSource />
            <Toggle label={tr('org.emails')} hint={tr('org.emailsHint')}
              checked={settings.notificationEmails} disabled={!canSettings} onChange={(v) => patch.mutate({ notificationEmails: v })} />
            <CurrencySetting value={settings.currency} disabled={!canSettings} onChange={(v) => patch.mutate({ currency: v }, { onSuccess: refreshMoney })} />
            <VatSetting mode={settings.vatMode} rate={settings.vatRate} disabled={!canSettings} onChange={(b) => patch.mutate(b)} />
            <Toggle label={tr('fx.cbu')} hint={tr('fx.cbuHint')}
              checked={settings.cbuRates} disabled={!canSettings} onChange={(v) => patch.mutate({ cbuRates: v })} />
            <SmsSetting settings={settings} disabled={!canSettings} onChange={(b) => patch.mutate(b)} />
          </div>
        )}
      </Section>}

      {settings && <RatesSetting canEdit={canSettings} />}
      {settings && <StockSetting canEdit={canSettings} />}
      {settings && <OrgRequisites canEdit={canSettings} />}

      {access.isOwner ? (
        <Section title={tr('org.transfer')} hint={tr('org.transferHint')}>
          <Notice error={transfer.error} />
          <div className="flex flex-wrap gap-2">
            <select className={selectClass} value={target} onChange={(e) => setTarget(e.target.value)}>
              <option value="">{tr('org.pickMember')}</option>
              {members.filter((m) => m.userId !== user?.id).map((m) => <option key={m.userId} value={m.userId}>{m.name} ({m.email})</option>)}
            </select>
            <input className={inputClass} type="password" placeholder={tr('org.yourPassword')} autoComplete="current-password" value={password} onChange={(e) => setPassword(e.target.value)} aria-label={tr('org.yourPassword')} data-testid="transfer-password" />
            {mfa && (
              <input className={`${inputClass} w-44`} inputMode="numeric" autoComplete="one-time-code" placeholder={tr('dr.code')} aria-label={tr('dr.code')}
                value={code} onChange={(e) => setCode(e.target.value)} data-testid="transfer-code" />
            )}
            <button className={btnDanger} disabled={!target || !password || (mfa && !code.trim()) || transfer.isPending}
              onClick={() => void askConfirm({ message: tr('org.transferConfirm'), danger: true }).then((ok) => ok && transfer.mutate(undefined as never, { onSuccess: () => { setPassword(''); setCode(''); refreshMe(); } }))}>{tr('org.transferBtn')}</button>
          </div>
        </Section>
      ) : (
        <Section title={tr('org.leave')}>
          <Notice error={leave.error} />
          <button className={btnDanger} onClick={() => void askConfirm({ message: tr('org.leaveConfirm'), danger: true }).then((ok) => ok && leave.mutate(undefined as never, { onSuccess: () => refreshMe() }))}>{tr('org.leaveBtn')}</button>
        </Section>
      )}
    </div>
  );
}
