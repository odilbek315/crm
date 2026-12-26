import React, { useRef, useState } from 'react';
import { Lock, ShieldCheck } from 'lucide-react';
import { AuthField, PasswordField, rules, useFieldErrors } from '../auth/AuthField';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { api, apiErrorCode } from '../../lib/api';
import { useI18n } from '../../lib/i18n';
import { useAuth } from '../../lib/core/auth/AuthContext';
import { useSessions } from '../../frontend/hooks/useOrgAdmin';
import { Section, Notice, inputClass, btnPrimary, btnGhost, btnDanger } from './ui';
import { askConfirm } from '../../components/ui/dialog';
import { useDeleteAccount } from '../../frontend/hooks/useDataRights';
import { PendingOrgDeletions } from '../../components/PendingOrgDeletions';

function MfaSection() {
  const { t: tr } = useI18n();
  const { user, refreshMe } = useAuth();
  const [setup, setSetup] = useState<{ secret: string; otpauthUri: string } | null>(null);
  const [code, setCode] = useState('');
  const [password, setPassword] = useState('');
  const [recovery, setRecovery] = useState<string[] | null>(null);

  const start = useMutation({ mutationFn: async () => (await api.post('/auth/mfa/setup')).data, onSuccess: setSetup });
  const enable = useMutation({
    mutationFn: async () => (await api.post('/auth/mfa/enable', { code })).data,
    onSuccess: async (d) => { setRecovery(d.recoveryCodes); setSetup(null); setCode(''); await refreshMe(); },
  });
  const disable = useMutation({
    mutationFn: async () => api.post('/auth/mfa/disable', { password, code }),
    onSuccess: async () => { setPassword(''); setCode(''); await refreshMe(); },
  });

  return (
    <Section title={tr('sec.mfa')} hint={tr('sec.mfaHint')}>
      <Notice error={start.error ?? enable.error ?? disable.error} />
      {recovery && (
        <div className="rounded-md border border-amber-500/30 bg-amber-500/10 p-3 space-y-2">
          <p className="text-amber-200 text-sm font-medium">{tr('sec.recoveryWarn')}</p>
          <div className="grid grid-cols-2 gap-1 font-mono text-sm text-white">{recovery.map((c) => <span key={c}>{c}</span>)}</div>
          <button className={btnGhost} onClick={() => setRecovery(null)}>{tr('sec.saved')}</button>
        </div>
      )}
      {user?.mfaEnabled ? (
        <div className="space-y-3">
          <p className="text-sm text-emerald-300">{tr('sec.enabled')}</p>
          <div className="flex flex-wrap gap-2 items-center">
            <input className={inputClass} type="password" placeholder={tr('sec.password')} autoComplete="current-password" value={password} onChange={(e) => setPassword(e.target.value)} />
            <input className={inputClass} placeholder={tr('sec.codeOrRecovery')} value={code} onChange={(e) => setCode(e.target.value)} />
            <button className={btnDanger} disabled={!password || !code || disable.isPending} onClick={() => disable.mutate()}>{tr('sec.disable')}</button>
          </div>
        </div>
      ) : setup ? (
        <div className="space-y-3">
          <p className="text-sm text-white/70">{tr('sec.setupHint')}</p>
          <p className="font-mono text-sm text-white break-all bg-black/40 rounded-md p-2 border border-white/10">{setup.secret}</p>
          <div className="flex gap-2">
            <input className={inputClass} inputMode="numeric" maxLength={6} placeholder={tr('sec.code6')} value={code} onChange={(e) => setCode(e.target.value)} />
            <button className={btnPrimary} disabled={code.length !== 6 || enable.isPending} onClick={() => enable.mutate()}>{tr('sec.enable')}</button>
          </div>
        </div>
      ) : (
        <button className={btnPrimary} disabled={start.isPending} onClick={() => start.mutate()}>{tr('sec.setupStart')}</button>
      )}
    </Section>
  );
}

/** Parolni o'zgartirish: joriy parol shart; muvaffaqiyatda boshqa qurilmalar chiqariladi, shu qurilma qoladi. */
function ChangePasswordSection() {
  const { t: tr } = useI18n();
  const qc = useQueryClient();
  const { user } = useAuth();
  const mfa = !!user?.mfaEnabled;
  const [current, setCurrent] = useState('');
  const [code, setCode] = useState('');
  const [next, setNext] = useState('');
  const [confirm, setConfirm] = useState('');
  const [done, setDone] = useState(false);
  const formRef = useRef<HTMLFormElement>(null);
  const { errors, onBlur, validate, reset } = useFieldErrors({
    current: () => rules.required(tr, current),
    code: () => (mfa ? rules.required(tr, code) : undefined),
    next: () => rules.password(tr, next) ?? (next && next === current ? tr('sec.pw.same') : undefined),
    confirm: () => rules.confirm(tr, confirm, next),
  });
  const change = useMutation({
    mutationFn: async () => api.post('/auth/change-password', { currentPassword: current, newPassword: next, ...(mfa ? { code: code.trim() } : {}) }),
    onSuccess: () => {
      setCurrent(''); setCode(''); setNext(''); setConfirm(''); setDone(true); reset();
      void qc.invalidateQueries({ queryKey: ['auth', 'sessions'] });
    },
  });
  const submit = (e: React.FormEvent<HTMLFormElement>) => {
    e.preventDefault();
    setDone(false);
    if (validate(formRef.current)) change.mutate();
  };
  return (
    <Section title={tr('sec.pw.title')} hint={tr('sec.pw.hint')}>
      <Notice error={apiErrorCode(change.error) === 'reauth_failed' ? tr(mfa ? 'sec.pw.wrongCurrentOrCode' : 'sec.pw.wrongCurrent') : change.error} ok={done ? tr('sec.pw.done') : null} />
      <form ref={formRef} onSubmit={submit} noValidate className="grid gap-4 md:grid-cols-3" data-testid="change-password">
        <PasswordField label={tr('au.currentPw')} icon={<Lock />} autoComplete="current-password" required maxLength={128}
          value={current} onChange={(e) => setCurrent(e.target.value)} onBlur={onBlur('current')} error={errors.current} />
        <PasswordField label={tr('au.newPassword10')} icon={<Lock />} autoComplete="new-password" required minLength={10} maxLength={128}
          value={next} onChange={(e) => setNext(e.target.value)} onBlur={onBlur('next')} error={errors.next} />
        <PasswordField label={tr('au.confirmPw')} icon={<Lock />} autoComplete="new-password" required maxLength={128}
          value={confirm} onChange={(e) => setConfirm(e.target.value)} onBlur={onBlur('confirm')} error={errors.confirm} />
        {mfa && (
          <AuthField label={tr('sec.codeOrRecovery')} icon={<ShieldCheck />} autoComplete="one-time-code" required maxLength={64}
            value={code} onChange={(e) => setCode(e.target.value)} onBlur={onBlur('code')} error={errors.code} />
        )}
        <div className="md:col-span-3">
          <button type="submit" className={btnPrimary} disabled={change.isPending}>{change.isPending ? tr('au.checking') : tr('sec.pw.submit')}</button>
        </div>
      </form>
    </Section>
  );
}

