import { useState } from 'react';
import { Link, useSearchParams } from 'react-router-dom';
import { api, apiErrorCode } from '../../lib/api';
import { useI18n } from '../../lib/i18n';
import { useAuth } from '../../lib/core/auth/AuthContext';
import { AuthMessage, authButtonClass } from './AuthField';

/**
 * Yangi emailni tasdiqlash. Avtomatik yuborilmaydi — tugma bosilishi shart: pochta xizmatlarining havola tekshiruvchilari
 * (link scanner) sahifani ochganda bir martalik token ishlatilib ketmasin.
 */
export default function ConfirmEmailChangePage() {
  const { t } = useI18n();
  const [params] = useSearchParams();
  const { isAuthenticated, logout } = useAuth();
  const token = params.get('token') ?? '';
  const [state, setState] = useState<'idle' | 'busy' | 'ok' | 'error'>(token ? 'idle' : 'error');
  const [email, setEmail] = useState('');
  const [error, setError] = useState(token ? '' : t('ce.err'));

  const confirm = async () => {
    setState('busy');
    try {
      const r = (await api.post('/auth/email-change/confirm', { token })).data as { email: string };
      setEmail(r.email);
      setState('ok');
      // Server barcha sessiyalarni yopdi: bu brauzerda ham chiqamiz — yangi email bilan qayta kiriladi
      if (isAuthenticated) await logout().catch(() => undefined);
    } catch (e) {
      setError(apiErrorCode(e) === 'email_taken' ? t('ce.taken') : t('ce.err'));
      setState('error');
    }
  };

  return (
    <div className="space-y-4">
      <h2 className="text-3xl font-display font-bold text-white tracking-tight">{t('ce.title')}</h2>
      {(state === 'idle' || state === 'busy') && (
        <>
          <p className="text-white/60 text-sm">{t('ce.text')}</p>
          <button type="button" className={authButtonClass} onClick={confirm} disabled={state === 'busy'} data-testid="confirm-email">
            <span>{state === 'busy' ? t('au.checking') : t('ce.btn')}</span>
          </button>
        </>
      )}
      {state === 'ok' && <AuthMessage kind="ok">{t('ce.ok', { email })}</AuthMessage>}
      {state === 'error' && <AuthMessage kind="error">{error}</AuthMessage>}
      {state === 'error' && isAuthenticated
        ? <Link to="/profile" className="text-sm text-sky-400 hover:text-sky-300">{t('ce.toProfile')}</Link>
        : state !== 'idle' && state !== 'busy' && <Link to="/auth/login" className="text-sm text-sky-400 hover:text-sky-300">{t('au.signInShort')}</Link>}
    </div>
  );
}
