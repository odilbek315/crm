import React, { useRef, useState } from 'react';
import { Link } from 'react-router-dom';
import { Button } from '../../components/ui/button';
import { useAuth } from '../../lib/core/auth/AuthContext';
import { ArrowRight, Mail, Building, User, Lock } from 'lucide-react';
import { useI18n } from '../../lib/i18n';
import { AuthField, AuthMessage, PasswordField, authButtonClass, rules, useFieldErrors } from './AuthField';
import { apiErrorMessage } from '../../lib/api';
import { useAuthConfig } from '../../frontend/hooks/useAuthConfig';
import { Turnstile } from '../../components/Turnstile';

export default function RegisterPage() {
  const { t, language } = useI18n();
  const { data: cfg } = useAuthConfig();
  const captchaKey = cfg?.captcha?.register ? cfg.captcha.siteKey : null;
  const [captcha, setCaptcha] = useState<string | null>(null);
  const [captchaReset, setCaptchaReset] = useState(0);
  const [orgName, setOrgName] = useState('');
  const [name, setName] = useState('');
  const [email, setEmail] = useState('');
  const [password, setPassword] = useState('');
  const [confirm, setConfirm] = useState('');
  const formRef = useRef<HTMLFormElement>(null);
  const { errors, onBlur, validate } = useFieldErrors({
    org: () => rules.required(t, orgName),
    name: () => rules.required(t, name),
    email: () => rules.email(t, email),
    password: () => rules.password(t, password),
    confirm: () => rules.confirm(t, confirm, password),
  });
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState('');
  const [done, setDone] = useState(false);
  const { register } = useAuth();

  const handleRegister = async (e: React.FormEvent) => {
    e.preventDefault();
    setError('');
    if (!validate(formRef.current)) return;
    setLoading(true);
    try {
      await register(name.trim(), email.trim(), password, orgName.trim(), captcha);
      setDone(true);
    } catch (err: any) {
      const code = err?.response?.data?.code;
      if (captchaKey) setCaptchaReset((n) => n + 1); // token bir martalik
      setError(code === 'captcha_required' ? t('au.captcha.err')
        : code === 'registration_closed' ? t('au.reg.closed')
        : code === 'registration_invite' ? t('au.reg.inviteOnly')
        : apiErrorMessage(err, t('au.reg.err')));
    } finally {
      setLoading(false);
    }
  };

  if (done) {
    return (
      <div className="space-y-4">
        <h2 className="text-3xl font-display font-bold text-white tracking-tight">{t('au.reg.checkMail')}</h2>
        <AuthMessage kind="ok">{t('au.reg.sent', { email })}</AuthMessage>
        <Link to="/auth/login" className="text-sm text-sky-400 hover:text-sky-300">{t('au.backToLogin')}</Link>
      </div>
    );
  }

  if (cfg && cfg.registration !== 'open') {
    return (
      <div className="space-y-4" data-testid="registration-unavailable">
        <h2 className="text-3xl font-display font-bold text-white tracking-tight">{t('au.reg.title')}</h2>
        <AuthMessage kind="error">{cfg.registration === 'invite' ? t('au.reg.inviteOnly') : t('au.reg.closed')}</AuthMessage>
        <Link to="/auth/login" className="text-sm text-sky-400 hover:text-sky-300">{t('au.backToLogin')}</Link>
      </div>
    );
  }

  return (
    <>
      <div className="mb-8">
        <h2 className="text-3xl font-display font-bold text-white tracking-tight glow-text">{t('au.reg.title')}</h2>
        <p className="mt-2 text-sm text-white/60">{t('au.reg.hint')}</p>
      </div>
      <form ref={formRef} onSubmit={handleRegister} noValidate className="space-y-5">
        {error && <AuthMessage kind="error">{error}</AuthMessage>}
        <AuthField label={t('au.reg.org')} icon={<Building />} required maxLength={100} autoComplete="organization" value={orgName}
          onChange={(e) => setOrgName(e.target.value)} onBlur={onBlur('org')} error={errors.org} placeholder={t('au.reg.orgPh')} />
        <AuthField label={t('au.reg.name')} icon={<User />} required maxLength={100} autoComplete="name" value={name}
          onChange={(e) => setName(e.target.value)} onBlur={onBlur('name')} error={errors.name} placeholder={t('au.ph.name')} />
        <AuthField label={t('au.email')} icon={<Mail />} type="email" required maxLength={254} autoComplete="email" value={email}
          onChange={(e) => setEmail(e.target.value)} onBlur={onBlur('email')} error={errors.email} placeholder={t('au.ph.email')} />
        <PasswordField label={t('au.password10')} icon={<Lock />} required minLength={10} maxLength={128} autoComplete="new-password" value={password}
          onChange={(e) => setPassword(e.target.value)} onBlur={onBlur('password')} error={errors.password} />
        <PasswordField label={t('au.confirmPw')} icon={<Lock />} required maxLength={128} autoComplete="new-password" value={confirm}
          onChange={(e) => setConfirm(e.target.value)} onBlur={onBlur('confirm')} error={errors.confirm} />
        {captchaKey && <Turnstile siteKey={captchaKey} onToken={setCaptcha} resetKey={captchaReset} language={language} />}
        <Button type="submit" className={authButtonClass} disabled={loading || (!!captchaKey && !captcha)}>
          <span className="font-semibold">{loading ? t('au.reg.sending') : t('au.signUp')}</span>
          <ArrowRight className="size-4" />
        </Button>
      </form>
      <div className="mt-8 text-center text-xs text-white/50">
        {t('au.haveAccount')} <Link to="/auth/login" className="font-semibold text-white hover:text-sky-400 transition-colors">{t('au.signInShort')}</Link>
      </div>
    </>
  );
}
