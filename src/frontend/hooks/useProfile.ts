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
export interface ProfilePatch { name?: string; about?: string; jobTitle?: string; phone?: string; phoneVisible?: boolean }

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
      refreshMe(),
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
  const { activeOrgId, organizations, switchOrg, refreshMe } = useAuth();
  const qc = useQueryClient();
  return useMutation({
    mutationFn: async (orgId: string) => { await api.post(`/orgs/${orgId}/leave`); return orgId; },
    onSuccess: async (orgId) => {
      if (orgId === activeOrgId) {
        const next = organizations.find((o) => o.id !== orgId);
        if (next) { await switchOrg(next.id); return; }
        await api.post('/auth/refresh').catch(() => undefined);
        qc.clear();
      }
      await refreshMe();
    },
  });
}
