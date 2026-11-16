import React, { useState } from 'react';
import { api } from '../../lib/api';
import { useAuth } from '../../lib/core/auth/AuthContext';
import { MyAccess, RoleView, Scope, useOrgMutation, usePermissionCatalog, useRoles } from '../../frontend/hooks/useOrgAdmin';
import { Section, Notice, selectClass, inputClass, btnPrimary, btnGhost, btnDanger } from './ui';

const SCOPES: Scope[] = ['own', 'team', 'org'];
const SCOPE_LABEL: Record<Scope, string> = { own: "O'ziniki", team: 'Jamoasi', org: 'Butun korxona' };
const rank = (s: Scope) => SCOPES.indexOf(s);

function RoleEditor({ initial, access, onDone }: { initial?: RoleView; access: MyAccess; onDone: () => void }) {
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
      <input className={`${inputClass} w-full`} placeholder="Rol nomi" maxLength={60} value={name} onChange={(e) => setName(e.target.value)} />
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
                <option value="">Yo'q</option>
                {p.scoped
                  ? SCOPES.filter((s) => rank(s) <= rank(limit)).map((s) => <option key={s} value={s}>{SCOPE_LABEL[s]}</option>)
                  : <option value="org">Ha</option>}
              </select>
            </div>
          );
        })}
      </div>
      <div className="flex gap-2">
        <button className={btnPrimary} disabled={name.trim().length < 2 || save.isPending} onClick={() => save.mutate(undefined as never, { onSuccess: onDone })}>Saqlash</button>
        <button className={btnGhost} onClick={onDone}>Bekor qilish</button>
      </div>
    </div>
  );
}

export function RolesTab({ access }: { access: MyAccess }) {
  const { activeOrgId } = useAuth();
  const { data: roles = [] } = useRoles(activeOrgId);
  const manage = 'roles.manage' in access.permissions;
  const [editing, setEditing] = useState<RoleView | 'new' | null>(null);
  const del = useOrgMutation(activeOrgId, async (id: string) => api.delete(`/roles/${id}`), ['roles']);

  return (
    <div className="space-y-6">
      <Section title="Rollar" hint="Tizim rollari hammada bir xil va o'zgarmaydi. Maxsus rollarni korxona o'zi sozlaydi: har ruxsat uchun ko'lam (o'ziniki / jamoasi / butun korxona) tanlanadi.">
        <Notice error={del.error} />
        {manage && editing === null && <button className={btnPrimary} onClick={() => setEditing('new')}>Yangi maxsus rol</button>}
        {editing && <RoleEditor access={access} initial={editing === 'new' ? undefined : editing} onDone={() => setEditing(null)} />}
        <ul className="divide-y divide-white/5">
          {roles.map((r) => (
            <li key={r.id} className="py-3 flex items-start justify-between gap-3">
              <div className="min-w-0">
                <p className="text-white font-medium">{r.name} {r.isSystem && <span className="ml-2 text-[11px] text-white/40">tizim roli</span>}</p>
                <p className="text-xs text-white/50">{Object.keys(r.permissions).length} ta ruxsat · {r.members} ta a'zo</p>
              </div>
              {manage && !r.isSystem && (
                <div className="flex gap-2">
                  <button className={btnGhost} onClick={() => setEditing(r)}>Tahrirlash</button>
                  <button className={btnDanger} disabled={r.members > 0} title={r.members > 0 ? "A'zolar biriktirilgan" : ''} onClick={() => confirm(`${r.name} rolini o'chiramizmi?`) && del.mutate(r.id)}>O'chirish</button>
                </div>
              )}
            </li>
          ))}
        </ul>
      </Section>
    </div>
  );
}
