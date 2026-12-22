import React, { useState } from 'react';
import { Link } from 'react-router-dom';
import { Button } from '../../components/ui/button';
import { ArrowLeft, Mail, RefreshCw } from 'lucide-react';
import { api } from '../../lib/api';
import { useI18n } from '../../lib/i18n';
import { AuthField, AuthMessage, authButtonClass } from './AuthField';
import { useAuthConfig } from '../../frontend/hooks/useAuthConfig';
import { Turnstile } from '../../components/Turnstile';

export default function ForgotPasswordPage() {
  const { t, language } = useI18n();
  const { data: cfg } = useAuthConfig();
  const captchaKey = cfg?.captcha?.forgotPassword ? cfg.captcha.siteKey : null;
  const [captcha, setCaptcha] = useState<string | null>(null);
  const [captchaReset, setCaptchaReset] = useState(0);
  const [email, setEmail] = useState('');
  const [sent, setSent] = useState(false);
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState('');

  const submit = async (e: React.FormEvent) => {
    e.preventDefault();
    setLoading(true);
    setError('');
    try {
      await api.post('/auth/forgot-password', { email, ...(captcha ? { captchaToken: captcha } : {}) });
      setSent(true);
    } catch (err: any) {
      // Javob email mavjudligiga bog'liq emas; faqat CAPTCHA xatosi ko'rsatiladi
      if (err?.response?.data?.code === 'captcha_required') { setError(t('au.captcha.err')); setCaptchaReset((n) => n + 1); }
      else if (err?.response?.status === 429) setError(t('au.err.tooMany'));
      else setSent(true);
    }
    setLoading(false);
  };

  return (
    <>
      <div className="mb-8 relative">
        <Link to="/auth/login" className="absolute -top-10 -left-2 p-2 text-white/50 hover:text-white transition-colors"><ArrowLeft className="size-4" /></Link>
        <h2 className="text-3xl font-display font-bold text-white tracking-tight">{t('au.fp.title')}</h2>
        <p className="mt-2 text-sm text-white/50">{t('au.fp.hint')}</p>
      </div>
      {sent ? (
        <AuthMessage kind="ok">{t('au.fp.sent')}</AuthMessage>
      ) : (
        <form onSubmit={submit} className="space-y-6">
          {error && <AuthMessage kind="error">{error}</AuthMessage>}
          <AuthField label={t('au.emailAddr')} icon={<Mail />} type="email" required value={email} onChange={(e) => setEmail(e.target.value)} placeholder="admin@b2b-crm.uz" />
          {captchaKey && <Turnstile siteKey={captchaKey} onToken={setCaptcha} resetKey={captchaReset} language={language} />}
          <Button type="submit" className={authButtonClass} disabled={loading || (!!captchaKey && !captcha)}>
            <span className="font-medium flex items-center"><RefreshCw className="size-4 mr-2" />{t('au.fp.send')}</span>
          </Button>
        </form>
      )}
    </>
  );
}
