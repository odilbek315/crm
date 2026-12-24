import React, { useState } from 'react';
import { Link, useNavigate, useSearchParams } from 'react-router-dom';
import { Button } from '../../components/ui/button';
import { Lock, User } from 'lucide-react';
import { api, apiErrorMessage } from '../../lib/api';
import { useAuth } from '../../lib/core/auth/AuthContext';
import { useI18n } from '../../lib/i18n';
import { AuthField, AuthMessage, authButtonClass } from './AuthField';

/** Taklifni qabul qilish: tizimga kirgan bo'lsangiz — bir tugma (email mos bo'lishi shart); yangi bo'lsangiz — ism va parol. */
export default function AcceptInvitePage() {
  const { t } = useI18n();
  const [params] = useSearchParams();
  const token = params.get('token') ?? '';
  const { isAuthenticated, refreshMe } = useAuth();
  const navigate = useNavigate();
  const [name, setName] = useState('');
  const [password, setPassword] = useState('');
  const [error, setError] = useState('');
  const [loginRequired, setLoginRequired] = useState(false);

  const submit = async (e: React.FormEvent) => {
    e.preventDefault();
    setError('');
    try {
      await api.post('/auth/accept-invite', isAuthenticated ? { token } : { token, name, password });
      await refreshMe();
      navigate('/');
    } catch (err: any) {
      const code = err?.response?.data?.code;
      if (code === 'login_required' || code === 'registration_closed') setLoginRequired(true);
      setError(code === 'invite_revoked' ? t('au.inv.revoked') : code === 'registration_closed' ? t('au.inv.closed') : apiErrorMessage(err, t('au.inv.err')));
    }
  };

  return (
    <form onSubmit={submit} className="space-y-6">
      <h2 className="text-3xl font-display font-bold text-white tracking-tight">{t('au.inv.title')}</h2>
      {error && <AuthMessage kind="error">{error}{loginRequired && <> <Link className="underline" to="/auth/login">{t('au.signInShort')}</Link></>}</AuthMessage>}
      {isAuthenticated ? (
        <p className="text-sm text-white/60">{t('au.inv.loggedIn')}</p>
      ) : (
        <>
          <AuthField label={t('au.reg.name')} icon={<User />} required maxLength={100} value={name} onChange={(e) => setName(e.target.value)} />
          <AuthField label={t('au.password10')} icon={<Lock />} type="password" required minLength={10} maxLength={128} autoComplete="new-password" value={password} onChange={(e) => setPassword(e.target.value)} />
        </>
      )}
      <Button type="submit" className={authButtonClass} disabled={!token}><span className="font-semibold">{t('au.inv.accept')}</span></Button>
    </form>
  );
}
