import React, { useState } from 'react';
import { roleLabel } from '../../lib/i18n-util';
import { api } from '../../lib/api';
import { useI18n } from '../../lib/i18n';
import { useAuth } from '../../lib/core/auth/AuthContext';
import { MyAccess, useInvites, useMembers, useOrgMutation, useRoles, useTeams } from '../../frontend/hooks/useOrgAdmin';
import { Section, Notice, selectClass, inputClass, btnPrimary, btnDanger } from './ui';
import { askConfirm } from '../../components/ui/dialog';
import { PersonLink } from '../../components/PersonCard';

export function MembersTab({ access }: { access: MyAccess }) {
  const { t: tr } = useI18n();
  const { activeOrgId, user } = useAuth();
  const orgId = activeOrgId;
  const can = (p: string) => p in access.permissions;
  const { data: members = [] } = useMembers(orgId);
  const { data: roles = [] } = useRoles(orgId);
  const { data: teams = [] } = useTeams(orgId);
  const { data: invites = [] } = useInvites(orgId, can('members.invite'));
  const [email, setEmail] = useState('');
  const [inviteRole, setInviteRole] = useState('');
  const [ok, setOk] = useState<string | null>(null);

  const assignable = roles.filter((r) => r.key !== 'owner');
  const invite = useOrgMutation(orgId, async () => api.post('/orgs/current/invites', { email, roleId: inviteRole || assignable.find((r) => r.key === 'viewer')?.id }), ['invites']);
  const patch = useOrgMutation(orgId, async (a: { id: string; body: object }) => api.patch(`/members/${a.id}`, a.body), ['members']);
  const remove = useOrgMutation(orgId, async (id: string) => api.delete(`/members/${id}`), ['members', 'invites']);
  const revoke = useOrgMutation(orgId, async (id: string) => api.delete(`/orgs/current/invites/${id}`), ['invites']);
  const fmtDate = (d: string) => new Date(d).toLocaleDateString();

  return (
    <div className="space-y-6">
      {can('members.invite') && (
        <Section title={tr('mem.invite')} hint={tr('mem.inviteHint')}>
          <Notice error={invite.error} ok={ok} />
          <form className="flex flex-wrap gap-2" onSubmit={(e) => { e.preventDefault(); setOk(null); invite.mutate(undefined as never, { onSuccess: () => { setOk(tr('mem.invited')); setEmail(''); } }); }}>
            <input className={inputClass} type="email" required aria-label={tr('c.email')} placeholder="email@kompaniya.uz" value={email} onChange={(e) => setEmail(e.target.value)} />
            <select className={selectClass} aria-label={tr('mem.role')} value={inviteRole} onChange={(e) => setInviteRole(e.target.value)}>
              <option value="">{tr('mem.pickRole')}</option>
              {assignable.map((r) => <option key={r.id} value={r.id}>{roleLabel(tr, r.id, r.name)}</option>)}
            </select>
            <button className={btnPrimary} type="submit" disabled={!email || !inviteRole || invite.isPending}>{tr('c.send')}</button>
          </form>
        </Section>
      )}

      {can('members.invite') && invites.length > 0 && (
        <Section title={tr('mem.pending', { n: invites.length })} hint={tr('mem.pendingHint')}>
          <Notice error={revoke.error} />
          <div className="overflow-x-auto">
            <table className="w-full text-sm">
              <thead className="text-left text-white/50 text-xs uppercase"><tr><th className="py-2">{tr('c.email')}</th><th>{tr('mem.role')}</th><th>{tr('mem.invitedBy')}</th><th>{tr('mem.expires')}</th><th /></tr></thead>
              <tbody className="divide-y divide-white/5">
                {invites.map((i) => (
                  <tr key={i.id}>
                    <td className="py-2 text-white">{i.email}</td>
                    <td className="text-white/80">{roleLabel(tr, i.roleId, i.roleName)}</td>
                    <td className="text-white/60">{i.invitedByName ?? '—'}</td>
                    <td className="text-white/60">{fmtDate(i.expiresAt)}</td>
                    <td className="text-right">
                      <button className={btnDanger} disabled={revoke.isPending} onClick={() => confirm(tr('mem.revokeConfirm', { email: i.email })) && revoke.mutate(i.id)}>{tr('mem.revoke')}</button>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </Section>
      )}

      <Section title={tr('mem.title', { n: members.length })}>
        <Notice error={patch.error ?? remove.error} />
        <div className="overflow-x-auto">
          <table className="w-full text-sm">
            <thead className="text-left text-white/50 text-xs uppercase"><tr><th className="py-2">{tr('mem.member')}</th><th>{tr('mem.role')}</th><th>{tr('mem.team')}</th><th /></tr></thead>
            <tbody className="divide-y divide-white/5">
              {members.map((m) => {
                const editable = can('members.manage') && !m.isOwner && m.userId !== user?.id;
                return (
                  <tr key={m.userId}>
                    <td className="py-2"><PersonLink userId={m.userId} name={m.name} size={32} className="text-white"><span className="min-w-0"><span className="block truncate">{m.name}</span><span className="block text-xs text-white/50 truncate">{m.jobTitle ? `${m.jobTitle} · ` : ''}{m.email}</span></span></PersonLink></td>
                    <td>
                      {editable ? (
                        <select className={selectClass} value={m.roleId} onChange={(e) => patch.mutate({ id: m.userId, body: { roleId: e.target.value } })}>
                          {!assignable.some((r) => r.id === m.roleId) && <option value={m.roleId}>{roleLabel(tr, m.roleId, m.roleName)}</option>}
                          {assignable.map((r) => <option key={r.id} value={r.id}>{roleLabel(tr, r.id, r.name)}</option>)}
                        </select>
                      ) : <span className="text-white/80">{roleLabel(tr, m.roleId, m.roleName)}</span>}
                    </td>
                    <td>
                      {editable ? (
                        <select className={selectClass} value={m.teamId ?? ''} onChange={(e) => patch.mutate({ id: m.userId, body: e.target.value ? { teamId: e.target.value } : { clearTeam: true } })}>
                          <option value="">—</option>
                          {teams.map((t) => <option key={t.id} value={t.id}>{'— '.repeat(t.path.split('.').length - 1)}{t.name}</option>)}
                        </select>
                      ) : <span className="text-white/60">{teams.find((t) => t.id === m.teamId)?.name ?? '—'}</span>}
                    </td>
                    <td className="text-right">{editable && <button className={btnDanger} onClick={() => void askConfirm({ message: tr('mem.removeConfirm', { name: m.name }), danger: true }).then((ok) => ok && remove.mutate(m.userId))}>{tr('mem.remove')}</button>}</td>
                  </tr>
                );
              })}
            </tbody>
          </table>
        </div>
      </Section>
    </div>
  );
}
