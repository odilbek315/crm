import React, { useEffect, useState } from 'react';
import { useSearchParams } from 'react-router-dom';
import { Shield, Users, KeyRound, Network, Building, Filter, Palette, CreditCard, Workflow, Bell, Database } from 'lucide-react';
import { AutomationTab } from './settings/AutomationTab';
import { NotificationsTab } from './settings/NotificationsTab';
import { useAuth } from '../lib/core/auth/AuthContext';
import { useMyAccess } from '../frontend/hooks/useOrgAdmin';
import { SecurityTab } from './settings/SecurityTab';
import { MembersTab } from './settings/MembersTab';
import { RolesTab } from './settings/RolesTab';
import { TeamsTab } from './settings/TeamsTab';
import { OrganizationTab } from './settings/OrganizationTab';
import { PipelinesTab } from './settings/PipelinesTab';
import { AppearanceTab } from './settings/AppearanceTab';
import { BillingTab } from './settings/BillingTab';
import { DataTab } from './settings/DataTab';
import { useI18n } from '../lib/i18n';

/** Sozlamalar: faqat haqiqiy (backendga ulangan) bo'limlar. Tugmalar huquqqa qarab ko'rinadi; asosiy tekshiruv serverda. */
export function SettingsPage() {
  const { activeOrgId, organizations } = useAuth();
  const { data: access, isLoading } = useMyAccess(activeOrgId);
  const { t: tr } = useI18n();
  const [params, setParams] = useSearchParams();
  const [tab, setTabState] = useState(params.get('tab') ?? 'security');
  // Bo'lim manzilda ham saqlanadi: ?tab= havolasi har doim ishlaydi, sahifa yangilansa bo'lim saqlanadi
  const setTab = (id: string) => { setTabState(id); setParams((p) => { const n = new URLSearchParams(p); n.set('tab', id); return n; }, { replace: true }); };
  // Sozlamalar ochiq turganda ?tab= havolasi bosilsa (masalan, "Kurs kiritish") — shu bo'limga o'tadi
  const urlTab = params.get('tab');
  useEffect(() => { if (urlTab) setTabState(urlTab); }, [urlTab]);
  const orgName = organizations.find((o) => o.id === activeOrgId)?.name;

  const tabs = [
    { id: 'appearance', label: tr('settings.appearance'), icon: Palette, show: true },
    { id: 'security', label: tr('st.tab.security'), icon: Shield, show: true },
    { id: 'members', label: tr('st.tab.members'), icon: Users, show: !!access && 'members.read' in access.permissions },
    { id: 'roles', label: tr('st.tab.roles'), icon: KeyRound, show: !!access && 'members.read' in access.permissions },
    { id: 'teams', label: tr('st.tab.teams'), icon: Network, show: !!access && 'members.read' in access.permissions },
    { id: 'pipelines', label: tr('st.tab.pipelines'), icon: Filter, show: !!access && 'deals.read' in access.permissions },
    { id: 'org', label: tr('st.tab.org'), icon: Building, show: !!access },
    { id: 'billing', label: tr('st.tab.billing'), icon: CreditCard, show: !!access },
    { id: 'automation', label: tr('st.tab.automation'), icon: Workflow, show: !!access && 'automation.manage' in access.permissions },
    { id: 'notifications', label: tr('st.tab.notifications'), icon: Bell, show: !!access },
    { id: 'data', label: tr('st.tab.data'), icon: Database, show: !!access },
  ].filter((t) => t.show);

  return (
    <div className="space-y-6 max-w-[1200px] mx-auto pb-12">
      <div>
        <h1 className="text-3xl font-display font-bold tracking-tight text-white glow-text">{tr('st.title')}</h1>
        <p className="text-white/60 mt-1 text-sm">{orgName ? tr('st.org', { name: orgName }) : tr('st.noOrg')}</p>
      </div>

      {!activeOrgId && <p className="text-amber-300 text-sm">{tr('st.noOrgWarn')}</p>}
      {access?.mfaBlocked && <p className="text-amber-300 text-sm">{tr('st.mfaBlocked')}</p>}

      <div className="grid grid-cols-1 xl:grid-cols-12 gap-6">
        {/* Telefonda: ixcham tanlash ro'yxati (uzun menyu kontentni pastga surmaydi) */}
        <label className="md:hidden block">
          <span className="sr-only">{tr('st.navAria')}</span>
          <select value={tab} onChange={(e) => setTab(e.target.value)} data-testid="settings-nav-select"
            className="w-full h-11 rounded-xl border border-white/10 bg-black/70 backdrop-blur-xl px-3 text-sm font-medium text-white">
            {tabs.map((t) => <option key={t.id} value={t.id} className="bg-surface">{t.label}</option>)}
          </select>
        </label>
        <nav className="hidden md:flex md:flex-wrap xl:block xl:col-span-3 gap-1 xl:space-y-1 self-start rounded-xl border border-white/10 bg-black/70 backdrop-blur-xl p-2" aria-label={tr('st.navAria')}>
          {tabs.map((t) => (
            <button key={t.id} onClick={() => setTab(t.id)} aria-current={tab === t.id ? 'page' : undefined}
              className={`xl:w-full flex items-center gap-2 xl:gap-3 px-3 py-2 xl:py-2.5 rounded-lg text-sm font-medium transition-all ${tab === t.id ? 'bg-white/10 text-white border border-white/10' : 'text-white/50 border border-transparent hover:bg-white/5 hover:text-white'}`}>
              <t.icon className="size-4" />{t.label}
            </button>
          ))}
        </nav>
        <div className="xl:col-span-9">
          {tab === 'appearance' && <AppearanceTab />}
          {tab === 'security' && <SecurityTab />}
          {isLoading && tab !== 'security' && <p className="text-white/50 text-sm">{tr('c.loading')}</p>}
          {access && !access.mfaBlocked && tab === 'members' && <MembersTab access={access} />}
          {access && !access.mfaBlocked && tab === 'roles' && <RolesTab access={access} />}
          {access && !access.mfaBlocked && tab === 'teams' && <TeamsTab access={access} />}
          {access && !access.mfaBlocked && tab === 'pipelines' && <PipelinesTab access={access} />}
          {access && !access.mfaBlocked && tab === 'org' && <OrganizationTab access={access} />}
          {access && !access.mfaBlocked && tab === 'billing' && <BillingTab />}
          {access && !access.mfaBlocked && tab === 'automation' && <AutomationTab />}
          {access && !access.mfaBlocked && tab === 'notifications' && <NotificationsTab />}
          {access && !access.mfaBlocked && tab === 'data' && <DataTab access={access} />}
        </div>
      </div>
    </div>
  );
}
