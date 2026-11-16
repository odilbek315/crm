import { useState } from 'react';
import { api } from '../../lib/api';
import { useAuth } from '../../lib/core/auth/AuthContext';
import { MyAccess } from '../../frontend/hooks/useOrgAdmin';
import { Pipeline, PipelineStage, StageKind, useLossReasons, usePipelineMutation, usePipelines } from '../../frontend/hooks/usePipelines';
import { Section, Notice, selectClass, inputClass, btnPrimary, btnGhost, btnDanger } from './ui';

const KIND_LABEL: Record<StageKind, string> = { open: 'Ochiq', won: 'Yutildi', lost: "Yo'qotildi" };

function StageRow({ p, s, i, last, manage, onError }: { p: Pipeline; s: PipelineStage; i: number; last: boolean; manage: boolean; onError: (e: unknown) => void }) {
  const [name, setName] = useState(s.name);
  const [prob, setProb] = useState(String(s.probability));
  const [color, setColor] = useState(s.color);
  const upd = usePipelineMutation((body: object) => api.patch(`/pipelines/${p.id}/stages/${s.id}`, body));
  const del = usePipelineMutation(() => api.delete(`/pipelines/${p.id}/stages/${s.id}`));
  const reorder = usePipelineMutation((ids: string[]) => api.put(`/pipelines/${p.id}/stages/order`, { ids }));
  const swap = (d: number) => { const ids = p.stages.map((x) => x.id); [ids[i], ids[i + d]] = [ids[i + d], ids[i]]; reorder.mutate(ids, { onError }); };
  const dirty = name.trim() !== s.name || Number(prob) !== s.probability || color !== s.color;
  return (
    <div className="flex flex-wrap items-center gap-2 py-1.5 border-b border-white/5">
      <input type="color" aria-label="Rang" disabled={!manage} value={color} onChange={(e) => setColor(e.target.value)} className="size-7 bg-transparent border-0 p-0" />
      <input className={`${inputClass} w-48`} aria-label="Bosqich nomi" disabled={!manage} maxLength={100} value={name} onChange={(e) => setName(e.target.value)} />
      <span className="text-xs text-white/50 w-20">{KIND_LABEL[s.kind]}</span>
      <label className="text-xs text-white/50 flex items-center gap-1">Ehtimol
        <input className={`${inputClass} w-16`} type="number" min={0} max={100} disabled={!manage || s.kind !== 'open'} value={prob} onChange={(e) => setProb(e.target.value)} />%
      </label>
      <span className="text-xs text-white/40">{s.dealCount ?? 0} ta bitim</span>
      {manage && (
        <div className="ml-auto flex gap-1">
          <button className={btnGhost} disabled={i === 0} onClick={() => swap(-1)} aria-label="Yuqoriga">↑</button>
          <button className={btnGhost} disabled={last} onClick={() => swap(1)} aria-label="Pastga">↓</button>
          {dirty && <button className={btnPrimary} onClick={() => upd.mutate({ name: name.trim(), probability: Number(prob), color }, { onError })}>Saqlash</button>}
          <button className={btnDanger} onClick={() => del.mutate(undefined as never, { onError })}>O'chirish</button>
        </div>
      )}
    </div>
  );
}

function PipelineCard({ p, manage, onError }: { p: Pipeline; manage: boolean; onError: (e: unknown) => void }) {
  const [name, setName] = useState(p.name);
  const [stageName, setStageName] = useState('');
  const [kind, setKind] = useState<StageKind>('open');
  const rename = usePipelineMutation((n: string) => api.patch(`/pipelines/${p.id}`, { name: n }));
  const makeDefault = usePipelineMutation(() => api.patch(`/pipelines/${p.id}`, { isDefault: true }));
  const archive = usePipelineMutation(() => api.delete(`/pipelines/${p.id}`));
  const addStage = usePipelineMutation(() => api.post(`/pipelines/${p.id}/stages`, { name: stageName.trim(), kind }));
  return (
    <Section title={`${p.name}${p.isDefault ? ' · asosiy' : ''}`} hint="Bitimlar shu bosqichlar bo'ylab harakatlanadi. Yutildi va Yo'qotildi bosqichlari yopuvchi hisoblanadi.">
      {manage && (
        <div className="flex flex-wrap gap-2">
          <input className={inputClass} aria-label="Varonka nomi" maxLength={100} value={name} onChange={(e) => setName(e.target.value)} />
          {name.trim() !== p.name && <button className={btnPrimary} onClick={() => rename.mutate(name.trim(), { onError })}>Nomini saqlash</button>}
          {!p.isDefault && <button className={btnGhost} onClick={() => makeDefault.mutate(undefined as never, { onError })}>Asosiy qilish</button>}
          {!p.isDefault && <button className={btnDanger} onClick={() => archive.mutate(undefined as never, { onError })}>Arxivlash</button>}
        </div>
      )}
      <div>{p.stages.map((s, i) => <StageRow key={s.id + s.name + s.color + s.probability} p={p} s={s} i={i} last={i === p.stages.length - 1} manage={manage} onError={onError} />)}</div>
      {manage && (
        <form className="flex flex-wrap gap-2" onSubmit={(e) => { e.preventDefault(); addStage.mutate(undefined as never, { onError, onSuccess: () => setStageName('') }); }}>
          <input className={inputClass} placeholder="Yangi bosqich nomi" maxLength={100} value={stageName} onChange={(e) => setStageName(e.target.value)} />
          <select className={selectClass} value={kind} onChange={(e) => setKind(e.target.value as StageKind)} aria-label="Bosqich turi">
            {(Object.keys(KIND_LABEL) as StageKind[]).map((k) => <option key={k} value={k}>{KIND_LABEL[k]}</option>)}
          </select>
          <button className={btnPrimary} disabled={!stageName.trim()}>Bosqich qo'shish</button>
        </form>
      )}
    </Section>
  );
}

