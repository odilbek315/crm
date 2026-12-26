import { useAuth } from '../lib/core/auth/AuthContext';
import { useI18n } from '../lib/i18n';
import { Button } from './ui/button';
import { useState } from 'react';
import { PendingOrgDeletions } from './PendingOrgDeletions';
import { CreateOrgModal } from './CreateOrgModal';

/** Joriy korxonaga a'zolik yo'q (chiqarilgan): bo'sh panel o'rniga tushuntirish va boshqa korxonaga o'tish. */
export function NoMembership() {
  const { t } = useI18n();
  const { organizations, activeOrgId, switchOrg, logout } = useAuth();
  const others = organizations.filter((o) => o.id !== activeOrgId);
  const [creating, setCreating] = useState(false);
  return (
    <div role="alert" className="max-w-md mx-auto mt-16 glass-card rounded-2xl p-6 text-center space-y-4">
      <h2 className="text-lg font-bold text-white">{t('nm.title')}</h2>
      <p className="text-sm text-white/60">{t('nm.text')}</p>
      <PendingOrgDeletions />
      <div className="flex flex-col gap-2">
        {others.map((o) => <Button key={o.id} variant="outline" onClick={() => switchOrg(o.id)} className="bg-transparent border-white/10 text-white">{o.name}</Button>)}
        <Button onClick={() => setCreating(true)} className="bg-sky-500 hover:bg-sky-600 text-white">{t('org.new.title')}</Button>
        <Button variant="ghost" onClick={() => logout()} className="text-white/70">{t('nm.logout')}</Button>
      </div>
      {creating && <CreateOrgModal onClose={() => setCreating(false)} />}
    </div>
  );
}
