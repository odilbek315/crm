import React, { useState } from 'react';
import { api } from '../../lib/api';
import { useAuth } from '../../lib/core/auth/AuthContext';
import { MyAccess, TeamView, useMembers, useOrgMutation, useTeams } from '../../frontend/hooks/useOrgAdmin';
import { Section, Notice, selectClass, inputClass, btnPrimary, btnGhost, btnDanger } from './ui';

const KIND_LABEL = { branch: 'Filial', department: "Bo'lim", group: 'Guruh' } as const;

export function TeamsTab({ access }: { access: MyAccess }) {
  const { activeOrgId } = useAuth();
  const { data: teams = [] } = useTeams(activeOrgId);
  const { data: members = [] } = useMembers(activeOrgId);
  const manage = 'teams.manage' in access.permissions;
  const [name, setName] = useState('');
  const [kind, setKind] = useState<TeamView['kind']>('department');
  const [parent, setParent] = useState('');

  const create = useOrgMutation(activeOrgId, async () => api.post('/teams', { name, kind, parentId: parent || null }), ['teams']);
  const rename = useOrgMutation(activeOrgId, async (a: { id: string; body: object }) => api.patch(`/teams/${a.id}`, a.body), ['teams', 'members']);
  const remove = useOrgMutation(activeOrgId, async (id: string) => api.delete(`/teams/${id}`), ['teams']);

  return (
    <div className="space-y-6">
      <Section title="Jamoa daraxti" hint="Filial → bo'lim → guruh. «Jamoasi» ko'lamidagi ruxsatlar a'zoning jamoasi va (sozlamaga qarab) uning quyi jamoalarini qamrab oladi.">
        <Notice error={create.error ?? rename.error ?? remove.error} />
        {manage && (
          <form className="flex flex-wrap gap-2" onSubmit={(e) => { e.preventDefault(); create.mutate(undefined as never, { onSuccess: () => setName('') }); }}>
            <input className={inputClass} placeholder="Nomi" maxLength={80} value={name} onChange={(e) => setName(e.target.value)} />
            <select className={selectClass} value={kind} onChange={(e) => setKind(e.target.value as TeamView['kind'])}>
              {Object.entries(KIND_LABEL).map(([k, v]) => <option key={k} value={k}>{v}</option>)}
            </select>
            <select className={selectClass} value={parent} onChange={(e) => setParent(e.target.value)}>
              <option value="">Ildiz (ota yo'q)</option>
              {teams.map((t) => <option key={t.id} value={t.id}>{'— '.repeat(t.path.split('.').length - 1)}{t.name}</option>)}
            </select>
            <button className={btnPrimary} disabled={!name.trim() || create.isPending} type="submit">Qo'shish</button>
          </form>
        )}
        <ul className="space-y-1">
          {teams.length === 0 && <li className="text-sm text-white/50">Hali jamoa yo'q.</li>}
          {teams.map((t) => {
            const depth = t.path.split('.').length - 1;
            const count = members.filter((m) => m.teamId === t.id).length;
            return (
              <li key={t.id} className="flex items-center justify-between gap-3 py-1.5 rounded-md hover:bg-white/5 px-2" style={{ paddingLeft: 8 + depth * 20 }}>
                <span className="text-white text-sm">{t.name} <span className="text-xs text-white/40 ml-1">{KIND_LABEL[t.kind]} · {count} a'zo</span></span>
                {manage && (
                  <span className="flex gap-2">
                    <button className={btnGhost} onClick={() => { const n = prompt('Yangi nom', t.name); if (n && n.trim()) rename.mutate({ id: t.id, body: { name: n.trim() } }); }}>Nomini o'zgartirish</button>
                    <select className={selectClass} value="" onChange={(e) => { const v = e.target.value; if (v) rename.mutate({ id: t.id, body: v === '__root' ? { moveToRoot: true } : { parentId: v } }); }}>
                      <option value="">Ko'chirish…</option>
                      <option value="__root">Ildizga</option>
                      {teams.filter((x) => x.id !== t.id && !x.path.startsWith(t.path + '.')).map((x) => <option key={x.id} value={x.id}>{x.name}</option>)}
                    </select>
                    <button className={btnDanger} onClick={() => confirm(`${t.name} ni o'chiramizmi?`) && remove.mutate(t.id)}>O'chirish</button>
                  </span>
                )}
              </li>
            );
          })}
        </ul>
      </Section>
    </div>
  );
}
