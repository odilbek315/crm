import React, { useRef, useState } from 'react';
import { Link, useNavigate, useSearchParams } from 'react-router-dom';
import { useQuery } from '@tanstack/react-query';
import { Button } from '../../components/ui/button';
import { Building2, Lock, User } from 'lucide-react';
import { api, apiErrorMessage } from '../../lib/api';
import { useAuth } from '../../lib/core/auth/AuthContext';
import { useI18n } from '../../lib/i18n';
import { AuthField, AuthMessage, PasswordField, authButtonClass, rules, useFieldErrors } from './AuthField';

type Preview = { orgName: string; email: string; expiresAt: string; hasAccount: boolean };

/**
 * Taklifni qabul qilish. Avval taklif ko'rinishi so'raladi (korxona nomi + yarim yashirin email): foydalanuvchi qayerga va
 * qaysi email bilan qo'shilayotganini ko'radi. Tizimga kirgan bo'lsa — bir tugma (email mos bo'lishi shart);
 * yangi bo'lsa — ism, parol va parolni takrorlash; shu email bilan hisob bor bo'lsa — avval kirish taklif qilinadi.
 */
export default function AcceptInvitePage() {
  const { t } = useI18n();
  const [params] = useSearchParams();
  const token = params.get('token') ?? '';
  const { isAuthenticated, refreshMe, switchOrg } = useAuth();
  const navigate = useNavigate();
  const [name, setName] = useState('');
  const [password, setPassword] = useState('');
  const [confirm, setConfirm] = useState('');
  const [error, setError] = useState('');
  const [loginRequired, setLoginRequired] = useState(false);
  const [loading, setLoading] = useState(false);
  const formRef = useRef<HTMLFormElement>(null);

  const preview = useQuery({
    queryKey: ['invite-preview', token],
    // token so'rov tanasida (URL/log'da emas); preview taklifni ishlatib yubormaydi
    queryFn: async () => (await api.post<Preview>('/auth/invite-preview', { token })).data,
    enabled: !!token, retry: false, staleTime: Infinity, refetchOnWindowFocus: false,
  });
  const needsNewAccount = !isAuthenticated && !preview.data?.hasAccount;

  const { errors, onBlur, validate } = useFieldErrors({
    name: () => (needsNewAccount ? rules.required(t, name) : undefined),
    password: () => (needsNewAccount ? rules.password(t, password) : undefined),
    confirm: () => (needsNewAccount ? rules.confirm(t, confirm, password) : undefined),
  });

  const submit = async (e: React.FormEvent) => {
    e.preventDefault();
    setError('');
    if (!validate(formRef.current)) return;
    setLoading(true);
    try {
      const { data } = await api.post<{ orgId?: string }>('/auth/accept-invite', isAuthenticated ? { token } : { token, name: name.trim(), password });
      // Hisobi bor foydalanuvchi: sessiya eski (yoki hech qaysi) korxonada qoladi — yangi korxonaga o'tkazamiz (UAT 3-raund).
      // Korxona MFA talab qilsa server rad etadi: unda shunchaki holat yangilanadi, korxonani menyudan tanlaydi.
      if (isAuthenticated && data?.orgId) await switchOrg(data.orgId).catch(() => refreshMe());
      else await refreshMe();
      navigate('/');
    } catch (err: any) {
      const code = err?.response?.data?.code;
      if (code === 'login_required' || code === 'registration_closed') setLoginRequired(true);
      setError(code === 'invite_revoked' ? t('au.inv.revoked') : code === 'registration_closed' ? t('au.inv.closed') : apiErrorMessage(err, t('au.inv.err')));
    } finally {
      setLoading(false);
    }
  };

  const invalid = !token || preview.isError;
  const loginLink = <Link className="underline font-semibold" to="/auth/login">{t('au.signInShort')}</Link>;

  return (
    <form ref={formRef} onSubmit={submit} noValidate className="space-y-6" data-testid="accept-invite">
      <h2 className="text-3xl font-display font-bold text-white tracking-tight">{t('au.inv.title')}</h2>
      {preview.isLoading && <p className="text-sm text-white/60">{t('au.checking')}</p>}
      {invalid && <AuthMessage kind="error">{preview.isError ? apiErrorMessage(preview.error) : t('au.ve.err')}</AuthMessage>}
      {preview.data && (
        <div className="rounded-xl border border-sky-500/20 bg-sky-500/10 px-4 py-3 space-y-1" data-testid="invite-preview">
          <p className="flex items-center gap-2 text-sm font-semibold text-white">
            <Building2 className="size-4 text-sky-300 shrink-0" aria-hidden="true" />
            {t('au.inv.for', { org: preview.data.orgName })}
          </p>
          <p className="text-xs text-white/60">{t('au.inv.email', { email: preview.data.email })}</p>
          <p className="text-xs text-white/60">{t('au.inv.ownOrg')}</p>
        </div>
      )}
      {error && <AuthMessage kind="error">{error}{loginRequired && <> {loginLink}</>}</AuthMessage>}
      {preview.data && (isAuthenticated ? (
        <p className="text-sm text-white/60">{t('au.inv.loggedIn')}</p>
      ) : preview.data.hasAccount ? (
        <AuthMessage kind="ok">{t('au.inv.hasAccount')} {loginLink}</AuthMessage>
      ) : (
        <>
          <AuthField label={t('au.reg.name')} icon={<User />} required maxLength={100} autoComplete="name" placeholder={t('au.ph.name')}
            value={name} onChange={(e) => setName(e.target.value)} onBlur={onBlur('name')} error={errors.name} />
          <PasswordField label={t('au.password10')} icon={<Lock />} required minLength={10} maxLength={128} autoComplete="new-password"
            value={password} onChange={(e) => setPassword(e.target.value)} onBlur={onBlur('password')} error={errors.password} />
          <PasswordField label={t('au.confirmPw')} icon={<Lock />} required maxLength={128} autoComplete="new-password"
            value={confirm} onChange={(e) => setConfirm(e.target.value)} onBlur={onBlur('confirm')} error={errors.confirm} />
        </>
      ))}
      {preview.data && (isAuthenticated || !preview.data.hasAccount) && (
        <Button type="submit" className={authButtonClass} disabled={loading}>
          <span className="font-semibold">{loading ? t('au.checking') : t('au.inv.accept')}</span>
        </Button>
      )}
    </form>
  );
}
