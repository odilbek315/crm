import React, { useState } from 'react';
import { Link, useSearchParams } from 'react-router-dom';
import { Button } from '../../components/ui/button';
import { Lock } from 'lucide-react';
import { api, apiErrorMessage } from '../../lib/api';
import { useI18n } from '../../lib/i18n';
import { AuthField, AuthMessage, authButtonClass } from './AuthField';

export default function ResetPasswordPage() {
  const { t } = useI18n();
  const [params] = useSearchParams();
  const token = params.get('token') ?? '';
  const [password, setPassword] = useState('');
  const [state, setState] = useState<'idle' | 'done'>('idle');
  const [error, setError] = useState('');

  const submit = async (e: React.FormEvent) => {
    e.preventDefault();
    setError('');
    try { await api.post('/auth/reset-password', { token, password }); setState('done'); }
    catch (err) { setError(apiErrorMessage(err, t('au.rp.err'))); }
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
    <form onSubmit={submit} className="space-y-6">
      <h2 className="text-3xl font-display font-bold text-white tracking-tight">{t('au.rp.title')}</h2>
      {error && <AuthMessage kind="error">{error}</AuthMessage>}
      <AuthField label={t('au.newPassword10')} icon={<Lock />} type="password" required minLength={10} maxLength={128} autoComplete="new-password" value={password} onChange={(e) => setPassword(e.target.value)} />
      <Button type="submit" className={authButtonClass} disabled={!token}><span className="font-semibold">{t('au.save')}</span></Button>
    </form>
  );
}
