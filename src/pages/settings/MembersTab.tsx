import React, { useState } from 'react';
import { api } from '../../lib/api';
import { useAuth } from '../../lib/core/auth/AuthContext';
import { MyAccess, useMembers, useOrgMutation, useRoles, useTeams } from '../../frontend/hooks/useOrgAdmin';
import { Section, Notice, selectClass, inputClass, btnPrimary, btnDanger } from './ui';

export function MembersTab({ access }: { access: MyAccess }) {
  const { activeOrgId, user } = useAuth();
  const orgId = activeOrgId;
  const can = (p: string) => p in access.permissions;
  const { data: members = [] } = useMembers(orgId);
  const { data: roles = [] } = useRoles(orgId);
  const { data: teams = [] } = useTeams(orgId);
  const [email, setEmail] = useState('');
  const [inviteRole, setInviteRole] = useState('');
  const [ok, setOk] = useState<string | null>(null);

  const assignable = roles.filter((r) => r.key !== 'owner');
  const invite = useOrgMutation(orgId, async () => api.post('/orgs/current/invites', { email, roleId: inviteRole || assignable.find((r) => r.key === 'viewer')?.id }), []);
  const patch = useOrgMutation(orgId, async (a: { id: string; body: object }) => api.patch(`/members/${a.id}`, a.body), ['members']);
  const remove = useOrgMutation(orgId, async (id: string) => api.delete(`/members/${id}`), ['members']);

  return (
    <div className="space-y-6">
      {can('members.invite') && (
        <Section title="Taklif yuborish" hint="Taklif 7 kun amal qiladi. Foydalanuvchi emailga kelgan havola orqali qo'shiladi.">
          <Notice error={invite.error} ok={ok} />
          <form className="flex flex-wrap gap-2" onSubmit={(e) => { e.preventDefault(); setOk(null); invite.mutate(undefined as never, { onSuccess: () => { setOk('Taklif yuborildi'); setEmail(''); } }); }}>
            <input className={inputClass} type="email" required placeholder="email@kompaniya.uz" value={email} onChange={(e) => setEmail(e.target.value)} />
            <select className={selectClass} value={inviteRole} onChange={(e) => setInviteRole(e.target.value)}>
              <option value="">Rol tanlang…</option>
              {assignable.map((r) => <option key={r.id} value={r.id}>{r.name}</option>)}
            </select>
            <button className={btnPrimary} type="submit" disabled={!email || !inviteRole || invite.isPending}>Yuborish</button>
          </form>
        </Section>
      )}

      <Section title={`A'zolar (${members.length})`}>
        <Notice error={patch.error ?? remove.error} />
        <div className="overflow-x-auto">
          <table className="w-full text-sm">
            <thead className="text-left text-white/50 text-xs uppercase"><tr><th className="py-2">A'zo</th><th>Rol</th><th>Jamoa</th><th /></tr></thead>
            <tbody className="divide-y divide-white/5">
              {members.map((m) => {
                const editable = can('members.manage') && !m.isOwner && m.userId !== user?.id;
                return (
                  <tr key={m.userId}>
                    <td className="py-2"><p className="text-white">{m.name}</p><p className="text-xs text-white/50">{m.email}</p></td>
                    <td>
                      {editable ? (
                        <select className={selectClass} value={m.roleId} onChange={(e) => patch.mutate({ id: m.userId, body: { roleId: e.target.value } })}>
                          {!assignable.some((r) => r.id === m.roleId) && <option value={m.roleId}>{m.roleName}</option>}
                          {assignable.map((r) => <option key={r.id} value={r.id}>{r.name}</option>)}
                        </select>
                      ) : <span className="text-white/80">{m.roleName}</span>}
                    </td>
                    <td>
                      {editable ? (
                        <select className={selectClass} value={m.teamId ?? ''} onChange={(e) => patch.mutate({ id: m.userId, body: e.target.value ? { teamId: e.target.value } : { clearTeam: true } })}>
                          <option value="">—</option>
                          {teams.map((t) => <option key={t.id} value={t.id}>{'— '.repeat(t.path.split('.').length - 1)}{t.name}</option>)}
                        </select>
                      ) : <span className="text-white/60">{teams.find((t) => t.id === m.teamId)?.name ?? '—'}</span>}
                    </td>
                    <td className="text-right">{editable && <button className={btnDanger} onClick={() => confirm(`${m.name} ni olib tashlaymizmi?`) && remove.mutate(m.userId)}>Olib tashlash</button>}</td>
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
