import React, { useEffect, useMemo, useState } from 'react';
import { useNavigate } from 'react-router-dom';
import { Search, Plus, Loader2, X, History, MessageSquare, BarChart3, Kanban as KanbanIcon } from 'lucide-react';
import { Card } from '../components/ui/card';
import { Button } from '../components/ui/button';
import { Input } from '../components/ui/input';
import { useAuth } from '../lib/core/auth/AuthContext';
import { apiErrorMessage } from '../lib/api';
import { useDealHistory } from '../frontend/hooks/useDeals';
import { useCustomers } from '../frontend/hooks/useCustomers';
import {
  KanbanDeal, KanbanStage, useCreateDeal, useKanban, useLossReasons, useMoveDeal, usePipelines,
} from '../frontend/hooks/usePipelines';
import { FunnelReport } from './sales/FunnelReport';

const money = (n: number) => `$${Number(n || 0).toLocaleString()}`;
const field = 'w-full p-2.5 rounded-md bg-white/5 border border-white/10 text-white text-sm placeholder:text-white/30 focus:outline-none focus:border-indigo-500';

function Modal({ title, onClose, children }: { title: string; onClose: () => void; children: React.ReactNode }) {
  return (
    <div className="fixed inset-0 z-50 flex items-center justify-center p-4 bg-black/60 backdrop-blur-sm" role="dialog" aria-modal="true" aria-label={title}>
      <Card className="w-full max-w-md bg-[#0a0a0a] border-white/10 shadow-2xl">
        <div className="p-5 border-b border-white/10 flex justify-between items-center">
          <h2 className="text-lg font-bold text-white">{title}</h2>
          <Button variant="ghost" size="icon" onClick={onClose} aria-label="Yopish" className="size-8 text-white/50 hover:text-white rounded-full"><X className="size-4" /></Button>
        </div>
        <div className="p-5">{children}</div>
      </Card>
    </div>
  );
}

