import React, { useState, useRef, useEffect } from 'react';
import { NoMembership } from '../NoMembership';
import { NoAccess } from '../PageNotice';
import { useMyAccess } from '../../frontend/hooks/useOrgAdmin';
import { NavLink, Outlet, useLocation, useNavigate } from 'react-router-dom';
import { useAuth } from '../../lib/core/auth/AuthContext';
import { useTenant } from '../../lib/core/tenant/TenantContext';
import { CreateOrgModal } from '../CreateOrgModal';
import { FxWarning } from '../FxWarning';
import { PlanBanner } from '../PlanBanner';
import { CallPopup } from '../CallPopup';
import { AiChatWidget } from '../ai/AiChatWidget';
import { 
  Home,
  Users, 
  Briefcase, 
  CheckSquare, 
  BarChart2,
  MessageSquare,
  Settings,
  Bell,
  Search,
  Menu,
  X,
  ChevronDown,
  Moon,
  Sun,
  Target,
  Radar,
  PhoneCall,
  FileText,
  PieChart,
  Box,
  Wallet,
  LogOut,
  User as UserIcon,
  Activity,
  GitBranch,
  Shield,
  CheckCircle,
  Command,
  Plus,
  Building,
  Sparkles,
  Presentation,
  HeartPulse,
  BookOpen,
  Store,
  Code,
  Blocks,
  BarChart3,
  Server,
  Network,
  Lightbulb,
  Bot,
  Heart,
  Globe,
  Plug,
  Code2 } from 'lucide-react';
import { usePlatformMe } from '../../frontend/hooks/usePlatform';
import { Avatar } from '../Avatar';
import { roleKeyLabel } from '../../lib/i18n-util';
import { cn } from '../../lib/utils';
import { comingSoon } from '../../lib/comingSoon';
import { Button } from '../ui/button';
import { Input } from '../ui/input';
import { useQuery } from '@tanstack/react-query';
import { api } from '../../lib/api';
import { languages, useI18n, type Language } from '../../lib/i18n';
import { useTheme } from '../../lib/theme';
import { useMarkNotifications, useNotifications } from '../../frontend/hooks/useNotifications';

// Tayyor bo'lmagan bo'limlar pastda alohida, yig'iladigan "Tez orada" ro'yxatida (lib/comingSoon.ts).
const navGroups = [
  {
    titleKey: 'nav.group.executive',
    items: [
      { icon: Home, labelKey: 'nav.dashboard', href: '/' },
      { icon: BarChart3, labelKey: 'nav.analytics', href: '/analytics' },
    ]
  },
  {
    titleKey: 'nav.group.intelligence',
    items: [
      { icon: Activity, labelKey: 'nav.activity', href: '/activity' },
      { icon: MessageSquare, labelKey: 'nav.chat', href: '/chat' },
      { icon: CheckCircle, labelKey: 'nav.approvals', href: '/approvals' },
      { icon: Sparkles, labelKey: 'nav.ai', href: '/ai' },
    ]
  },
  {
    titleKey: 'nav.group.core',
    items: [
      { icon: Target, labelKey: 'nav.leads', href: '/leads' },
      { icon: Radar, labelKey: 'nav.leadSources', href: '/lead-sources' },
      { icon: PhoneCall, labelKey: 'nav.calls', href: '/calls' },
      { icon: Users, labelKey: 'nav.customers', href: '/customers' },
      { icon: Briefcase, labelKey: 'nav.sales', href: '/sales' },
      { icon: CheckSquare, labelKey: 'nav.tasks', href: '/tasks' },
      { icon: Users, labelKey: 'nav.hr', href: '/hr' },
      { icon: Box, labelKey: 'nav.warehouse', href: '/warehouse' },
      { icon: Wallet, labelKey: 'nav.finance', href: '/finance' },
      { icon: FileText, labelKey: 'nav.documents', href: '/documents' },
    ]
  },
  {
    titleKey: 'nav.group.ecosystem',
    items: [
      { icon: Store, labelKey: 'nav.marketplace', href: '/marketplace' },
      { icon: Plug, labelKey: 'nav.integrations', href: '/integrations' },
      { icon: Code2, labelKey: 'nav.developer', href: '/developer' },
      { icon: Settings, labelKey: 'nav.settings', href: '/settings' },
    ]
  },
  {
    titleKey: 'nav.group.infrastructure',
    items: [
      { icon: Shield, labelKey: 'nav.audit', href: '/audit' },
    ]
  }
];

