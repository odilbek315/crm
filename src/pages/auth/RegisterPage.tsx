import React, { useState } from 'react';
import { Link } from 'react-router-dom';
import { Button } from '../../components/ui/button';
import { useAuth } from '../../lib/core/auth/AuthContext';
import { ArrowRight, Mail, Building, User, Lock } from 'lucide-react';
import { useI18n } from '../../lib/i18n';
import { AuthField, AuthMessage, authButtonClass } from './AuthField';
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
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState('');
  const [done, setDone] = useState(false);
  const { register } = useAuth();

  const handleRegister = async (e: React.FormEvent) => {
    e.preventDefault();
    setLoading(true);
    setError('');
    try {
      await register(name, email, password, orgName, captcha);
      setDone(true);
    } catch (err: any) {
      const code = err?.response?.data?.code;
      if (captchaKey) setCaptchaReset((n) => n + 1); // token bir martalik
      setError(err?.response?.status === 429 ? t('au.err.tooMany')
        : code === 'captcha_required' ? t('au.captcha.err')
        : code === 'registration_closed' ? t('au.reg.closed')
        : code === 'registration_invite' ? t('au.reg.inviteOnly')
        : err?.response?.data?.title ?? t('au.reg.err'));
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
      <form onSubmit={handleRegister} className="space-y-5">
        {error && <AuthMessage kind="error">{error}</AuthMessage>}
        <AuthField label={t('au.reg.org')} icon={<Building />} required maxLength={100} value={orgName} onChange={(e) => setOrgName(e.target.value)} placeholder={t('au.reg.orgPh')} />
        <AuthField label={t('au.reg.name')} icon={<User />} required maxLength={100} autoComplete="name" value={name} onChange={(e) => setName(e.target.value)} placeholder="Alex Thompson" />
        <AuthField label={t('au.email')} icon={<Mail />} type="email" required autoComplete="email" value={email} onChange={(e) => setEmail(e.target.value)} placeholder="alex@b2b-crm.uz" />
        <AuthField label={t('au.password10')} icon={<Lock />} type="password" required minLength={10} maxLength={128} autoComplete="new-password" value={password} onChange={(e) => setPassword(e.target.value)} placeholder="••••••••••" />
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