export function SalesPage() {
  const navigate = useNavigate();
  const { activeOrgId } = useAuth();
  const { data: pipelines = [] } = usePipelines(activeOrgId);
  const { data: reasons = [] } = useLossReasons(activeOrgId);
  const [pipelineId, setPipelineId] = useState<string | null>(null);
  const [view, setView] = useState<'board' | 'report'>('board');
  const [search, setSearch] = useState('');
  const [selectedId, setSelectedId] = useState<string | null>(null);
  const [move, setMove] = useState<{ deal: KanbanDeal; stage: KanbanStage } | null>(null);
  const [notes, setNotes] = useState('');
  const [lostReasonId, setLostReasonId] = useState('');
  const [lostNote, setLostNote] = useState('');
  const [creating, setCreating] = useState(false);

  useEffect(() => {
    if (!pipelineId && pipelines.length) setPipelineId((pipelines.find((p) => p.isDefault) ?? pipelines[0]).id);
    if (pipelineId && pipelines.length && !pipelines.some((p) => p.id === pipelineId)) setPipelineId(null);
  }, [pipelines, pipelineId]);

  const { data: board, isLoading, error } = useKanban(pipelineId);
  const { data: history = [], isLoading: historyLoading } = useDealHistory(selectedId);
  const moveDeal = useMoveDeal();

  const q = search.trim().toLowerCase();
  const stages = useMemo(() => (board?.stages ?? []).map((s) => ({
    ...s, deals: q ? s.deals.filter((d) => d.title.toLowerCase().includes(q) || (d.customerName ?? '').toLowerCase().includes(q)) : s.deals,
  })), [board, q]);
  const selected = stages.flatMap((s) => s.deals).find((d) => d.id === selectedId);

  const onDrop = (e: React.DragEvent, stage: KanbanStage) => {
    e.preventDefault();
    const id = e.dataTransfer.getData('text/plain');
    const deal = board?.stages.flatMap((s) => s.deals).find((d) => d.id === id);
    if (!deal || deal.stageId === stage.id) return;
    setMove({ deal, stage }); setNotes(''); setLostReasonId(''); setLostNote(''); moveDeal.reset();
  };

  const submitMove = (e: React.FormEvent) => {
    e.preventDefault();
    if (!move) return;
    const lost = move.stage.kind === 'lost';
    moveDeal.mutate({
      id: move.deal.id, stageId: move.stage.id, notes: notes.trim() || undefined,
      lostReasonId: lost ? lostReasonId : undefined, lostNote: lost ? lostNote.trim() || undefined : undefined,
    }, { onSuccess: () => { setSelectedId(move.deal.id); setMove(null); } });
  };

  return (
    <div className="space-y-6 h-full flex flex-col relative overflow-hidden">
      <div className="flex flex-col sm:flex-row justify-between items-start sm:items-center gap-4 shrink-0">
        <div>
          <h1 className="text-3xl font-display font-bold tracking-tight text-white glow-text">Savdo varonkasi</h1>
          <p className="text-white/60 mt-1 text-sm">Bitimlarni bosqichlar bo'yicha kuzating va boshqaring.</p>
        </div>
        <Button onClick={() => setCreating(true)} className="bg-indigo-500 hover:bg-indigo-600 text-white cursor-pointer"><Plus className="size-4 mr-2" />Yangi bitim</Button>
      </div>

      <div className="flex flex-col lg:flex-row gap-3 items-start lg:items-center shrink-0">
        <select aria-label="Varonka" value={pipelineId ?? ''} onChange={(e) => setPipelineId(e.target.value)} className="bg-black/40 border border-white/10 text-white text-sm rounded-md px-3 py-2">
          {pipelines.map((p) => <option key={p.id} value={p.id}>{p.name}{p.isDefault ? ' ★' : ''}</option>)}
        </select>
        <div className="relative w-full max-w-sm">
          <Search className="absolute left-3 top-1/2 -translate-y-1/2 size-4 text-white/40" />
          <Input placeholder="Bitim yoki mijoz bo'yicha qidirish…" className="pl-9 bg-black/40 border-white/10 text-white placeholder:text-white/30" value={search} onChange={(e) => setSearch(e.target.value)} />
        </div>
        <div className="flex rounded-md border border-white/10 overflow-hidden lg:ml-auto">
          <button onClick={() => setView('board')} className={`px-3 py-2 text-sm flex items-center gap-2 ${view === 'board' ? 'bg-white/10 text-white' : 'text-white/50 hover:text-white'}`}><KanbanIcon className="size-4" />Doska</button>
          <button onClick={() => setView('report')} className={`px-3 py-2 text-sm flex items-center gap-2 ${view === 'report' ? 'bg-white/10 text-white' : 'text-white/50 hover:text-white'}`}><BarChart3 className="size-4" />Hisobot</button>
        </div>
      </div>

      {view === 'report' ? (
        <div className="flex-1 overflow-y-auto custom-scrollbar pb-6"><FunnelReport pipelineId={pipelineId} /></div>
      ) : (
        <div className="flex-1 overflow-x-auto custom-scrollbar pb-4 min-h-[500px]">
          {isLoading || !pipelineId ? (
            <div className="flex h-80 items-center justify-center"><Loader2 className="size-8 animate-spin text-white/50" /></div>
          ) : error ? (
            <div className="p-12 text-center text-red-400">Bitimlarni yuklab bo'lmadi: {apiErrorMessage(error)}</div>
          ) : (
            <div className="flex gap-4 h-full min-w-max">
              {stages.map((stage) => (
                <div key={stage.id} onDragOver={(e) => e.preventDefault()} onDrop={(e) => onDrop(e, stage)}
                  className="glass-card w-80 flex flex-col gap-3 rounded-2xl p-4 shrink-0 hover:bg-black/20 transition-colors border-white/5">
                  <div className="flex flex-col gap-1 px-2 mb-2 pb-3 border-b border-white/10" style={{ borderBottomColor: stage.color + '66' }}>
                    <div className="flex items-center justify-between">
                      <h3 className="font-semibold text-sm tracking-wide text-white/90 flex items-center gap-2">
                        <span className="size-2.5 rounded-full" style={{ background: stage.color }} />{stage.name}
                      </h3>
                      <span className="text-xs text-white/50">{stage.count}</span>
                    </div>
                    <div className="flex items-center justify-between">
                      <p className="font-mono text-emerald-400 text-sm font-medium">{money(stage.total)}</p>
                      {stage.kind === 'open' && <span className="text-[10px] text-white/40">{stage.probability}% ehtimol</span>}
                    </div>
                  </div>
                  <div className="flex flex-col gap-3 overflow-y-auto custom-scrollbar flex-1 pr-1 min-h-[400px]">
                    {stage.deals.map((deal) => (
                      <div key={deal.id} draggable onDragStart={(e) => { e.dataTransfer.setData('text/plain', deal.id); e.dataTransfer.effectAllowed = 'move'; }}
                        onClick={() => setSelectedId(deal.id)}
                        className="p-4 rounded-xl bg-black/40 border border-white/5 hover:bg-black/60 transition-all cursor-pointer group">
                        <h4 className="font-semibold text-white text-sm group-hover:text-indigo-300 transition-colors">{deal.title}</h4>
                        <p className="text-xs text-white/50 mb-2 truncate">{deal.customerName || "Mijoz ko'rsatilmagan"}</p>
                        <div className="flex items-center justify-between mt-2 pt-3 border-t border-white/5">
                          <span className="font-mono text-sm font-medium text-emerald-400/90">{money(deal.value)}</span>
                          {deal.expectedClose && <span className="text-[10px] text-white/40">{new Date(deal.expectedClose).toLocaleDateString()}</span>}
                        </div>
                      </div>
                    ))}
                    {stage.deals.length === 0 && (
                      <div className="h-full flex items-center justify-center border border-dashed border-white/5 rounded-xl p-8 text-center text-white/20 text-xs">Bitimni shu yerga tashlang</div>
                    )}
                    {stage.count > stage.deals.length && !q && <p className="text-[11px] text-white/30 text-center">Yana {stage.count - stage.deals.length} ta bitim (eng yangi 50 tasi ko'rsatilgan)</p>}
                  </div>
                </div>
              ))}
            </div>
          )}
        </div>
      )}

      {move && (
        <Modal title="Bosqichni o'zgartirish" onClose={() => setMove(null)}>
          <form onSubmit={submitMove} className="space-y-4">
            <p className="text-sm text-white/60">«{move.deal.title}» bitimi <strong className="text-white">{move.deal.stage}</strong> → <strong className="text-white">{move.stage.name}</strong> bosqichiga o'tadi.</p>
            {move.stage.kind === 'lost' && (
              <>
                <div>
                  <label className="block text-xs text-white/70 mb-1 font-medium" htmlFor="lost-reason">Yo'qotish sababi *</label>
                  <select id="lost-reason" required value={lostReasonId} onChange={(e) => setLostReasonId(e.target.value)} className={field}>
                    <option value="">Sababni tanlang…</option>
                    {reasons.map((r) => <option key={r.id} value={r.id}>{r.name}</option>)}
                  </select>
                </div>
                <div>
                  <label className="block text-xs text-white/70 mb-1 font-medium" htmlFor="lost-note">Qo'shimcha izoh</label>
                  <textarea id="lost-note" maxLength={1000} value={lostNote} onChange={(e) => setLostNote(e.target.value)} className={`${field} h-16`} />
                </div>
              </>
            )}
            <div>
              <label className="block text-xs text-white/70 mb-1 font-medium" htmlFor="move-notes">Izoh (ixtiyoriy)</label>
              <textarea id="move-notes" maxLength={2000} value={notes} onChange={(e) => setNotes(e.target.value)} placeholder="Masalan: shartnoma yuborildi, imzo kutilmoqda…" className={`${field} h-20`} />
            </div>
            {moveDeal.error && <p role="alert" className="text-sm text-red-300">{apiErrorMessage(moveDeal.error)}</p>}
            <div className="flex justify-end gap-2">
              <Button type="button" variant="ghost" onClick={() => setMove(null)} className="text-white hover:bg-white/5">Bekor qilish</Button>
              <Button type="submit" disabled={moveDeal.isPending} className="bg-indigo-500 hover:bg-indigo-600 text-white cursor-pointer">{moveDeal.isPending ? 'Saqlanmoqda…' : "O'tkazish"}</Button>
            </div>
          </form>
        </Modal>
      )}

      {creating && pipelineId && <CreateDeal pipelineId={pipelineId} onClose={() => setCreating(false)} />}

      <aside className={`fixed top-0 right-0 h-full w-96 z-40 bg-[#0d0d11]/95 border-l border-white/10 backdrop-blur-xl shadow-2xl transition-transform duration-300 flex flex-col ${selected ? 'translate-x-0' : 'translate-x-full'}`} aria-hidden={!selected}>
        <div className="p-6 border-b border-white/10 flex justify-between items-center shrink-0">
          <h2 className="text-lg font-bold text-white font-display">Bitim</h2>
          <Button variant="ghost" size="icon" aria-label="Yopish" onClick={() => setSelectedId(null)} className="size-8 text-white/50 hover:text-white rounded-full bg-white/5"><X className="size-4" /></Button>
        </div>
        {selected && (
          <div className="flex-1 overflow-y-auto custom-scrollbar p-6 space-y-6">
            <div className="space-y-2">
              <h3 className="text-xl font-bold text-white">{selected.title}</h3>
              <p className="text-sm text-indigo-300">{selected.customerName || "Mijoz ko'rsatilmagan"}</p>
              <div className="grid grid-cols-2 gap-3 pt-3">
                <div className="p-3 bg-white/[0.02] border border-white/5 rounded-xl"><span className="text-[10px] text-white/40 block uppercase tracking-wider font-semibold">Summa</span><span className="font-mono text-emerald-400">{money(selected.value)}</span></div>
                <div className="p-3 bg-white/[0.02] border border-white/5 rounded-xl"><span className="text-[10px] text-white/40 block uppercase tracking-wider font-semibold">Bosqich</span><span className="text-sm text-white block truncate">{selected.stage}</span></div>
              </div>
              <Button variant="outline" className="w-full mt-2 bg-transparent border-white/10 text-white/70 hover:text-white" onClick={() => navigate(`/deals/${selected.id}`)}>To'liq sahifani ochish</Button>
            </div>
            <div className="space-y-3">
              <div className="flex items-center gap-2"><History className="size-4 text-white/70" /><h4 className="text-sm font-semibold text-white">Bosqichlar tarixi</h4></div>
              <div className="space-y-4 relative pl-4 border-l border-white/10 ml-2 pt-2">
                {historyLoading ? <Loader2 className="size-5 animate-spin text-white/30 mx-auto" /> : history.length === 0 ? <p className="text-xs text-white/40 italic">Tarix hali yo'q.</p> : history.map((h) => (
                  <div key={h.id} className="relative space-y-1">
                    <div className="absolute -left-[21px] top-1.5 size-2 rounded-full bg-white/20" />
                    <div className="flex justify-between text-[10px] text-white/40"><span>{new Date(h.timestamp).toLocaleString()}</span><span>{h.userId}</span></div>
                    <div className="p-3 bg-white/[0.01] border border-white/5 rounded-lg text-xs space-y-1.5">
                      <div className="text-white/80">{h.changes?.previousStage || '—'} → <span className="text-indigo-300">{h.changes?.newStage}</span></div>
                      {h.changes?.lostReason && <div className="text-red-300">Sabab: {h.changes.lostReason}</div>}
                      {h.changes?.notes && <div className="text-white/60 bg-black/20 p-2 rounded border border-white/5 flex gap-1.5"><MessageSquare className="size-3 text-indigo-400 shrink-0 mt-0.5" /><span className="italic">«{h.changes.notes}»</span></div>}
                    </div>
                  </div>
                ))}
              </div>
            </div>
          </div>
        )}
      </aside>
    </div>
  );
}

