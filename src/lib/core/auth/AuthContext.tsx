import React, { createContext, useCallback, useContext, useEffect, useState } from 'react';
import { useQueryClient } from '@tanstack/react-query';
import axios from 'axios';
import { api } from '../../api';
import { announceSession, onSessionAnnounce, reloadForSessionChange, sameIdentity, sessionIdentity, type SessionIdentity } from '../../sessionIdentity';

export interface OrgMembership {
  id: string;
  name: string;
  role: string;
  mfaRequired: boolean;
}

export interface AuthUser {
  id: string;
  email: string;
  name: string;
  mfaEnabled: boolean;
  /** Profil rasmi versiyasi (rasm URL'ida ?v=); rasm yo'q — null */
  avatarV: number | null;
  /** Joriy korxonadagi rol kaliti (owner/admin/...) yoki maxsus rol nomi */
  role: string;
}

interface AuthContextType {
  user: AuthUser | null;
  organizations: OrgMembership[];
  activeOrgId: string | null;
  isAuthenticated: boolean;
  isLoading: boolean;
  /** MFA yoqilgan bo'lsa `code` kerak; kod yetishmasa xato `mfa_required` kodi bilan qaytadi */
  login: (email: string, password: string, code?: string) => Promise<void>;
  /** Ro'yxatdan o'tish: server har doim bir xil javob beradi; emailni tasdiqlash kerak */
  register: (name: string, email: string, password: string, organizationName: string, captchaToken?: string | null) => Promise<void>;
  logout: () => Promise<void>;
  switchOrg: (orgId: string) => Promise<void>;
  /** O'z korxonasini yaratish (Owner, bepul tarif); sessiya yangi korxonaga o'tadi */
  createOrg: (name: string) => Promise<void>;
  refreshMe: () => Promise<void>;
}

const AuthContext = createContext<AuthContextType | undefined>(undefined);

export function AuthProvider({ children }: { children: React.ReactNode }) {
  const queryClient = useQueryClient();
  const [user, setUser] = useState<AuthUser | null>(null);
  const [organizations, setOrganizations] = useState<OrgMembership[]>([]);
  const [activeOrgId, setActiveOrgId] = useState<string | null>(null);
  const [isLoading, setIsLoading] = useState(true);

  const clear = useCallback(() => {
    sessionIdentity.set(null);
    setUser(null);
    setOrganizations([]);
    setActiveOrgId(null);
    queryClient.clear();
  }, [queryClient]);

  /**
   * `expectChange` — shu varaqning o'zi hisob/korxonani almashtirdi (kirish, korxona tanlash). Aks holda hisob
   * o'zgargan bo'lsa, demak boshqa varaqda almashgan: varaq to'liq yangilanadi (eski kesh va holat qolmasin).
   */
  const loadMe = useCallback(async (expectChange: boolean): Promise<SessionIdentity | null> => {
    try {
      const { data } = await api.get('/auth/me');
      const next: SessionIdentity = { userId: data.user.id, orgId: data.activeOrgId ?? null };
      const prev = sessionIdentity.get();
      if (!expectChange && prev && !sameIdentity(prev, next)) { reloadForSessionChange(); return null; }
      sessionIdentity.set(next);
      const orgs: OrgMembership[] = data.organizations;
      setOrganizations(orgs);
      setActiveOrgId(data.activeOrgId);
      const role = orgs.find((o) => o.id === data.activeOrgId)?.role ?? '';
      setUser({ id: data.user.id, email: data.user.email, name: data.user.name, mfaEnabled: data.user.mfaEnabled, avatarV: data.user.avatarV ?? null, role });
      return next;
    } catch (e) {
      // Faqat sessiya haqiqatan yaroqsiz bo'lsa (401) chiqaramiz; tarmoq/server xatosida holat saqlanadi
      if (axios.isAxiosError(e) && e.response?.status === 401) { clear(); return null; }
      throw e;
    }
  }, [clear]);

  const refreshMe = useCallback(async () => { await loadMe(false); }, [loadMe]);

  /** Shu varaqda hisob/korxona almashdi: yangi holatni o'qib, boshqa varaqlarga xabar beramiz. */
  const changed = useCallback(async () => { announceSession(await loadMe(true)); }, [loadMe]);

  useEffect(() => {
    refreshMe().catch(() => { /* tarmoq xatosi: foydalanuvchi holati o'zgarmaydi */ }).finally(() => setIsLoading(false));
    const onExpired = () => clear();
    window.addEventListener('auth:expired', onExpired);
    // Boshqa varaqda kirildi/chiqildi/korxona almashtirildi — bu varaq boshqacha bo'lsa yangilanadi
    const off = onSessionAnnounce((identity) => { if (!sameIdentity(identity, sessionIdentity.get())) reloadForSessionChange(); });
    // Varaqqa qaytilganda (BroadcastChannel yo'q yoki xabar o'tkazib yuborilgan bo'lsa ham) hisobni qayta tekshiramiz
    const onVisible = () => { if (document.visibilityState === 'visible' && sessionIdentity.get()) refreshMe().catch(() => {}); };
    document.addEventListener('visibilitychange', onVisible);
    return () => {
      window.removeEventListener('auth:expired', onExpired);
      document.removeEventListener('visibilitychange', onVisible);
      off();
    };
  }, [refreshMe, clear]);

  const login = async (email: string, password: string, code?: string) => {
    await api.post('/auth/login', { email, password, code: code || null });
    await changed();
  };

  const register = async (name: string, email: string, password: string, organizationName: string, captchaToken?: string | null) => {
    await api.post('/auth/register', { name, email, password, organizationName, ...(captchaToken ? { captchaToken } : {}) });
  };

  const logout = async () => {
    try { await api.post('/auth/logout'); } finally { clear(); announceSession(null); }
  };

  /** Korxona almashtirish: server a'zolikni tekshiradi; keshdagi barcha ma'lumot tozalanadi (boshqa korxona ma'lumoti aralashmasligi uchun). */
  const switchOrg = async (orgId: string) => {
    await api.post('/auth/switch-org', { orgId });
    sessionIdentity.set(null); // o'tish paytidagi so'rovlar eski korxona bilan rad etilmasin (409 → keraksiz yangilash)
    queryClient.clear();
    await changed();
  };

  const createOrg = async (name: string) => {
    await api.post('/orgs', { name });
    sessionIdentity.set(null); // o'tish paytidagi so'rovlar eski korxona bilan rad etilmasin (409 → keraksiz yangilash)
    queryClient.clear();
    await changed();
  };

  return (
    <AuthContext.Provider value={{ user, organizations, activeOrgId, isAuthenticated: !!user, isLoading, login, register, logout, switchOrg, createOrg, refreshMe }}>
      {children}
    </AuthContext.Provider>
  );
}

export const useAuth = () => {
  const context = useContext(AuthContext);
  if (context === undefined) throw new Error('useAuth must be used within an AuthProvider');
  return context;
};
