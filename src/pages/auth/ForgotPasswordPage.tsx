import React, { useState } from 'react';
import { Link } from 'react-router-dom';
import { Button } from '../../components/ui/button';
import { ArrowLeft, Mail, RefreshCw } from 'lucide-react';
import { api } from '../../lib/api';
import { AuthField, AuthMessage, authButtonClass } from './AuthField';

export default function ForgotPasswordPage() {
  const [email, setEmail] = useState('');
  const [sent, setSent] = useState(false);
  const [loading, setLoading] = useState(false);

  const submit = async (e: React.FormEvent) => {
    e.preventDefault();
    setLoading(true);
    try { await api.post('/auth/forgot-password', { email }); } catch { /* javob baribir bir xil */ }
    setSent(true);
    setLoading(false);
  };

  return (
    <>
      <div className="mb-8 relative">
        <Link to="/auth/login" className="absolute -top-10 -left-2 p-2 text-white/50 hover:text-white transition-colors"><ArrowLeft className="size-4" /></Link>
        <h2 className="text-3xl font-display font-bold text-white tracking-tight">Parolni tiklash</h2>
        <p className="mt-2 text-sm text-white/50">Parolni tiklash havolasini olish uchun elektron pochtangizni kiriting.</p>
      </div>
      {sent ? (
        <AuthMessage kind="ok">Agar hisob mavjud bo'lsa, tiklash havolasi yuborildi. Havola 1 soat amal qiladi.</AuthMessage>
      ) : (
        <form onSubmit={submit} className="space-y-6">
          <AuthField label="Elektron pochta manzili" icon={<Mail />} type="email" required value={email} onChange={(e) => setEmail(e.target.value)} placeholder="admin@b2b-crm.uz" />
          <Button type="submit" className={authButtonClass} disabled={loading}>
            <span className="font-medium flex items-center"><RefreshCw className="size-4 mr-2" />Tiklash havolasini yuborish</span>
          </Button>
        </form>
      )}
    </>
  );
}
