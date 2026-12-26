import React, { useState } from 'react';
import { roleLabel } from '../../lib/i18n-util';
import { api } from '../../lib/api';
import { useI18n } from '../../lib/i18n';
import { useAuth } from '../../lib/core/auth/AuthContext';
import { MyAccess, RoleView, Scope, useOrgMutation, usePermissionCatalog, useRoles } from '../../frontend/hooks/useOrgAdmin';
import { Section, Notice, selectClass, inputClass, btnPrimary, btnGhost, btnDanger } from './ui';
import { askConfirm } from '../../components/ui/dialog';

const SCOPES: Scope[] = ['own', 'team', 'org'];
const rank = (s: Scope) => SCOPES.indexOf(s);

function RoleEditor({ initial, access, onDone }: { initial?: RoleView; access: MyAccess; onDone: () => void }) {
  const { t: tr } = useI18n();
  const { activeOrgId } = useAuth();
  const { data: catalog = [] } = usePermissionCatalog(activeOrgId);
  const [name, setName] = useState(initial?.name ?? '');
  const [perms, setPerms] = useState<Record<string, Scope>>(initial?.permissions ?? {});
  const save = useOrgMutation(activeOrgId, async () => {
    const body = { name, permissions: perms };
    return initial ? api.put(`/roles/${initial.id}`, body) : api.post('/roles', body);
  }, ['roles']);

  // Faqat o'zida bor ruxsatni, o'z ko'lamidan oshmagan holda berish mumkin (server ham shuni tekshiradi)
  const mine = (code: string) => access.permissions[code];
  const rows = catalog.filter((p) => !p.ownerOnly && mine(p.code));

  return (
    <div className="space-y-3 rounded-lg border border-white/10 p-4 bg-black/40">
      <Notice error={save.error} />
      <input className={`${inputClass} w-full`} placeholder={tr('rl.name')} maxLength={60} value={name} onChange={(e) => setName(e.target.value)} />
      <div className="max-h-80 overflow-y-auto divide-y divide-white/5">
        {rows.map((p) => {
          const cur = perms[p.code];
          const limit = mine(p.code);
          return (
            <div key={p.code} className="py-1.5 flex items-center justify-between gap-3">
              <div className="min-w-0"><p className="text-sm text-white">{p.description}</p><p className="text-[11px] font-mono text-white/40">{p.code}</p></div>
              <select className={selectClass} value={cur ?? ''} onChange={(e) => {
                const v = e.target.value as Scope | '';
                setPerms((prev) => { const n = { ...prev }; if (v) n[p.code] = v; else delete n[p.code]; return n; });
              }}>
                <option value="">{tr('rl.none')}</option>
                {p.scoped
                  ? SCOPES.filter((s) => rank(s) <= rank(limit)).map((s) => <option key={s} value={s}>{tr(`rl.scope.${s}`)}</option>)
                  : <option value="org">Ha</option>}
              </select>
            </div>
          );
        })}
      </div>
      <div className="flex gap-2">
        <button className={btnPrimary} disabled={name.trim().length < 2 || save.isPending} onClick={() => save.mutate(undefined as never, { onSuccess: onDone })}>{tr('c.save')}</button>
        <button className={btnGhost} onClick={onDone}>{tr('c.cancel')}</button>
      </div>
    </div>
  );
}

export function RolesTab({ access }: { access: MyAccess }) {
  const { t: tr } = useI18n();
  const { activeOrgId } = useAuth();
  const { data: roles = [] } = useRoles(activeOrgId);
  const manage = 'roles.manage' in access.permissions;
  const [editing, setEditing] = useState<RoleView | 'new' | null>(null);
  const del = useOrgMutation(activeOrgId, async (id: string) => api.delete(`/roles/${id}`), ['roles']);

  return (
    <div className="space-y-6">
      <Section title={tr('rl.title')} hint={tr('rl.hint')}>
        <Notice error={del.error} />
        {manage && editing === null && <button className={btnPrimary} onClick={() => setEditing('new')}>{tr('rl.new')}</button>}
        {editing && <RoleEditor access={access} initial={editing === 'new' ? undefined : editing} onDone={() => setEditing(null)} />}
        <ul className="divide-y divide-white/5">
          {roles.map((r) => (
            <li key={r.id} className="py-3 flex items-start justify-between gap-3">
              <div className="min-w-0">
                <p className="text-white font-medium">{roleLabel(tr, r.id, r.name)} {r.isSystem && <span className="ml-2 text-[11px] text-white/40">{tr('rl.system')}</span>}</p>
                <p className="text-xs text-white/50">{tr('rl.counts', { p: Object.keys(r.permissions).length, m: r.members })}</p>
              </div>
              {manage && !r.isSystem && (
                <div className="flex gap-2">
                  <button className={btnGhost} onClick={() => setEditing(r)}>{tr('rl.edit')}</button>
                  <button className={btnDanger} disabled={r.members > 0} title={r.members > 0 ? tr('rl.hasMembers') : ''} onClick={() => void askConfirm({ message: tr('rl.deleteConfirm', { name: r.name }), danger: true }).then((ok) => ok && del.mutate(r.id))}>{tr('c.delete')}</button>
                </div>
              )}
            </li>
          ))}
        </ul>
      </Section>
    </div>
  );
}
