import React, { useState } from 'react';
import { Link, useNavigate, useSearchParams } from 'react-router-dom';
import { Button } from '../../components/ui/button';
import { Lock, User } from 'lucide-react';
import { api, apiErrorMessage } from '../../lib/api';
import { useAuth } from '../../lib/core/auth/AuthContext';
import { AuthField, AuthMessage, authButtonClass } from './AuthField';

/** Taklifni qabul qilish: tizimga kirgan bo'lsangiz — bir tugma (email mos bo'lishi shart); yangi bo'lsangiz — ism va parol. */
export default function AcceptInvitePage() {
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
      if (err?.response?.data?.code === 'login_required') setLoginRequired(true);
      setError(apiErrorMessage(err, "Taklifni qabul qilib bo'lmadi"));
    }
  };

  return (
    <form onSubmit={submit} className="space-y-6">
      <h2 className="text-3xl font-display font-bold text-white tracking-tight">Jamoaga taklif</h2>
      {error && <AuthMessage kind="error">{error}{loginRequired && <> <Link className="underline" to="/auth/login">Kirish</Link></>}</AuthMessage>}
      {isAuthenticated ? (
        <p className="text-sm text-white/60">Siz tizimga kirgansiz. Taklif shu hisobingizga qo'shiladi (taklif yuborilgan email bilan mos bo'lishi kerak).</p>
      ) : (
        <>
          <AuthField label="Ismingiz" icon={<User />} required maxLength={100} value={name} onChange={(e) => setName(e.target.value)} />
          <AuthField label="Parol (kamida 10 belgi)" icon={<Lock />} type="password" required minLength={10} maxLength={128} autoComplete="new-password" value={password} onChange={(e) => setPassword(e.target.value)} />
        </>
      )}
      <Button type="submit" className={authButtonClass} disabled={!token}><span className="font-semibold">Qabul qilish</span></Button>
    </form>
  );
}
