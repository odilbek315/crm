import React, { useState } from 'react';
import { Link } from 'react-router-dom';
import { Button } from '../../components/ui/button';
import { useAuth } from '../../lib/core/auth/AuthContext';
import { ArrowRight, Mail, Building, User, Lock } from 'lucide-react';
import { AuthField, AuthMessage, authButtonClass } from './AuthField';

export default function RegisterPage() {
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
      await register(name, email, password, orgName);
      setDone(true);
    } catch (err: any) {
      setError(err?.response?.status === 429 ? "Juda ko'p urinish. Birozdan so'ng qayta urinib ko'ring." : err?.response?.data?.title ?? "Ro'yxatdan o'tib bo'lmadi");
    } finally {
      setLoading(false);
    }
  };

  if (done) {
    return (
      <div className="space-y-4">
        <h2 className="text-3xl font-display font-bold text-white tracking-tight">Pochtangizni tekshiring</h2>
        <AuthMessage kind="ok">Agar ma'lumotlar to'g'ri bo'lsa, <b>{email}</b> manziliga tasdiqlash havolasi yuborildi.</AuthMessage>
        <Link to="/auth/login" className="text-sm text-sky-400 hover:text-sky-300">Kirish sahifasiga qaytish</Link>
      </div>
    );
  }

  return (
    <>
      <div className="mb-8">
        <h2 className="text-3xl font-display font-bold text-white tracking-tight glow-text">Hisob yaratish</h2>
        <p className="mt-2 text-sm text-white/60">Yangi korxona yarating: siz uning egasi (Owner) bo'lasiz.</p>
      </div>
      <form onSubmit={handleRegister} className="space-y-5">
        {error && <AuthMessage kind="error">{error}</AuthMessage>}
        <AuthField label="Korxona nomi" icon={<Building />} required maxLength={100} value={orgName} onChange={(e) => setOrgName(e.target.value)} placeholder="Mening kompaniyam" />
        <AuthField label="Ismingiz" icon={<User />} required maxLength={100} autoComplete="name" value={name} onChange={(e) => setName(e.target.value)} placeholder="Alex Thompson" />
        <AuthField label="Elektron Pochta" icon={<Mail />} type="email" required autoComplete="email" value={email} onChange={(e) => setEmail(e.target.value)} placeholder="alex@b2b-crm.uz" />
        <AuthField label="Parol (kamida 10 belgi)" icon={<Lock />} type="password" required minLength={10} maxLength={128} autoComplete="new-password" value={password} onChange={(e) => setPassword(e.target.value)} placeholder="••••••••••" />
        <Button type="submit" className={authButtonClass} disabled={loading}>
          <span className="font-semibold">{loading ? 'Yuborilmoqda...' : "Ro'yxatdan o'tish"}</span>
          <ArrowRight className="size-4" />
        </Button>
      </form>
      <div className="mt-8 text-center text-xs text-white/50">
        Hisobingiz bormi? <Link to="/auth/login" className="font-semibold text-white hover:text-sky-400 transition-colors">Kirish</Link>
      </div>
    </>
  );
}
