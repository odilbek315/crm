import React, { useEffect, useRef, useState } from 'react';
import { Link, useSearchParams } from 'react-router-dom';
import { api, apiErrorMessage } from '../../lib/api';
import { useI18n } from '../../lib/i18n';
import { AuthMessage } from './AuthField';

export default function VerifyEmailPage() {
  const { t } = useI18n();
  const [params] = useSearchParams();
  const [state, setState] = useState<'loading' | 'ok' | 'error'>('loading');
  const [error, setError] = useState('');
  const started = useRef(false);

  useEffect(() => {
    if (started.current) return; // StrictMode'da ikki marta chaqirilmasin: token bir martalik
    started.current = true;
    api.post('/auth/verify-email', { token: params.get('token') ?? '' })
      .then(() => setState('ok'))
      .catch((e) => { setError(apiErrorMessage(e, t('au.ve.err'))); setState('error'); });
    // eslint-disable-next-line react-hooks/exhaustive-deps -- token bir martalik: faqat sahifa ochilganda
  }, [params]);

  return (
    <div className="space-y-4">
      <h2 className="text-3xl font-display font-bold text-white tracking-tight">{t('au.ve.title')}</h2>
      {state === 'loading' && <p className="text-white/60 text-sm">{t('au.checking')}</p>}
      {state === 'ok' && <AuthMessage kind="ok">{t('au.ve.ok')}</AuthMessage>}
      {state === 'error' && <AuthMessage kind="error">{error}</AuthMessage>}
      <Link to="/auth/login" className="text-sm text-sky-400 hover:text-sky-300">{t('au.signInShort')}</Link>
    </div>
  );
}