function SessionsSection() {
  const { t: tr } = useI18n();
  const qc = useQueryClient();
  const { logout } = useAuth();
  const { data: sessions = [] } = useSessions();
  const revoke = useMutation({ mutationFn: async (id: string) => api.delete(`/auth/sessions/${id}`), onSuccess: () => qc.invalidateQueries({ queryKey: ['auth', 'sessions'] }) });
  const all = useMutation({ mutationFn: async () => api.post('/auth/logout-all'), onSuccess: () => logout() });

  return (
    <Section title={tr('sec.sessions')} hint={tr('sec.sessionsHint')}>
      <Notice error={revoke.error ?? all.error} />
      <ul className="divide-y divide-white/5">
        {sessions.map((s) => (
          <li key={s.id} className="py-2 flex items-center justify-between gap-3">
            <div className="min-w-0">
              <p className="flex items-baseline gap-2 min-w-0 text-sm text-white"><span className="truncate" title={s.device || undefined}>{s.device || tr('sec.unknownDevice')}</span>{s.current && <span className="shrink-0 text-xs text-emerald-300">{tr('sec.thisDevice')}</span>}</p>
              <p className="text-xs text-white/50">{s.ip ?? '—'} · {new Date(s.lastActive).toLocaleString()}</p>
            </div>
            {!s.current && <button className={btnDanger} onClick={() => void askConfirm({ message: tr('sec.revokeConfirm', { name: s.device || tr('sec.unknownDevice') }), danger: true, confirmLabel: tr('sec.revoke') }).then((ok) => ok && revoke.mutate(s.id))}>{tr('sec.revoke')}</button>}
          </li>
        ))}
      </ul>
      <button className={btnGhost} onClick={() => void askConfirm({ message: tr('sec.logoutAllConfirm'), danger: true, confirmLabel: tr('sec.logoutAll') }).then((ok) => ok && all.mutate())}>{tr('sec.logoutAll')}</button>
    </Section>
  );
}

/** O'z hisobini o'chirish (qayta tasdiqlash bilan). Faol korxona egasi avval ownerlikni topshirishi kerak — server tekshiradi. */
function DeleteAccountSection() {
  const { t: tr } = useI18n();
  const { user, logout } = useAuth();
  const del = useDeleteAccount();
  const [password, setPassword] = useState('');
  const [code, setCode] = useState('');
  const [understand, setUnderstand] = useState(false);
  const err = del.error as { response?: { data?: { code?: string; organizations?: string[] } } } | null;
  const ownerOf = err?.response?.data?.code === 'owner_of_org' ? err.response.data.organizations ?? [] : null;
  return (
    <Section title={tr('dr.acc.title')} hint={tr('dr.acc.hint')}>
      {ownerOf ? <Notice error={{ response: { data: { title: tr('dr.acc.owner', { orgs: ownerOf.join(', ') }) } } }} /> : <Notice error={del.error} />}
      <form className="space-y-3" data-testid="account-delete-form" onSubmit={(e) => {
        e.preventDefault();
        del.mutate({ password, code: code || undefined }, { onSuccess: () => { logout().catch(() => undefined); } });
      }}>
        <div className="flex flex-wrap gap-2">
          <input type="password" required autoComplete="current-password" placeholder={tr('dr.password')} aria-label={tr('dr.password')}
            className={inputClass} value={password} onChange={(e) => setPassword(e.target.value)} />
          {user?.mfaEnabled && (
            <input inputMode="numeric" autoComplete="one-time-code" placeholder={tr('dr.code')} aria-label={tr('dr.code')}
              className={`${inputClass} w-44`} value={code} onChange={(e) => setCode(e.target.value)} />
          )}
        </div>
        <label className="flex items-center gap-2 text-sm text-white/70">
          <input type="checkbox" checked={understand} onChange={(e) => setUnderstand(e.target.checked)} />{tr('dr.acc.understand')}
        </label>
        <button type="submit" className={btnDanger} disabled={del.isPending || !password || !understand}>{tr('dr.acc.button')}</button>
      </form>
    </Section>
  );
}

export function SecurityTab() {
  return <div className="space-y-6"><PendingOrgDeletions /><ChangePasswordSection /><MfaSection /><SessionsSection /><DeleteAccountSection /></div>;
}
