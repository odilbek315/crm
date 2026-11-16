import React, { useState } from 'react';
import { Shield, Users, KeyRound, Network, Building, Filter, Palette } from 'lucide-react';
import { useAuth } from '../lib/core/auth/AuthContext';
import { useMyAccess } from '../frontend/hooks/useOrgAdmin';
import { SecurityTab } from './settings/SecurityTab';
import { MembersTab } from './settings/MembersTab';
import { RolesTab } from './settings/RolesTab';
import { TeamsTab } from './settings/TeamsTab';
import { OrganizationTab } from './settings/OrganizationTab';
import { PipelinesTab } from './settings/PipelinesTab';
import { AppearanceTab } from './settings/AppearanceTab';
import { useI18n } from '../lib/i18n';

/** Sozlamalar: faqat haqiqiy (backendga ulangan) bo'limlar. Tugmalar huquqqa qarab ko'rinadi; asosiy tekshiruv serverda. */
export function SettingsPage() {
  const { activeOrgId, organizations } = useAuth();
  const { data: access, isLoading } = useMyAccess(activeOrgId);
  const { t: tr } = useI18n();
  const [tab, setTab] = useState('security');
  const orgName = organizations.find((o) => o.id === activeOrgId)?.name;

  const tabs = [
    { id: 'appearance', label: tr('settings.appearance'), icon: Palette, show: true },
    { id: 'security', label: 'Xavfsizlik', icon: Shield, show: true },
    { id: 'members', label: "A'zolar", icon: Users, show: !!access && 'members.read' in access.permissions },
    { id: 'roles', label: 'Rollar', icon: KeyRound, show: !!access && 'members.read' in access.permissions },
    { id: 'teams', label: 'Jamoalar', icon: Network, show: !!access && 'members.read' in access.permissions },
    { id: 'pipelines', label: 'Savdo varonkalari', icon: Filter, show: !!access && 'deals.read' in access.permissions },
    { id: 'org', label: 'Korxona', icon: Building, show: !!access },
  ].filter((t) => t.show);

  return (
    <div className="space-y-6 max-w-[1200px] mx-auto pb-12">
      <div>
        <h1 className="text-3xl font-display font-bold tracking-tight text-white glow-text">Sozlamalar</h1>
        <p className="text-white/60 mt-1 text-sm">{orgName ? `Korxona: ${orgName}` : 'Korxona tanlanmagan'}</p>
      </div>

      {!activeOrgId && <p className="text-amber-300 text-sm">Hozir hech bir korxonaga kirilmagan. Korxonani yuqoridagi almashtirgichdan tanlang.</p>}
      {access?.mfaBlocked && <p className="text-amber-300 text-sm">Bu korxona ikki bosqichli kirishni talab qiladi. «Xavfsizlik» bo'limida uni yoqing, shundan so'ng korxona ma'lumotlari ochiladi.</p>}

      <div className="grid grid-cols-1 xl:grid-cols-12 gap-6">
        <nav className="xl:col-span-3 space-y-1 self-start rounded-xl border border-white/10 bg-black/70 backdrop-blur-xl p-2" aria-label="Sozlamalar bo'limlari">
          {tabs.map((t) => (
            <button key={t.id} onClick={() => setTab(t.id)}
              className={`w-full flex items-center gap-3 px-3 py-2.5 rounded-lg text-sm font-medium transition-all ${tab === t.id ? 'bg-white/10 text-white border border-white/10' : 'text-white/50 hover:bg-white/5 hover:text-white'}`}>
              <t.icon className="size-4" />{t.label}
            </button>
          ))}
        </nav>
        <div className="xl:col-span-9">
          {tab === 'appearance' && <AppearanceTab />}
          {tab === 'security' && <SecurityTab />}
          {isLoading && tab !== 'security' && <p className="text-white/50 text-sm">Yuklanmoqda…</p>}
          {access && !access.mfaBlocked && tab === 'members' && <MembersTab access={access} />}
          {access && !access.mfaBlocked && tab === 'roles' && <RolesTab access={access} />}
          {access && !access.mfaBlocked && tab === 'teams' && <TeamsTab access={access} />}
          {access && !access.mfaBlocked && tab === 'pipelines' && <PipelinesTab access={access} />}
          {access && !access.mfaBlocked && tab === 'org' && <OrganizationTab access={access} />}
        </div>
      </div>
    </div>
  );
}
