import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { UserRound } from 'lucide-react';
import { api, apiErrorMessage } from '../lib/api';
import { useAuth } from '../lib/core/auth/AuthContext';
import { useMembers, useMyAccess } from '../frontend/hooks/useOrgAdmin';
import { useI18n } from '../lib/i18n';
import { selectClass } from '../pages/settings/ui';

/** Yozuvning mas'ul xodimi. O'zgartirish: jamoa yoki korxona ko'lamida yozish huquqi borlarga (server baribir tekshiradi). */
export function OwnerSelect({ resource, id, ownerUserId }: { resource: 'customers' | 'leads' | 'deals'; id: string; ownerUserId?: string }) {
  const { t } = useI18n();
  const { activeOrgId } = useAuth();
  const { data: access } = useMyAccess(activeOrgId);
  const { data: members = [] } = useMembers(activeOrgId);
  const qc = useQueryClient();
  const change = useMutation({
    mutationFn: async (userId: string) => { await api.put(`/${resource}/${id}/owner`, { userId }); },
    onSuccess: () => qc.invalidateQueries(), // ro'yxatlar, yozuvning o'zi va tarix lentasi
  });
  const scope = access?.permissions[`${resource}.write`];
  const canChange = scope === 'team' || scope === 'org';
  // Faqat yozuv ustida ishlay oladiganlar (server ham shuni tekshiradi): Buxgalter/Kuzatuvchi ro'yxatda yo'q
  const { data: assignees = [] } = useQuery({
    queryKey: ['assignees', activeOrgId, resource], enabled: canChange, staleTime: 60_000,
    queryFn: async () => (await api.get(`/${resource}/assignees`)).data as { userId: string; name: string }[],
  });
  const current = members.find((m) => m.userId === ownerUserId);

  return (
    <div className="ml-auto flex flex-col items-end gap-1">
      <label className="flex items-center gap-2 text-sm text-white/80 rounded-xl bg-black/40 backdrop-blur-md border border-white/10 px-3 py-1.5">
        <UserRound className="size-4" /> {t('ow.label')}
        {canChange ? (
          <select className={selectClass} value={ownerUserId ?? ''} disabled={change.isPending}
            onChange={(e) => change.mutate(e.target.value)}>
            {!assignees.some((m) => m.userId === ownerUserId) && <option value={ownerUserId ?? ''}>{current?.name ?? '—'}</option>}
            {assignees.map((m) => <option key={m.userId} value={m.userId}>{m.name}</option>)}
          </select>
        ) : (
          <span className="text-white">{current?.name ?? '—'}</span>
        )}
      </label>
      {change.error ? <span role="alert" className="text-xs text-red-400">{apiErrorMessage(change.error)}</span> : null}
    </div>
  );
}