// Sahifa → o'qish huquqi. Panel va Hisobotlar bu yerda yo'q: ular huquqqa qarab qisman ko'rinadi.
const PAGE_PERMISSION: Record<string, string> = {
  leads: 'leads.read', 'lead-sources': 'leads.read', calls: 'calls.read', customers: 'customers.read', sales: 'deals.read', deals: 'deals.read', tasks: 'tasks.read',
  hr: 'employees.read', warehouse: 'products.read', finance: 'invoices.read', documents: 'documents.read',
  approvals: 'approvals.read', analytics: 'analytics.read', audit: 'audit.read', activity: 'audit.read', chat: 'chat.use',
  integrations: 'integrations.manage', developer: 'integrations.manage',
};

/** Tor ekran (telefon) — yon menyu drawer bo'lib ishlaydi. */
function useIsMobile(query = '(max-width: 767px)') {
  const [m, setM] = useState(() => typeof window !== 'undefined' && window.matchMedia?.(query).matches);
  useEffect(() => {
    const mq = window.matchMedia(query);
    const on = () => setM(mq.matches);
    on(); mq.addEventListener('change', on);
    return () => mq.removeEventListener('change', on);
  }, [query]);
  return m;
}

export function DashboardLayout() {
  const { user, logout, activeOrgId } = useAuth();
  const access = useMyAccess(activeOrgId);
  const { data: platformMe } = usePlatformMe();
  // A'zolik yo'q: faol korxona 403 qaytardi (chiqarilgan) yoki foydalanuvchida birorta korxona qolmagan
  const removed = (!!user && !activeOrgId) || (access.error as { response?: { status?: number } } | null)?.response?.status === 403;
  const section = useLocation().pathname.split('/')[1] ?? '';
  const required = PAGE_PERMISSION[section];
  const denied = !!required && !!access.data && !(required in access.data.permissions);
  // Menyuda faqat ochish huquqi bor bo'limlar; huquqlar yuklanguncha ruxsat talab qiladiganlari yashirin (yopiq bo'lim bir lahza ham ko'rinmasin)
  const canOpen = (href: string) => {
    const p = PAGE_PERMISSION[href.split('/')[1] ?? ''];
    return !p || (!!access.data && p in access.data.permissions);
  };
  const { currentTenant, availableTenants, setCurrentTenant } = useTenant();
  const { language, setLanguage, t } = useI18n();
  const { setPrefs, resolved } = useTheme();

  // Keng ekran: yon menyu yig'iladi (holat saqlanadi). Tor ekran (<768px): chapdan chiqadigan menyu (drawer).
  const isMobile = useIsMobile();
  const [collapsed, setCollapsed] = useState(() => localStorage.getItem('crm-sidebar-collapsed') === '1');
  const [drawerOpen, setDrawerOpen] = useState(false);
  const sidebarOpen = isMobile ? true : !collapsed;
  const [mobileSearch, setMobileSearch] = useState(false);
  const searchInputRef = useRef<HTMLInputElement>(null);
  const location = useLocation();
  const [showNotifications, setShowNotifications] = useState(false);
  const [showProfile, setShowProfile] = useState(false);
  const [creatingOrg, setCreatingOrg] = useState(false);
  const [showSearch, setShowSearch] = useState(false);
  const [showLanguage, setShowLanguage] = useState(false);
  const [showSoon, setShowSoon] = useState(false);
  const [searchQuery, setSearchQuery] = useState('');
  
  const bellRef = useRef<HTMLDivElement>(null);
  const profileRef = useRef<HTMLDivElement>(null);
  const searchRef = useRef<HTMLDivElement>(null);
  const languageRef = useRef<HTMLDivElement>(null);

  const navigate = useNavigate();

  useEffect(() => { localStorage.setItem('crm-sidebar-collapsed', collapsed ? '1' : '0'); }, [collapsed]);
  // Sahifa almashsa mobil menyu va qidiruv yopiladi
  useEffect(() => { setDrawerOpen(false); setMobileSearch(false); setShowSearch(false); }, [location.pathname, location.search]);
  useEffect(() => { if (!isMobile) setDrawerOpen(false); }, [isMobile]);
  useEffect(() => {
    if (!drawerOpen) return;
    const onKey = (e: KeyboardEvent) => { if (e.key === 'Escape') setDrawerOpen(false); };
    document.addEventListener('keydown', onKey);
    return () => document.removeEventListener('keydown', onKey);
  }, [drawerOpen]);
  // ⌘K / Ctrl+K — global qidiruvni ochadi; Esc — yopadi
  useEffect(() => {
    const onKey = (e: KeyboardEvent) => {
      if ((e.metaKey || e.ctrlKey) && !e.altKey && e.key.toLowerCase() === 'k') {
        e.preventDefault();
        setMobileSearch(true); setShowSearch(true);
        setTimeout(() => searchInputRef.current?.focus(), 0);
      } else if (e.key === 'Escape' && document.activeElement === searchInputRef.current) {
        setShowSearch(false); setMobileSearch(false); searchInputRef.current?.blur();
      }
    };
    document.addEventListener('keydown', onKey);
    return () => document.removeEventListener('keydown', onKey);
  }, []);
  const isMac = typeof navigator !== 'undefined' && /Mac|iPhone|iPad/.test(navigator.platform);

  useEffect(() => {
    function handleClickOutside(event: MouseEvent) {
      if (bellRef.current && !bellRef.current.contains(event.target as Node)) {
        setShowNotifications(false);
      }
      if (profileRef.current && !profileRef.current.contains(event.target as Node)) {
        setShowProfile(false);
      }
      if (searchRef.current && !searchRef.current.contains(event.target as Node)) {
        setShowSearch(false);
      }
      if (languageRef.current && !languageRef.current.contains(event.target as Node)) {
        setShowLanguage(false);
      }
    }
    document.addEventListener("mousedown", handleClickOutside);
    return () => document.removeEventListener("mousedown", handleClickOutside);
  }, []);

  const { data: notif } = useNotifications();
  const { one: markOne, all: markAll } = useMarkNotifications();
  const unreadCount = notif?.unread ?? 0;
  const ENTITY_ROUTE: Record<string, string> = { tasks: '/tasks', deals: '/deals/', leads: '/leads/', customers: '/customers/', calls: '/calls', invoices: '/sales' };
  const LIST_ONLY = ['tasks', 'calls', 'invoices'];

  // Global qidiruv: har resurs serverda (RLS + ko'lam) qidiriladi, faqat 2+ belgidan keyin va kechiktirib.
  const [debouncedQuery, setDebouncedQuery] = useState('');
  useEffect(() => {
    const id = setTimeout(() => setDebouncedQuery(searchQuery.trim()), 250);
    return () => clearTimeout(id);
  }, [searchQuery]);

  const { data: searchResults = [] } = useQuery({
    queryKey: ['global-search', debouncedQuery],
    enabled: debouncedQuery.length >= 2,
    staleTime: 15000,
    queryFn: async () => {
      const q = debouncedQuery;
      const get = (path: string) => api.get(path, { params: { q, limit: 4 } }).then((r) => r.data.items ?? []).catch(() => []);
      const [leads, customers, deals] = await Promise.all([get('/leads'), get('/customers'), get('/deals')]);
      return [
        ...leads.map((l: any) => ({ type: 'lead', id: l.id, title: l.company || l.name, url: `/leads/${l.id}` })),
        ...customers.map((c: any) => ({ type: 'customer', id: c.id, title: c.name, url: `/customers/${c.id}` })),
        ...deals.map((d: any) => ({ type: 'deal', id: d.id, title: d.title, url: `/deals/${d.id}` })),
      ].slice(0, 10) as { type: string; id: string; title: string; url: string }[];
    },
  });

  const results = searchQuery.trim().length >= 2 ? searchResults : [];
  const currentLanguage = languages.find((item) => item.code === language) ?? languages[0];
  const displayName = user?.name || user?.email || t('nav.user');

  const handleLogout = () => {
    logout();
    navigate('/auth/login');
  };

  return (
    <div className="flex h-screen w-full overflow-hidden text-foreground bg-transparent relative">
      {/* Top Header */}
      <header className="absolute top-0 left-0 right-0 h-16 flex items-center px-3 sm:px-6 gap-2 sm:gap-4 z-50 glass-header">
        <div className="flex items-center gap-2 sm:gap-3 md:w-64 shrink-0">
          <Button variant="ghost" size="icon" data-testid="sidebar-toggle"
            onClick={() => (isMobile ? setDrawerOpen((v) => !v) : setCollapsed((v) => !v))}
            aria-label={isMobile ? (drawerOpen ? t('nav.closeMenu') : t('nav.openMenu')) : (collapsed ? t('nav.expand') : t('nav.collapse'))}
            aria-expanded={isMobile ? drawerOpen : !collapsed} aria-controls="app-sidebar"
            className="text-white/70 hover:text-white hover:bg-white/10 rounded-full h-9 w-9 shrink-0">
            {isMobile && drawerOpen ? <X className="size-5" /> : <Menu className="size-5" />}
          </Button>
          <div className="size-8 rounded-full border border-white/20 items-center justify-center shrink-0 hidden sm:flex">
            <Target className="size-4 text-white" />
          </div>
          <div className="hidden min-[380px]:block">
            <h1 className="font-display font-semibold text-sm leading-tight text-white tracking-wide">B2B CRM</h1>
            <p className="text-[11px] text-white/50 uppercase tracking-widest">{t('app.enterprise')}</p>
          </div>
        </div>

        <div className="flex-1 flex justify-center max-w-xl mx-auto">
          <div className={cn("w-full max-w-md md:relative md:block", mobileSearch ? "absolute left-0 right-0 top-16 px-3 pb-3 pt-2 bg-black/90 backdrop-blur-xl border-b border-white/10 md:p-0 md:bg-transparent md:border-0" : "relative hidden")} ref={searchRef}>
            <div className="relative">
            <Search className="absolute left-3 top-1/2 -translate-y-1/2 size-4 text-white/40" />
            <Input 
              ref={searchInputRef}
              aria-label={t('search.label')}
              data-testid="global-search"
              placeholder={t('search.placeholder')} 
              className="pl-9 lg:pr-16 bg-black/20 border-white/10 rounded-full text-sm text-white placeholder:text-white/30 h-9 backdrop-blur-md shadow-[inset_0_2px_10px_rgba(0,0,0,0.2)] focus-visible:ring-1 focus-visible:ring-white/20"
              value={searchQuery}
              onChange={(e) => {
                setSearchQuery(e.target.value);
                setShowSearch(true);
              }}
              onFocus={() => setShowSearch(true)}
            />
            <div className="absolute right-3 top-1/2 -translate-y-1/2 hidden md:flex items-center gap-1 pointer-events-none">
              <kbd className="hidden lg:inline-flex h-5 items-center gap-1 rounded border border-white/10 bg-white/5 px-1.5 font-mono text-[11px] font-medium text-white/50">
                {isMac ? <span className="text-xs">⌘</span> : 'Ctrl+'}K
              </kbd>
            </div>
            </div>

            {/* Global Search Center Dropdown */}
            {showSearch && (
              <div className="absolute top-full left-3 right-3 md:left-0 md:right-0 mt-2 bg-surface border border-white/10 rounded-2xl shadow-2xl overflow-hidden z-50 flex flex-col max-h-[80vh]">
                {!searchQuery && (
                   <div className="p-3 border-b border-white/10">
                     <p className="text-[11px] flex gap-2 font-medium text-white/40 uppercase tracking-widest px-2 mb-2">{t('search.quickActions')}</p>
                     <div className="grid grid-cols-2 gap-1.5">
                       <Button variant="ghost" className="justify-start h-8 text-xs text-white/70 hover:bg-white/10" onClick={() => { setShowSearch(false); navigate('/customers?new=1'); }}>
                         <Users className="size-3.5 mr-2" /> {t('search.newCustomer')}
                       </Button>
                       <Button variant="ghost" className="justify-start h-8 text-xs text-white/70 hover:bg-white/10" onClick={() => { setShowSearch(false); navigate('/sales?new=1'); }}>
                         <Briefcase className="size-3.5 mr-2" /> {t('search.newDeal')}
                       </Button>
                       <Button variant="ghost" className="justify-start h-8 text-xs text-white/70 hover:bg-white/10" onClick={() => { setShowSearch(false); navigate('/leads?new=1'); }}>
                         <Target className="size-3.5 mr-2" /> {t('search.addLead')}
                       </Button>
                       <Button variant="ghost" className="justify-start h-8 text-xs text-white/70 hover:bg-white/10" onClick={() => { setShowSearch(false); navigate('/tasks?new=1'); }}>
                         <CheckSquare className="size-3.5 mr-2" /> {t('search.createTask')}
                       </Button>
                     </div>
                   </div>
                )}
                
                <div className="overflow-y-auto custom-scrollbar p-2 flex-1 relative">
                   {searchQuery && results.length === 0 && (
                     <div className="p-6 text-center text-white/50 text-sm">
                       {t('search.noResults')}
                     </div>
                   )}

                   {results.length > 0 && (
                      <div className="space-y-1">
                        <p className="text-[11px] font-medium text-white/40 uppercase tracking-widest px-2 pt-2 pb-1">{t('search.results')}</p>
                        {results.map(res => (
                          <button
                            key={res.id + res.type}
                            className="w-full text-left px-3 py-2 flex flex-col rounded-xl hover:bg-white/10 transition-colors group"
                            onClick={() => {
                              setShowSearch(false);
                              navigate(res.url);
                            }}
                          >
                             <div className="flex justify-between items-center w-full">
                               <span className="text-sm font-medium text-white group-hover:text-sky-400 transition-colors">{res.title}</span>
                               <span className="text-[11px] px-1.5 py-0.5 rounded border border-white/10 text-white/50">{t(`search.type.${res.type}`)}</span>
                             </div>
                          </button>
                        ))}
                      </div>
                   )}
                </div>
              </div>
            )}
          </div>
        </div>

        <div className="ml-auto flex items-center gap-1.5 sm:gap-4 shrink-0">
          <Button variant="ghost" size="icon" onClick={() => { setMobileSearch((v) => !v); setShowSearch(true); setTimeout(() => searchInputRef.current?.focus(), 0); }}
            aria-label={t('search.label')} aria-expanded={mobileSearch} data-testid="mobile-search-toggle"
            className="md:hidden text-white/60 hover:text-white hover:bg-white/10 rounded-full h-8 w-8">
            <Search className="size-4.5" />
          </Button>
          <div className="relative" ref={languageRef}>
            <button
              onClick={() => setShowLanguage(!showLanguage)}
              aria-haspopup="menu" aria-expanded={showLanguage}
              className="h-8 flex items-center gap-2 rounded-full border border-white/10 bg-white/5 px-2.5 text-xs font-semibold text-white/70 hover:bg-white/10 hover:text-white transition-colors"
              aria-label={t('language.label')}
            >
              <Globe className="size-4" />
              <span>{currentLanguage.shortLabel}</span>
              <ChevronDown className="size-3.5 text-white/40 hidden sm:block" />
            </button>

            {showLanguage && (
              <div className="absolute right-0 mt-2 w-44 bg-surface border border-white/10 rounded-2xl shadow-2xl overflow-hidden p-1.5 z-50">
                <div className="px-2 py-1.5 text-[11px] uppercase tracking-wider text-white/40 font-semibold">
                  {t('language.label')}
                </div>
                {languages.map((item) => (
                  <button
                    key={item.code}
                    onClick={() => {
                      setLanguage(item.code as Language);
                      setShowLanguage(false);
                    }}
                    className={cn(
                      "w-full flex items-center justify-between px-3 py-2 rounded-xl text-sm transition-colors",
                      language === item.code ? "bg-sky-500/10 text-sky-300" : "text-white/60 hover:bg-white/5 hover:text-white"
                    )}
                  >
                    <span>{item.label}</span>
                    <span className="text-[11px] font-bold">{item.shortLabel}</span>
                  </button>
                ))}
              </div>
            )}
          </div>

          <div className="relative" ref={bellRef}>
            <Button onClick={() => setShowNotifications(!showNotifications)} variant="ghost" size="icon"
              aria-label={unreadCount > 0 ? t('nav.notifUnread', { n: unreadCount }) : t('notifications.title')} aria-haspopup="dialog" aria-expanded={showNotifications} className="text-white/60 hover:text-white hover:bg-white/10 rounded-full h-8 w-8 relative">
              <Bell className="size-4.5" />
              {unreadCount > 0 && (
                <span className="absolute top-1.5 right-1.5 size-2 bg-emerald-500 rounded-full shadow-[0_0_8px_rgba(16,185,129,0.8)]" />
              )}
            </Button>
            
            {showNotifications && (
              <div className="absolute right-0 mt-2 w-[min(20rem,calc(100vw-1.5rem))] bg-surface border border-white/10 rounded-2xl shadow-2xl overflow-hidden py-2 z-50">
                <div className="px-4 py-3 border-b border-white/10 flex justify-between items-center gap-3 bg-white/5">
                  <span className="font-semibold text-white text-sm">{t('notifications.title')}</span>
                  <button onClick={() => markAll.mutate()} disabled={unreadCount === 0} className="text-xs text-sky-400 hover:text-sky-300 transition-colors font-medium text-right disabled:text-white/30">{t('nt.markAll')}</button>
                </div>
                <div className="max-h-[350px] overflow-y-auto custom-scrollbar">
                   {(notif?.items ?? []).length === 0 && <p className="p-6 text-center text-xs text-white/40">{t('nav.noNotif')}</p>}
                   {(notif?.items ?? []).map((n) => (
                     <button key={n.id} onClick={() => { markOne.mutate(n.id); setShowNotifications(false); const base = ENTITY_ROUTE[n.entity] ?? '/'; navigate(LIST_ONLY.includes(n.entity) ? base : base + n.entityId); }}
                       className={cn('w-full text-left px-4 py-3 border-b border-white/5 hover:bg-white/5 transition-colors', !n.readAt && 'bg-sky-500/5')}>
                       <p className={cn('text-sm', n.readAt ? 'text-white/60' : 'text-white')}>{t(`nt.${n.kind}`, { who: n.actorName ?? t('nt.someone') })}</p>
                       <p className="text-xs text-white/50 truncate">{n.title}</p>
                       <p className="text-[11px] text-white/30 mt-0.5">{new Date(n.createdAt).toLocaleString()}</p>
                     </button>
                   ))}
                </div>
              </div>
            )}
          </div>
          
          <div className="relative flex items-center pl-2 sm:pl-4 sm:border-l border-white/10" ref={profileRef}>
            <button onClick={() => setShowProfile(!showProfile)} aria-label={t('profile.menu')} aria-haspopup="menu" aria-expanded={showProfile} className="flex items-center gap-3 hover:bg-white/5 p-1 rounded-full transition-colors group">
              <Avatar userId={user?.id} name={displayName} avatarV={user?.avatarV} size={32} className="group-hover:ring-2 group-hover:ring-indigo-400/40 transition-shadow" />
              <div className="hidden sm:block text-left mr-1">
                <p className="text-sm font-medium leading-none text-white">{displayName}</p>
                <p className="text-[11px] text-white/50 mt-1 uppercase tracking-wider">{currentTenant?.name}</p>
              </div>
              <ChevronDown className="size-4 text-white/40 hidden sm:block group-hover:text-white/80 transition-colors" />
            </button>

            {showProfile && (
              <div className="absolute right-0 top-full mt-2 w-64 bg-surface border border-white/10 rounded-2xl shadow-2xl overflow-hidden py-1 z-50">
                <div className="px-4 py-4 border-b border-white/10 bg-gradient-to-br from-indigo-500/10 to-transparent flex gap-3 items-start">
                  <Avatar userId={user?.id} name={displayName} avatarV={user?.avatarV} size={40} />
                  <div className="min-w-0">
                  <p className="text-sm font-medium text-white truncate">{displayName}</p>
                  <p className="text-xs text-white/50 mt-1 truncate">{user?.email}</p>
                  <div className="mt-2 text-[11px] uppercase tracking-wider font-semibold text-emerald-400 bg-emerald-400/10 border border-emerald-400/20 rounded inline-block px-1.5 py-0.5">
                    {user?.role ? roleKeyLabel(t, user.role, user.role) : null}
                  </div>
                  </div>
                </div>

                {/* Korxonalar: almashtirish va o'z korxonasini yaratish */}
                <div className="px-3 py-2 border-b border-white/10 bg-black/40">
                   <p className="text-xs text-white/40 uppercase tracking-wider mb-2 px-1">{t('profile.organizationScope')}</p>
                   {availableTenants.map((t: any) => (
                      <button 
                         key={t.id} 
                         onClick={() => { setCurrentTenant(t); setShowProfile(false); }}
                         className={`w-full flex items-center justify-between px-2 py-1.5 rounded text-sm ${currentTenant?.id === t.id ? 'bg-sky-500/10 text-sky-400' : 'text-white/60 hover:bg-white/5'}`}
                      >
                         <span className="flex items-center gap-2">
                           <Building className="size-3.5" />
                           <span className="truncate">{t.name}</span>
                         </span>
                         {currentTenant?.id === t.id && <CheckCircle className="size-3 text-sky-400" />}
                      </button>
                   ))}
                   <button type="button" data-testid="create-org" onClick={() => { setShowProfile(false); setCreatingOrg(true); }}
                     className="mt-1 w-full flex items-center gap-2 px-2 py-1.5 rounded text-sm text-sky-400 hover:bg-white/5">
                     <Plus className="size-3.5" /> {t('org.new.title')}
                   </button>
                </div>

                <div className="p-1.5 border-b border-white/10">
                  <NavLink onClick={() => setShowProfile(false)} to="/profile" data-testid="menu-profile" className="w-full flex items-center gap-3 px-3 py-2 text-sm text-white/70 hover:text-white hover:bg-white/10 rounded-lg transition-colors">
                    <UserIcon className="size-4" /> {t('profile.profile')}
                  </NavLink>
                  <NavLink onClick={() => setShowProfile(false)} to="/settings" className="w-full flex items-center gap-3 px-3 py-2 text-sm text-white/70 hover:text-white hover:bg-white/10 rounded-lg transition-colors">
                    <Settings className="size-4" /> {t('profile.accountSettings')}
                  </NavLink>
                </div>
                <div className="p-1.5">
                  <button onClick={handleLogout} className="w-full flex items-center gap-3 px-3 py-2 text-sm text-red-400 hover:text-red-300 hover:bg-red-500/10 rounded-lg transition-colors">
                    <LogOut className="size-4" /> {t('profile.logout')}
                  </button>
                </div>
              </div>
            )}
          </div>
        </div>
      </header>
      {creatingOrg && <CreateOrgModal onClose={() => setCreatingOrg(false)} />}

      {/* Main Container */}
      <div className="flex w-full h-full pt-16 z-10 relative">
        {isMobile && drawerOpen && (
          <div className="fixed inset-0 top-16 z-[54] bg-black/60 backdrop-blur-sm" onClick={() => setDrawerOpen(false)} aria-hidden="true" data-testid="sidebar-backdrop" />
        )}
        {/* Sidebar */}
        <aside
          id="app-sidebar"
          aria-label={t('nav.menu')}
          data-testid="sidebar"
          className={cn(
            "glass-panel flex flex-col transition-all duration-300 ease-in-out shrink-0 overflow-visible",
            isMobile
              ? cn("fixed top-16 bottom-0 left-0 z-[55] w-64 bg-surface/95 backdrop-blur-xl", drawerOpen ? "translate-x-0" : "-translate-x-full invisible")
              : cn("relative", sidebarOpen ? "w-56" : "w-16")
          )}
        >
          {/* Kanji Decoration */}
          <div aria-hidden="true" className="hidden md:block absolute top-6 left-4 text-white/10 writing-vertical-rl text-xs tracking-[0.5em] font-serif select-none pointer-events-none z-0">
            改善
          </div>

          <nav className={cn("relative z-10 flex-1 overflow-y-auto pb-4 flex flex-col gap-2 custom-scrollbar", isMobile ? "pt-6 px-3" : "pt-24", !isMobile && (sidebarOpen ? "px-4" : "px-2"))}>
            {(removed ? [] : (platformMe?.admin ? [...navGroups, { titleKey: 'nav.group.platform', items: [{ icon: Server, labelKey: 'nav.platform', href: '/platform' }] }] : navGroups)
              .map((g) => ({ ...g, items: g.items.filter((it) => it.href === '/platform' || canOpen(it.href)) })).filter((g) => g.items.length > 0)).map((group, i) => (
              <div key={i} className="mb-2">
                <p className={cn("text-[11px] uppercase font-semibold text-white/30 tracking-wider mb-2 px-3", !sidebarOpen && "hidden")}>
                  {t(group.titleKey)}
                </p>
                <div className="flex flex-col gap-0.5">
                  {group.items.map((item) => (
                    <NavLink
                      key={item.href}
                      to={item.href}
                      title={!sidebarOpen ? t(item.labelKey) : undefined}
                      aria-label={!sidebarOpen ? t(item.labelKey) : undefined}
                      className={({ isActive }) => cn(
                        "flex items-center gap-3 rounded-xl px-3 py-2.5 transition-all text-sm font-medium relative group",
                        isActive 
                          ? "text-white bg-white/10 shadow-[0_0_15px_rgba(255,255,255,0.05)] border border-white/10" 
                          : "text-white/50 hover:bg-white/5 hover:text-white/90"
                      )}
                    >
                      {({ isActive }) => (
                        <>
                          {isActive && (
                            <div className="absolute left-0 top-1/2 -translate-y-1/2 w-1 h-6 bg-white rounded-r-md shadow-[0_0_10px_rgba(255,255,255,0.5)]" />
                          )}
                          <item.icon className={cn("size-4 shrink-0 transition-colors", isActive ? "text-white" : "text-white/50 group-hover:text-white/80")} />
                          <span className={cn("truncate transition-all", !sidebarOpen && "hidden")}>
                            {t(item.labelKey)}
                          </span>
                        </>
                      )}
                    </NavLink>
                  ))}
                </div>
              </div>
            ))}
            {sidebarOpen && !removed && (
              <div className="mb-2">
                <button type="button" onClick={() => setShowSoon((v) => !v)} aria-expanded={showSoon}
                  className="w-full flex items-center justify-between text-[11px] uppercase font-semibold text-white/30 hover:text-white/60 tracking-wider py-2 px-3">
                  <span>{t('soon.title')} ({comingSoon.length})</span>
                  <ChevronDown className={cn("size-3 transition-transform", showSoon && "rotate-180")} />
                </button>
                {showSoon && comingSoon.map((item) => (
                  <NavLink key={item.path} to={`/${item.path}`}
                    className={({ isActive }) => cn("block truncate rounded-xl px-3 py-2 text-sm", isActive ? "text-white bg-white/10" : "text-white/35 hover:bg-white/5 hover:text-white/70")}>
                    {t(item.labelKey)}
                  </NavLink>
                ))}
              </div>
            )}
          </nav>

          <div className="p-4 relative z-10">
            <Button variant="ghost" onClick={() => setPrefs({ mode: resolved === 'dark' ? 'light' : 'dark' })}
              className="w-full justify-start text-white/50 hover:text-white hover:bg-white/5 rounded-xl border border-transparent">
              {resolved === 'dark' ? <Moon className="size-4 mr-3 shrink-0" /> : <Sun className="size-4 mr-3 shrink-0" />}
              <span className={cn("truncate transition-all", !sidebarOpen && "hidden")}>{resolved === 'dark' ? t('ap.mode.dark') : t('ap.mode.light')}</span>
            </Button>
          </div>
        </aside>

        {/* Main Content Area */}
        <main className="flex-1 flex flex-col min-w-0 overflow-hidden relative">
          <div className={cn("flex-1 overflow-y-auto overflow-x-hidden p-3 sm:p-6 md:p-8 relative custom-scrollbar", section !== 'chat' && "pb-20 sm:pb-20 md:pb-20")}>
            {removed ? <NoMembership /> : denied ? <NoAccess /> : <React.Fragment key={activeOrgId ?? "none"}><PlanBanner /><FxWarning /><Outlet /></React.Fragment>}
            {!removed && <CallPopup />}
          </div>
          {/* O'ng pastki burchakdagi AI tugmasi (sahifa oxiri tugma ostida qolmasin — yuqorida pb-20; chatda balandlik qat'iy) */}
          {!removed && <AiChatWidget />}
        </main>
      </div>
    </div>
  );
}
