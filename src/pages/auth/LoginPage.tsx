import React, { useState } from 'react';
import { Link, useNavigate } from 'react-router-dom';
import { Button } from '../../components/ui/button';
import { useAuth } from '../../lib/core/auth/AuthContext';
import { ArrowRight, Mail, Lock, ShieldCheck } from 'lucide-react';
import { AuthField, AuthMessage, authButtonClass } from './AuthField';

export default function LoginPage() {
  const [email, setEmail] = useState('');
  const [password, setPassword] = useState('');
  const [code, setCode] = useState('');
  const [needCode, setNeedCode] = useState(false);
  const [error, setError] = useState('');
  const [loading, setLoading] = useState(false);
  const { login } = useAuth();
  const navigate = useNavigate();

  const handleLogin = async (e: React.FormEvent) => {
    e.preventDefault();
    setLoading(true);
    setError('');
    try {
      await login(email, password, needCode ? code : undefined);
      navigate('/');
    } catch (err: any) {
      const data = err?.response?.data;
      if (data?.code === 'mfa_required') { setNeedCode(true); }
      else if (data?.code === 'email_not_verified') setError('Emailingiz tasdiqlanmagan. Pochtangizdagi havolani oching.');
      else if (err?.response?.status === 429) setError("Juda ko'p urinish. Birozdan so'ng qayta urinib ko'ring.");
      else setError(data?.title ?? 'Kirib bo\'lmadi');
    } finally {
      setLoading(false);
    }
  };

  return (
    <>
      <div className="mb-8 text-center sm:text-left">
        <h2 className="text-3xl font-display font-bold text-white tracking-tight glow-text">Xush kelibsiz</h2>
        <p className="mt-2 text-sm text-white/60">
          {needCode ? 'Autentifikator ilovasidagi 6 xonali kodni yoki tiklash kodingizni kiriting.' : 'Tizimga kirish uchun elektron pochta va parolingizni kiriting.'}
        </p>
      </div>

      <form onSubmit={handleLogin} className="mt-8 space-y-6">
        {error && <AuthMessage kind="error">{error}</AuthMessage>}
        <div className="space-y-4">
          {!needCode ? (
            <>
              <AuthField label="Elektron Pochta" icon={<Mail />} type="email" autoComplete="email" required
                value={email} onChange={(e) => setEmail(e.target.value)} placeholder="alex@b2b-crm.uz" />
              <div>
                <AuthField label="Parol" icon={<Lock />} type="password" autoComplete="current-password" required
                  value={password} onChange={(e) => setPassword(e.target.value)} placeholder="••••••••••" />
                <div className="mt-2 text-right">
                  <Link to="/auth/forgot-password" className="text-xs font-medium text-sky-400 hover:text-sky-300 transition-colors">
                    Parolni unutdingizmi?
                  </Link>
                </div>
              </div>
            </>
          ) : (
            <AuthField label="Ikki bosqichli kod" icon={<ShieldCheck />} inputMode="text" autoComplete="one-time-code" required autoFocus
              value={code} onChange={(e) => setCode(e.target.value)} placeholder="123456" />
          )}
        </div>

        <Button type="submit" className={authButtonClass} disabled={loading}>
          <span className="font-semibold">{loading ? 'Tekshirilmoqda...' : needCode ? 'Tasdiqlash' : 'Tizimga kirish'}</span>
          <ArrowRight className="size-4" />
        </Button>
      </form>

      <div className="mt-8 text-center text-xs text-white/50">
        Hisobingiz yo'qmi?{' '}
        <Link to="/auth/register" className="font-semibold text-white hover:text-sky-400 transition-colors">Ro'yxatdan o'tish</Link>
      </div>
    </>
  );
}
