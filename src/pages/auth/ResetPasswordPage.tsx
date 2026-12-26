import React, { useRef, useState } from 'react';
import { Link, useSearchParams } from 'react-router-dom';
import { Button } from '../../components/ui/button';
import { Lock } from 'lucide-react';
import { api, apiErrorMessage } from '../../lib/api';
import { useI18n } from '../../lib/i18n';
import { AuthMessage, PasswordField, authButtonClass, rules, useFieldErrors } from './AuthField';

export default function ResetPasswordPage() {
  const { t } = useI18n();
  const [params] = useSearchParams();
  const token = params.get('token') ?? '';
  const [password, setPassword] = useState('');
  const [confirm, setConfirm] = useState('');
  const [state, setState] = useState<'idle' | 'done'>('idle');
  const [error, setError] = useState('');
  const [loading, setLoading] = useState(false);
  const formRef = useRef<HTMLFormElement>(null);
  const { errors, onBlur, validate } = useFieldErrors({
    password: () => rules.password(t, password),
    confirm: () => rules.confirm(t, confirm, password),
  });

  const submit = async (e: React.FormEvent) => {
    e.preventDefault();
    setError('');
    if (!validate(formRef.current)) return;
    setLoading(true);
    try { await api.post('/auth/reset-password', { token, password }); setState('done'); }
    catch (err) { setError(apiErrorMessage(err, t('au.rp.err'))); }
    finally { setLoading(false); }
  };

  if (state === 'done') {
    return (
      <div className="space-y-4">
        <AuthMessage kind="ok">{t('au.rp.done')}</AuthMessage>
        <Link to="/auth/login" className="text-sm text-sky-400 hover:text-sky-300">{t('au.signInShort')}</Link>
      </div>
    );
  }
  return (
    <form ref={formRef} onSubmit={submit} noValidate className="space-y-6">
      <h2 className="text-3xl font-display font-bold text-white tracking-tight">{t('au.rp.title')}</h2>
      {!token && <AuthMessage kind="error">{t('au.ve.err')}</AuthMessage>}
      {error && <AuthMessage kind="error">{error}</AuthMessage>}
      <PasswordField label={t('au.newPassword10')} icon={<Lock />} required minLength={10} maxLength={128} autoComplete="new-password"
        value={password} onChange={(e) => setPassword(e.target.value)} onBlur={onBlur('password')} error={errors.password} />
      <PasswordField label={t('au.confirmPw')} icon={<Lock />} required maxLength={128} autoComplete="new-password"
        value={confirm} onChange={(e) => setConfirm(e.target.value)} onBlur={onBlur('confirm')} error={errors.confirm} />
      <Button type="submit" className={authButtonClass} disabled={!token || loading}><span className="font-semibold">{loading ? t('au.checking') : t('au.save')}</span></Button>
    </form>
  );
}