function CreateDeal({ pipelineId, onClose }: { pipelineId: string; onClose: () => void }) {
  const { data: customers } = useCustomers(1, 100);
  const create = useCreateDeal();
  const [title, setTitle] = useState('');
  const [value, setValue] = useState('');
  const [customerId, setCustomerId] = useState('');
  const [close, setClose] = useState('');
  const submit = (e: React.FormEvent) => {
    e.preventDefault();
    create.mutate({ title: title.trim(), value: value ? Number(value) : undefined, customerId: customerId || undefined, pipelineId, expectedClose: close || undefined }, { onSuccess: onClose });
  };
  return (
    <Modal title="Yangi bitim" onClose={onClose}>
      <form onSubmit={submit} className="space-y-3">
        <input required maxLength={200} placeholder="Bitim nomi *" value={title} onChange={(e) => setTitle(e.target.value)} className={field} />
        <input type="number" min={0} step="0.01" placeholder="Summa" value={value} onChange={(e) => setValue(e.target.value)} className={field} />
        <select value={customerId} onChange={(e) => setCustomerId(e.target.value)} className={field} aria-label="Mijoz">
          <option value="">Mijoz (ixtiyoriy)</option>
          {customers?.data.map((c) => <option key={c.id} value={c.id}>{c.name}</option>)}
        </select>
        <label className="block text-xs text-white/60">Kutilayotgan yopilish sanasi<input type="date" value={close} onChange={(e) => setClose(e.target.value)} className={`${field} mt-1`} /></label>
        {create.error && <p role="alert" className="text-sm text-red-300">{apiErrorMessage(create.error)}</p>}
        <div className="flex justify-end gap-2">
          <Button type="button" variant="ghost" onClick={onClose} className="text-white hover:bg-white/5">Bekor qilish</Button>
          <Button type="submit" disabled={create.isPending} className="bg-indigo-500 hover:bg-indigo-600 text-white cursor-pointer">Yaratish</Button>
        </div>
      </form>
    </Modal>
  );
}
export default SalesPage;