export function PipelinesTab({ access }: { access: MyAccess }) {
  const { activeOrgId } = useAuth();
  const { data: pipelines = [] } = usePipelines(activeOrgId);
  const { data: reasons = [] } = useLossReasons(activeOrgId);
  const manage = 'pipelines.manage' in access.permissions;
  const [error, setError] = useState<unknown>(null);
  const [pName, setPName] = useState('');
  const [reason, setReason] = useState('');
  const addPipeline = usePipelineMutation(() => api.post('/pipelines', { name: pName.trim() }));
  const addReason = usePipelineMutation(() => api.post('/loss-reasons', { name: reason.trim() }));
  const delReason = usePipelineMutation((id: string) => api.delete(`/loss-reasons/${id}`));
  const renameReason = usePipelineMutation((a: { id: string; name: string }) => api.patch(`/loss-reasons/${a.id}`, { name: a.name }));

  return (
    <div className="space-y-6">
      <Notice error={error} />
      {!manage && <p className="text-sm text-white/50">Varonkalarni faqat boshqarish huquqi bor foydalanuvchi o'zgartira oladi.</p>}
      {pipelines.map((p) => <PipelineCard key={p.id} p={p} manage={manage} onError={setError} />)}
      {manage && (
        <Section title="Yangi varonka" hint="Masalan: «Xizmatlar», «Ulgurji savdo». Boshlang'ich bosqichlarni keyin o'zgartirasiz.">
          <form className="flex gap-2" onSubmit={(e) => { e.preventDefault(); setError(null); addPipeline.mutate(undefined as never, { onError: setError, onSuccess: () => setPName('') }); }}>
            <input className={inputClass} placeholder="Varonka nomi" maxLength={100} value={pName} onChange={(e) => setPName(e.target.value)} />
            <button className={btnPrimary} disabled={!pName.trim()}>Yaratish</button>
          </form>
        </Section>
      )}
      <Section title="Yo'qotish sabablari" hint="Bitim «Yo'qotildi» bosqichiga o'tkazilganda shulardan biri majburiy tanlanadi.">
        <ul className="space-y-1">
          {reasons.map((r) => (
            <li key={r.id} className="flex items-center gap-2 py-1 border-b border-white/5">
              <ReasonName id={r.id} name={r.name} manage={manage} onSave={(name) => renameReason.mutate({ id: r.id, name }, { onError: setError })} />
              {manage && <button className={`${btnDanger} ml-auto`} onClick={() => delReason.mutate(r.id, { onError: setError })}>Arxivlash</button>}
            </li>
          ))}
        </ul>
        {manage && (
          <form className="flex gap-2" onSubmit={(e) => { e.preventDefault(); addReason.mutate(undefined as never, { onError: setError, onSuccess: () => setReason('') }); }}>
            <input className={inputClass} placeholder="Yangi sabab" maxLength={100} value={reason} onChange={(e) => setReason(e.target.value)} />
            <button className={btnPrimary} disabled={!reason.trim()}>Qo'shish</button>
          </form>
        )}
      </Section>
    </div>
  );
}

function ReasonName({ name, manage, onSave }: { id: string; name: string; manage: boolean; onSave: (n: string) => void }) {
  const [v, setV] = useState(name);
  return (
    <>
      <input className={`${inputClass} w-64`} aria-label="Sabab nomi" disabled={!manage} maxLength={100} value={v} onChange={(e) => setV(e.target.value)} />
      {manage && v.trim() && v.trim() !== name && <button className={btnPrimary} onClick={() => onSave(v.trim())}>Saqlash</button>}
    </>
  );
}
