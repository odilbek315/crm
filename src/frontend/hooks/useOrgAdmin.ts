import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { api } from '../../lib/api';

export type Scope = 'own' | 'team' | 'org';

export interface MyAccess {
  currency?: string;
  vatMode?: VatMode;
  vatRate?: number;
  orgId: string; roleKey: string | null; isOwner: boolean; mfaBlocked: boolean; teamId: string | null;
  permissions: Record<string, Scope>;
}
export interface PermissionDef { code: string; description: string; scoped: boolean; ownerOnly: boolean }
export interface RoleView { id: string; name: string; key: string | null; isSystem: boolean; members: number; permissions: Record<string, Scope> }
export interface MemberView {
  userId: string; name: string; email: string; roleId: string; roleName: string; isOwner: boolean; teamId: string | null; status: string;
  /** Lavozim (shu korxonada) */
  jobTitle?: string | null;
  /** Telefon: egasi yashirgan bo'lsa server yubormaydi (faqat o'ziga, Ega va Adminlarga) */
  phone?: string | null;
  phoneVisible?: boolean;
  about?: string | null;
  /** Rasm versiyasi; rasm yo'q — null */
  avatarV?: number | null;
}
export interface TeamView { id: string; parentId: string | null; name: string; kind: 'branch' | 'department' | 'group'; path: string }
export interface OrgSettings {
  mfaRequired: boolean; crossOrgTasksEnabled: boolean; teamScopeIncludesChildren: boolean; aiEnabled: boolean; notificationEmails: boolean; currency: string; vatMode: VatMode; vatRate: number; cbuRates: boolean;
  /** null — server standarti (Sms:* sozlamalari) */
  smsDailyLimit?: number | null; smsDailyLimitPerNumber?: number | null; smsPublicPlaceholders?: SmsPlaceholderMode | null;
}
export type SmsPlaceholderMode = 'strip' | 'sanitize' | 'allow';
export interface InviteView { id: string; email: string; roleId: string; roleName: string; invitedBy: string; invitedByName: string | null; createdAt: string; expiresAt: string }
export type VatMode = 'none' | 'included' | 'added';
export interface SessionView { id: string; ip: string | null; device: string | null; lastActive: string; current: boolean }

/** Interfeysni huquqqa qarab ko'rsatish uchun. Haqiqiy tekshiruv doim serverda. */
export function useMyAccess(orgId: string | null) {
  return useQuery<MyAccess>({
    queryKey: ['org', orgId, 'access'],
    queryFn: async () => (await api.get('/org/access')).data,
    enabled: !!orgId,
  });
}

const key = (orgId: string | null, name: string) => ['org', orgId, name];

export function useMembers(orgId: string | null, enabled = true) {
  return useQuery<MemberView[]>({ queryKey: key(orgId, 'members'), queryFn: async () => (await api.get('/members')).data, enabled: !!orgId && enabled });
}
export function useRoles(orgId: string | null, enabled = true) {
  return useQuery<RoleView[]>({ queryKey: key(orgId, 'roles'), queryFn: async () => (await api.get('/roles')).data, enabled: !!orgId && enabled });
}
export function usePermissionCatalog(orgId: string | null, enabled = true) {
  return useQuery<PermissionDef[]>({ queryKey: key(orgId, 'permissions'), queryFn: async () => (await api.get('/permissions')).data, enabled: !!orgId && enabled });
}
/** Kutilayotgan takliflar (members.invite huquqi bilan). */
export function useInvites(orgId: string | null, enabled = true) {
  return useQuery<InviteView[]>({ queryKey: key(orgId, 'invites'), queryFn: async () => (await api.get('/orgs/current/invites')).data, enabled: !!orgId && enabled });
}
export function useTeams(orgId: string | null, enabled = true) {
  return useQuery<TeamView[]>({ queryKey: key(orgId, 'teams'), queryFn: async () => (await api.get('/teams')).data, enabled: !!orgId && enabled });
}
export function useOrgSettings(orgId: string | null, enabled = true) {
  return useQuery<OrgSettings>({ queryKey: key(orgId, 'settings'), queryFn: async () => (await api.get('/org/settings')).data, enabled: !!orgId && enabled });
}
export function useSessions() {
  return useQuery<SessionView[]>({ queryKey: ['auth', 'sessions'], queryFn: async () => (await api.get('/auth/sessions')).data });
}

/** Mutatsiyalar: muvaffaqiyatda tegishli kesh bekor qilinadi. */
export function useOrgMutation<TArgs>(orgId: string | null, fn: (a: TArgs) => Promise<unknown>, invalidate: string[]) {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: fn,
    onSuccess: () => { invalidate.forEach((n) => qc.invalidateQueries({ queryKey: key(orgId, n) })); },
  });
}
