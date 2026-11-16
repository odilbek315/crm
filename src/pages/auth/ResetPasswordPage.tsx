import React, { useState } from 'react';
import { Link, useSearchParams } from 'react-router-dom';
import { Button } from '../../components/ui/button';
import { Lock } from 'lucide-react';
import { api, apiErrorMessage } from '../../lib/api';
import { AuthField, AuthMessage, authButtonClass } from './AuthField';

export default function ResetPasswordPage() {
  const [params] = useSearchParams();
  const token = params.get('token') ?? '';
  const [password, setPassword] = useState('');
  const [state, setState] = useState<'idle' | 'done'>('idle');
  const [error, setError] = useState('');

  const submit = async (e: React.FormEvent) => {
    e.preventDefault();
    setError('');
    try { await api.post('/auth/reset-password', { token, password }); setState('done'); }
    catch (err) { setError(apiErrorMessage(err, "Parolni o'zgartirib bo'lmadi")); }
  };

  if (state === 'done') {
    return (
      <div className="space-y-4">
        <AuthMessage kind="ok">Parol o'zgartirildi. Xavfsizlik uchun barcha qurilmalardan chiqarildingiz.</AuthMessage>
        <Link to="/auth/login" className="text-sm text-sky-400 hover:text-sky-300">Kirish</Link>
      </div>
    );
  }
  return (
    <form onSubmit={submit} className="space-y-6">
      <h2 className="text-3xl font-display font-bold text-white tracking-tight">Yangi parol</h2>
      {error && <AuthMessage kind="error">{error}</AuthMessage>}
      <AuthField label="Yangi parol (kamida 10 belgi)" icon={<Lock />} type="password" required minLength={10} maxLength={128} autoComplete="new-password" value={password} onChange={(e) => setPassword(e.target.value)} />
      <Button type="submit" className={authButtonClass} disabled={!token}><span className="font-semibold">Saqlash</span></Button>
    </form>
  );
}
