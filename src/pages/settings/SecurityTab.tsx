import React, { useState } from 'react';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { api } from '../../lib/api';
import { useAuth } from '../../lib/core/auth/AuthContext';
import { useSessions } from '../../frontend/hooks/useOrgAdmin';
import { Section, Notice, inputClass, btnPrimary, btnGhost, btnDanger } from './ui';

function MfaSection() {
  const { user, refreshMe } = useAuth();
  const [setup, setSetup] = useState<{ secret: string; otpauthUri: string } | null>(null);
  const [code, setCode] = useState('');
  const [password, setPassword] = useState('');
  const [recovery, setRecovery] = useState<string[] | null>(null);

  const start = useMutation({ mutationFn: async () => (await api.post('/auth/mfa/setup')).data, onSuccess: setSetup });
  const enable = useMutation({
    mutationFn: async () => (await api.post('/auth/mfa/enable', { code })).data,
    onSuccess: async (d) => { setRecovery(d.recoveryCodes); setSetup(null); setCode(''); await refreshMe(); },
  });
  const disable = useMutation({
    mutationFn: async () => api.post('/auth/mfa/disable', { password, code }),
    onSuccess: async () => { setPassword(''); setCode(''); await refreshMe(); },
  });

  return (
    <Section title="Ikki bosqichli kirish (TOTP)" hint="Google Authenticator, Authy yoki 1Password kabi ilova bilan. Korxona uni majburiy qilishi mumkin.">
      <Notice error={start.error ?? enable.error ?? disable.error} />
      {recovery && (
        <div className="rounded-md border border-amber-500/30 bg-amber-500/10 p-3 space-y-2">
          <p className="text-amber-200 text-sm font-medium">Tiklash kodlarini hozir saqlang: ular qayta ko'rsatilmaydi. Har biri bir marta ishlaydi.</p>
          <div className="grid grid-cols-2 gap-1 font-mono text-sm text-white">{recovery.map((c) => <span key={c}>{c}</span>)}</div>
          <button className={btnGhost} onClick={() => setRecovery(null)}>Saqladim</button>
        </div>
      )}
      {user?.mfaEnabled ? (
        <div className="space-y-3">
          <p className="text-sm text-emerald-300">Yoqilgan.</p>
          <div className="flex flex-wrap gap-2 items-center">
            <input className={inputClass} type="password" placeholder="Parol" autoComplete="current-password" value={password} onChange={(e) => setPassword(e.target.value)} />
            <input className={inputClass} placeholder="Kod yoki tiklash kodi" value={code} onChange={(e) => setCode(e.target.value)} />
            <button className={btnDanger} disabled={!password || !code || disable.isPending} onClick={() => disable.mutate()}>O'chirish</button>
          </div>
        </div>
      ) : setup ? (
        <div className="space-y-3">
          <p className="text-sm text-white/70">Ilovada «kalit kiritish» orqali quyidagi kalitni qo'shing (yoki QR o'rniga <span className="font-mono">otpauth</span> havolasidan foydalaning):</p>
          <p className="font-mono text-sm text-white break-all bg-black/40 rounded-md p-2 border border-white/10">{setup.secret}</p>
          <div className="flex gap-2">
            <input className={inputClass} inputMode="numeric" maxLength={6} placeholder="6 xonali kod" value={code} onChange={(e) => setCode(e.target.value)} />
            <button className={btnPrimary} disabled={code.length !== 6 || enable.isPending} onClick={() => enable.mutate()}>Yoqish</button>
          </div>
        </div>
      ) : (
        <button className={btnPrimary} disabled={start.isPending} onClick={() => start.mutate()}>Sozlashni boshlash</button>
      )}
    </Section>
  );
}

function SessionsSection() {
  const qc = useQueryClient();
  const { logout } = useAuth();
  const { data: sessions = [] } = useSessions();
  const revoke = useMutation({ mutationFn: async (id: string) => api.delete(`/auth/sessions/${id}`), onSuccess: () => qc.invalidateQueries({ queryKey: ['auth', 'sessions'] }) });
  const all = useMutation({ mutationFn: async () => api.post('/auth/logout-all'), onSuccess: () => logout() });

  return (
    <Section title="Faol sessiyalar" hint="Tanimagan qurilmani bekor qiling. Parol o'zgarganda barcha sessiyalar avtomatik yopiladi.">
      <Notice error={revoke.error ?? all.error} />
      <ul className="divide-y divide-white/5">
        {sessions.map((s) => (
          <li key={s.id} className="py-2 flex items-center justify-between gap-3">
            <div className="min-w-0">
              <p className="text-sm text-white truncate">{s.device || 'Noma\'lum qurilma'} {s.current && <span className="ml-2 text-xs text-emerald-300">(shu qurilma)</span>}</p>
              <p className="text-xs text-white/50">{s.ip ?? '—'} · {new Date(s.lastActive).toLocaleString()}</p>
            </div>
            {!s.current && <button className={btnDanger} onClick={() => revoke.mutate(s.id)}>Bekor qilish</button>}
          </li>
        ))}
      </ul>
      <button className={btnGhost} onClick={() => all.mutate()}>Barcha qurilmalardan chiqish</button>
    </Section>
  );
}

export function SecurityTab() {
  return <div className="space-y-6"><MfaSection /><SessionsSection /></div>;
}
