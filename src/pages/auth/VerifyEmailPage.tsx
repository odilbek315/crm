import React, { useEffect, useRef, useState } from 'react';
import { Link, useSearchParams } from 'react-router-dom';
import { api, apiErrorMessage } from '../../lib/api';
import { AuthMessage } from './AuthField';

export default function VerifyEmailPage() {
  const [params] = useSearchParams();
  const [state, setState] = useState<'loading' | 'ok' | 'error'>('loading');
  const [error, setError] = useState('');
  const started = useRef(false);

  useEffect(() => {
    if (started.current) return; // StrictMode'da ikki marta chaqirilmasin: token bir martalik
    started.current = true;
    api.post('/auth/verify-email', { token: params.get('token') ?? '' })
      .then(() => setState('ok'))
      .catch((e) => { setError(apiErrorMessage(e, 'Havola yaroqsiz')); setState('error'); });
  }, [params]);

  return (
    <div className="space-y-4">
      <h2 className="text-3xl font-display font-bold text-white tracking-tight">Emailni tasdiqlash</h2>
      {state === 'loading' && <p className="text-white/60 text-sm">Tekshirilmoqda...</p>}
      {state === 'ok' && <AuthMessage kind="ok">Email tasdiqlandi. Endi tizimga kirishingiz mumkin.</AuthMessage>}
      {state === 'error' && <AuthMessage kind="error">{error}</AuthMessage>}
      <Link to="/auth/login" className="text-sm text-sky-400 hover:text-sky-300">Kirish</Link>
    </div>
  );
}
