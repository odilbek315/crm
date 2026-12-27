import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { api } from '../../lib/api';
import { useAuth } from '../../lib/core/auth/AuthContext';

export interface Profile {
  id: string;
  email: string;
  name: string;
  about: string | null;
  /** Rasm versiyasi (URL'dagi ?v=); rasm yo'q — null */
  avatarV: number | null;
  mfaEnabled: boolean;
  /** Joriy korxonadagi ma'lumotlar; korxona tanlanmagan bo'lsa null */
  org: { orgId: string; jobTitle: string | null; phone: string | null; phoneVisible: boolean } | null;
  pendingEmail: { email: string; expiresAt: string } | null;
}

/** null — o'zgarmaydi; "" — tozalaydi. */
export interface ProfilePatch { name?: string; about?: string; jobTitle?: string; phone?: string; phoneVisible?: boolean; orgId?: string }

const profileKey = (orgId: string | null) => ['me', 'profile', orgId] as const;

export function useProfile() {
  const { activeOrgId, isAuthenticated } = useAuth();
  return useQuery<Profile>({ queryKey: profileKey(activeOrgId), queryFn: async () => (await api.get('/me/profile')).data, enabled: isAuthenticated });
}

/** Profil o'zgarganda: profil, sarlavha (/auth/me) va a'zolar ro'yxati (hamkasblar rasm/ismni ko'radi) yangilanadi. */
function useAfterChange() {
  const qc = useQueryClient();
  const { refreshMe } = useAuth();
  return async () => {
    await Promise.all([
      qc.invalidateQueries({ queryKey: ['me', 'profile'] }),
      qc.invalidateQueries({ predicate: (q) => q.queryKey.includes('members') }),
      refreshMe().catch(() => undefined), // saqlash muvaffaqiyatli; sarlavha yangilanmasa ham xato ko'rsatilmaydi
    ]);
  };
}

export function useUpdateProfile() {
  const after = useAfterChange();
  const qc = useQueryClient();
  const { activeOrgId } = useAuth();
  return useMutation({
    mutationFn: async (patch: ProfilePatch) => (await api.patch('/me/profile', patch)).data as Profile,
    onSuccess: async (p) => { qc.setQueryData(profileKey(activeOrgId), p); await after(); },
  });
}

export function useUploadAvatar() {
  const after = useAfterChange();
  return useMutation({
    mutationFn: async (blob: Blob) => (await api.put('/me/avatar', blob, { headers: { 'Content-Type': blob.type } })).data as { avatarV: number },
    onSuccess: after,
  });
}

export function useDeleteAvatar() {
  const after = useAfterChange();
  return useMutation({ mutationFn: async () => api.delete('/me/avatar'), onSuccess: after });
}

export function useRequestEmailChange() {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: async (body: { newEmail: string; password: string; code?: string }) => (await api.post('/auth/email-change', body)).data as { pendingEmail: string },
    onSuccess: () => qc.invalidateQueries({ queryKey: ['me', 'profile'] }),
  });
}

export function useCancelEmailChange() {
  const qc = useQueryClient();
  return useMutation({ mutationFn: async () => api.delete('/auth/email-change'), onSuccess: () => qc.invalidateQueries({ queryKey: ['me', 'profile'] }) });
}

/**
 * Korxonadan chiqish (istalgan, joriy bo'lmagani ham). Joriy korxonadan chiqilsa — sessiya tokeni hali eski korxona bilan,
 * shuning uchun boshqa korxonaga o'tiladi yoki sessiya yangilanadi.
 */
export function useLeaveOrg() {
  const { user, activeOrgId, organizations, switchOrg, refreshMe } = useAuth();
  const qc = useQueryClient();
  return useMutation({
    mutationFn: async (orgId: string) => { await api.post(`/orgs/${orgId}/leave`); return orgId; },
    onSuccess: async (orgId) => {
      if (orgId === activeOrgId) {
        // Kirish mumkin bo'lgan korxona birinchi (2FA talab qilsa-yu, foydalanuvchida yo'q bo'lsa — keyin)
        const rest = organizations.filter((o) => o.id !== orgId);
        const next = rest.find((o) => !o.mfaRequired || user?.mfaEnabled) ?? rest[0];
        if (next) {
          try { await switchOrg(next.id); return; } catch { /* o'tib bo'lmadi — quyida sessiya yangilanadi */ }
        }
        await api.post('/auth/refresh').catch(() => undefined);
        qc.clear();
      }
      await refreshMe().catch(() => undefined);
    },
  });
}
