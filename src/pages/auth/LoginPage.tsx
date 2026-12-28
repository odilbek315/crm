import React, { useRef, useState } from 'react';
import { Link, Navigate, useNavigate } from 'react-router-dom';
import { Button } from '../../components/ui/button';
import { useAuth } from '../../lib/core/auth/AuthContext';
import { ArrowRight, Mail, Lock, ShieldCheck } from 'lucide-react';
import { useI18n } from '../../lib/i18n';
import { AuthField, AuthMessage, PasswordField, authButtonClass, rules, useFieldErrors } from './AuthField';
import { apiErrorMessage } from '../../lib/api';
import { useAuthConfig } from '../../frontend/hooks/useAuthConfig';

export default function LoginPage() {
  const { t } = useI18n();
  const { data: authCfg } = useAuthConfig();
  const [email, setEmail] = useState('');
  const [password, setPassword] = useState('');
  const [code, setCode] = useState('');
  const [needCode, setNeedCode] = useState(false);
  const [error, setError] = useState('');
  const [loading, setLoading] = useState(false);
  const { login, isAuthenticated, isLoading } = useAuth();
  const navigate = useNavigate();
  const formRef = useRef<HTMLFormElement>(null);
  const { errors, onBlur, validate } = useFieldErrors({
    email: () => (needCode ? undefined : rules.email(t, email)),
    password: () => (needCode ? undefined : rules.required(t, password)),
    code: () => (needCode ? rules.required(t, code) : undefined),
  });

  // Allaqachon kirilgan (masalan, boshqa varaqda kirildi va bu varaq yangilandi) — kirish sahifasida qolib ketmaydi (UAT AA32)
  if (isAuthenticated && !isLoading && !loading) return <Navigate to="/" replace />;

  const handleLogin = async (e: React.FormEvent) => {
    e.preventDefault();
    setError('');
    if (!validate(formRef.current)) return;
    setLoading(true);
    try {
      await login(email, password, needCode ? code : undefined);
      navigate('/');
    } catch (err: any) {
      const data = err?.response?.data;
      if (data?.code === 'mfa_required') { setNeedCode(true); }
      else if (data?.code === 'email_not_verified') setError(t('au.err.unverified'));
      else setError(apiErrorMessage(err, t('au.err.login')));
    } finally {
      setLoading(false);
    }
  };

  return (
    <>
      <div className="mb-8 text-center sm:text-left">
        <h2 className="text-3xl font-display font-bold text-white tracking-tight glow-text">{t('au.welcome')}</h2>
        <p className="mt-2 text-sm text-white/60">
          {needCode ? t('au.login.mfaHint') : t('au.login.hint')}
        </p>
      </div>

      <form ref={formRef} onSubmit={handleLogin} noValidate className="mt-8 space-y-6">
        {error && <AuthMessage kind="error">{error}</AuthMessage>}
        <div className="space-y-4">
          {!needCode ? (
            <>
              <AuthField label={t('au.email')} icon={<Mail />} type="email" autoComplete="email" required
                value={email} onChange={(e) => setEmail(e.target.value)} onBlur={onBlur('email')}
                error={errors.email} placeholder={t('au.ph.email')} />
              <div>
                <PasswordField label={t('au.password')} icon={<Lock />} autoComplete="current-password" required
                  value={password} onChange={(e) => setPassword(e.target.value)} onBlur={onBlur('password')}
                  error={errors.password} />
                <div className="mt-2 text-right">
                  <Link to="/auth/forgot-password" className="text-xs font-medium text-sky-400 hover:text-sky-300 transition-colors">
                    {t('au.forgot')}
                  </Link>
                </div>
              </div>
            </>
          ) : (
            <AuthField label={t('au.mfaCode')} icon={<ShieldCheck />} inputMode="text" autoComplete="one-time-code" required autoFocus
              value={code} onChange={(e) => setCode(e.target.value)} error={errors.code} placeholder="123456" />
          )}
        </div>

        <Button type="submit" className={authButtonClass} disabled={loading}>
          <span className="font-semibold">{loading ? t('au.checking') : needCode ? t('au.confirm') : t('au.signIn')}</span>
          <ArrowRight className="size-4" />
        </Button>
      </form>

      {(authCfg?.registration ?? 'open') === 'open' && (
        <div className="mt-8 text-center text-xs text-white/50">
          {t('au.noAccount')}{' '}
          <Link to="/auth/register" className="font-semibold text-white hover:text-sky-400 transition-colors">{t('au.signUp')}</Link>
        </div>
      )}
    </>
  );
}
