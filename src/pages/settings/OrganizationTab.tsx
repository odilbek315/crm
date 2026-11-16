import React, { useState } from 'react';
import { api } from '../../lib/api';
import { useAuth } from '../../lib/core/auth/AuthContext';
import { MyAccess, useMembers, useOrgMutation, useOrgSettings } from '../../frontend/hooks/useOrgAdmin';
import { Section, Notice, selectClass, inputClass, btnDanger } from './ui';

function Toggle({ label, hint, checked, disabled, onChange }: { label: string; hint: string; checked: boolean; disabled: boolean; onChange: (v: boolean) => void }) {
  return (
    <label className="flex items-start justify-between gap-4 py-2 cursor-pointer">
      <span><span className="block text-sm text-white">{label}</span><span className="block text-xs text-white/50">{hint}</span></span>
      <input type="checkbox" className="mt-1 size-4 accent-sky-500" checked={checked} disabled={disabled} onChange={(e) => onChange(e.target.checked)} />
    </label>
  );
}

export function OrganizationTab({ access }: { access: MyAccess }) {
  const { activeOrgId, user, refreshMe } = useAuth();
  const { data: settings } = useOrgSettings(activeOrgId);
  const { data: members = [] } = useMembers(activeOrgId);
  const canSettings = 'org.settings' in access.permissions;
  const patch = useOrgMutation(activeOrgId, async (body: object) => api.patch('/org/settings', body), ['settings', 'access']);
  const [target, setTarget] = useState('');
  const [password, setPassword] = useState('');
  const transfer = useOrgMutation(activeOrgId, async () => api.post('/org/transfer-ownership', { userId: target, password }), ['members', 'access']);
  const leave = useOrgMutation(activeOrgId, async () => api.post('/org/leave'), []);

  return (
    <div className="space-y-6">
      <Section title="Korxona sozlamalari">
        <Notice error={patch.error} />
        {settings && (
          <div className="divide-y divide-white/5">
            <Toggle label="Ikki bosqichli kirish majburiy" hint="Yoqilsa, MFAsiz a'zolar bu korxonaga kira olmaydi (boshqa korxonalarga ta'sir qilmaydi). Avval o'zingizda MFA yoqilgan bo'lishi kerak."
              checked={settings.mfaRequired} disabled={!canSettings} onChange={(v) => patch.mutate({ mfaRequired: v })} />
            <Toggle label="Vazifalar umumiy ro'yxatda ko'rinsin" hint="A'zolarning «barcha korxonalardagi vazifalarim» ko'rinishida shu korxona vazifalari chiqadimi."
              checked={settings.crossOrgTasksEnabled} disabled={!canSettings} onChange={(v) => patch.mutate({ crossOrgTasksEnabled: v })} />
            <Toggle label="Jamoa ko'lami quyi jamoalarni ham qamrasin" hint="«Jamoasi» ko'lamidagi ruxsatlar a'zoning quyi jamoalariga ham tegadi."
              checked={settings.teamScopeIncludesChildren} disabled={!canSettings} onChange={(v) => patch.mutate({ teamScopeIncludesChildren: v })} />
            <Toggle label="Sun'iy intellekt (AI) yoqilgan" hint="Bitim va mijoz xulosalari tashqi AI xizmatiga (Gemini) yuboriladi. Aloqa ma'lumotlari (email, telefon) yuborilmaydi. O'chirsangiz AI tugmalari ishlamaydi."
              checked={settings.aiEnabled} disabled={!canSettings} onChange={(v) => patch.mutate({ aiEnabled: v })} />
          </div>
        )}
      </Section>

      {access.isOwner ? (
        <Section title="Ownerlikni topshirish" hint="Korxonada faqat bitta Owner bo'ladi. Topshirgach siz Admin bo'lib qolasiz. Tasdiqlash uchun parolingiz so'raladi.">
          <Notice error={transfer.error} />
          <div className="flex flex-wrap gap-2">
            <select className={selectClass} value={target} onChange={(e) => setTarget(e.target.value)}>
              <option value="">A'zoni tanlang…</option>
              {members.filter((m) => m.userId !== user?.id).map((m) => <option key={m.userId} value={m.userId}>{m.name} ({m.email})</option>)}
            </select>
            <input className={inputClass} type="password" placeholder="Parolingiz" autoComplete="current-password" value={password} onChange={(e) => setPassword(e.target.value)} />
            <button className={btnDanger} disabled={!target || !password || transfer.isPending}
              onClick={() => confirm('Ownerlikni topshirishni tasdiqlaysizmi?') && transfer.mutate(undefined as never, { onSuccess: () => { setPassword(''); refreshMe(); } })}>Topshirish</button>
          </div>
        </Section>
      ) : (
        <Section title="Korxonadan chiqish">
          <Notice error={leave.error} />
          <button className={btnDanger} onClick={() => confirm('Bu korxonadan chiqasizmi?') && leave.mutate(undefined as never, { onSuccess: () => refreshMe() })}>Chiqish</button>
        </Section>
      )}
    </div>
  );
}
