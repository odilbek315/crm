import React, { useEffect, useMemo, useState } from 'react';
import { DateInput } from '../components/DateInput';
import { dataLabel } from '../lib/i18n-util';
import { useCan } from '../frontend/hooks/useCan';
import { Link, useNavigate } from 'react-router-dom';
import { createPortal } from 'react-dom';
import { Search, Plus, Loader2, X, History, MessageSquare, BarChart3, Kanban as KanbanIcon } from 'lucide-react';
import { Card } from '../components/ui/card';
import { Button } from '../components/ui/button';
import { Input } from '../components/ui/input';
import { useAuth } from '../lib/core/auth/AuthContext';
import { apiErrorMessage } from '../lib/api';
import { useDealHistory } from '../frontend/hooks/useDeals';
import {
  KanbanDeal, KanbanStage, useCreateDeal, useKanban, usePipelines,
} from '../frontend/hooks/usePipelines';
import { MoveStageDialog, StagePicker } from '../components/MoveStageDialog';
import { CustomerSelect } from '../components/RemoteSelect';
import { Modal as Dialog } from '../components/ui/dialog';
import { useNewParam } from '../lib/useNewParam';
import { FunnelReport } from './sales/FunnelReport';
import { useI18n } from '../lib/i18n';
import { useMoney } from '../lib/money';
import { CurrencySelect } from '../components/CurrencySelect';

const field = 'w-full p-2.5 rounded-md bg-white/5 border border-white/10 text-white text-sm placeholder:text-white/30 focus:outline-none focus:border-indigo-500';

function Modal({ title, onClose, children }: { title: string; onClose: () => void; children: React.ReactNode }) {
  return <Dialog title={title} onClose={onClose}><div className="p-5">{children}</div></Dialog>;
}

export function SalesPage() {
  const can = useCan();
  const { money } = useMoney();
  const { t: tr } = useI18n();
  const navigate = useNavigate();
  const { activeOrgId } = useAuth();
  const { data: pipelines = [], isLoading: pipelinesLoading, error: pipelinesError, refetch: refetchPipelines } = usePipelines(activeOrgId);
  const [pipelineId, setPipelineId] = useState<string | null>(null);
  const [view, setView] = useState<'board' | 'report'>('board');
  const [search, setSearch] = useState('');
  const [selectedId, setSelectedId] = useState<string | null>(null);
  const [move, setMove] = useState<{ deal: KanbanDeal; stage: KanbanStage } | null>(null);
  const [creating, setCreating] = useState(false);
  useNewParam(() => setCreating(true), can('deals.write'));

  useEffect(() => {
    if (!pipelineId && pipelines.length) setPipelineId((pipelines.find((p) => p.isDefault) ?? pipelines[0]).id);
    if (pipelineId && pipelines.length && !pipelines.some((p) => p.id === pipelineId)) setPipelineId(null);
  }, [pipelines, pipelineId]);

  const { data: board, isLoading, error } = useKanban(pipelineId);
  const { data: history = [], isLoading: historyLoading } = useDealHistory(selectedId);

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
    setMove({ deal, stage });
  };
  // Sudrashsiz o'tkazish (klaviatura, telefon): kartadagi ro'yxatdan bosqich tanlanadi
  const pickStage = (deal: KanbanDeal, stageId: string) => {
    const stage = board?.stages.find((s) => s.id === stageId);
    if (stage && stage.id !== deal.stageId) setMove({ deal, stage });
  };
  useEffect(() => {
    if (!selectedId || move) return;
    const onKey = (e: KeyboardEvent) => { if (e.key === 'Escape') setSelectedId(null); };
    document.addEventListener('keydown', onKey);
    return () => document.removeEventListener('keydown', onKey);
  }, [selectedId, move]);
  const noPipelines = !pipelinesLoading && !pipelinesError && pipelines.length === 0;

  return (
    <div className="space-y-6 h-full flex flex-col relative overflow-hidden">
      <div className="flex flex-col sm:flex-row justify-between items-start sm:items-center gap-4 shrink-0">
        <div>
          <h1 className="text-3xl font-display font-bold tracking-tight text-white glow-text">{tr('sl.title')}</h1>
          <p className="text-white/60 mt-1 text-sm">{tr('sl.sub')}</p>
        </div>
        {can('deals.write') && (<Button onClick={() => setCreating(true)} className="bg-indigo-500 hover:bg-indigo-600 text-white cursor-pointer"><Plus className="size-4 mr-2" />{tr('sl.newDeal')}</Button>)}
      </div>

      <div className="flex flex-col lg:flex-row gap-3 items-start lg:items-center shrink-0">
        <select aria-label={tr('sl.pipeline')} value={pipelineId ?? ''} onChange={(e) => setPipelineId(e.target.value)} className="bg-black/40 border border-white/10 text-white text-sm rounded-md px-3 py-2">
          {pipelines.map((p) => <option key={p.id} value={p.id}>{dataLabel(tr, p.name)}{p.isDefault ? ' ★' : ''}</option>)}
        </select>
        <div className="relative w-full max-w-sm">
          <Search className="absolute left-3 top-1/2 -translate-y-1/2 size-4 text-white/40" />
          <Input placeholder={tr('sl.search')} className="pl-9 bg-black/40 border-white/10 text-white placeholder:text-white/30" value={search} onChange={(e) => setSearch(e.target.value)} />
        </div>
        <div className="flex rounded-md border border-white/10 overflow-hidden lg:ml-auto">
          <button onClick={() => setView('board')} className={`px-3 py-2 text-sm flex items-center gap-2 ${view === 'board' ? 'bg-white/10 text-white' : 'text-white/50 hover:text-white'}`}><KanbanIcon className="size-4" />{tr('sl.board')}</button>
          <button onClick={() => setView('report')} className={`px-3 py-2 text-sm flex items-center gap-2 ${view === 'report' ? 'bg-white/10 text-white' : 'text-white/50 hover:text-white'}`}><BarChart3 className="size-4" />{tr('sl.report')}</button>
        </div>
      </div>

      {view === 'report' ? (
        <div className="flex-1 overflow-y-auto custom-scrollbar pb-6"><FunnelReport pipelineId={pipelineId} /></div>
      ) : (
        <div className="flex-1 overflow-x-auto custom-scrollbar pb-4 min-h-[500px]">
          {pipelinesError ? (
            <div className="p-12 text-center space-y-3" role="alert">
              <p className="text-red-400">{tr('sl.pipelinesErr', { msg: apiErrorMessage(pipelinesError) })}</p>
              <Button variant="ghost" onClick={() => refetchPipelines()} className="text-white border border-white/10 hover:bg-white/5">{tr('db.retry')}</Button>
            </div>
          ) : noPipelines ? (
            <div className="p-12 text-center space-y-3" data-testid="no-pipelines">
              <p className="text-white/60">{tr('sl.noPipelines')}</p>
              <Link to="/settings?tab=pipelines" className="inline-block text-sm text-sky-400 hover:underline">{tr('sl.createPipeline')}</Link>
            </div>
          ) : isLoading || !pipelineId ? (
            <div className="flex h-80 items-center justify-center"><Loader2 className="size-8 animate-spin text-white/50" /></div>
          ) : error ? (
            <div className="p-12 text-center text-red-400">{tr('sl.loadErr', { msg: apiErrorMessage(error) })}</div>
          ) : (
            <div className="flex gap-4 h-full min-w-max">
              {stages.map((stage) => (
                <div key={stage.id} onDragOver={(e) => e.preventDefault()} onDrop={(e) => onDrop(e, stage)}
                  className="glass-card w-80 flex flex-col gap-3 rounded-2xl p-4 shrink-0 hover:bg-black/20 transition-colors border-white/5">
                  <div className="flex flex-col gap-1 px-2 mb-2 pb-3 border-b border-white/10" style={{ borderBottomColor: stage.color + '66' }}>
                    <div className="flex items-center justify-between">
                      <h3 className="font-semibold text-sm tracking-wide text-white/90 flex items-center gap-2">
                        <span className="size-2.5 rounded-full" style={{ background: stage.color }} />{dataLabel(tr, stage.name)}
                      </h3>
                      <span className="text-xs text-white/50">{stage.count}</span>
                    </div>
                    <div className="flex items-center justify-between">
                      <p className="font-mono text-emerald-400 text-sm font-medium">{money(stage.total)}</p>
                      {stage.kind === 'open' && <span className="text-[11px] text-white/40">{tr('sl.prob', { p: stage.probability })}</span>}
                    </div>
                  </div>
                  <div className="flex flex-col gap-3 overflow-y-auto custom-scrollbar flex-1 pr-1 min-h-[400px]">
                    {stage.deals.map((deal) => (
                      <div key={deal.id} draggable={can('deals.write')} onDragStart={(e) => { e.dataTransfer.setData('text/plain', deal.id); e.dataTransfer.effectAllowed = 'move'; }}
                        onClick={() => setSelectedId(deal.id)}
                        role="button" tabIndex={0} aria-label={deal.title} data-testid="deal-card"
                        onKeyDown={(e) => { if (e.target === e.currentTarget && (e.key === 'Enter' || e.key === ' ')) { e.preventDefault(); setSelectedId(deal.id); } }}
                        className="p-4 rounded-xl bg-black/40 border border-white/5 hover:bg-black/60 transition-all cursor-pointer group focus:outline-none focus-visible:ring-2 focus-visible:ring-indigo-400/60">
                        <h4 className="font-semibold text-white text-sm group-hover:text-indigo-300 transition-colors">{deal.title}</h4>
                        <p className="text-xs text-white/50 mb-2 truncate">{deal.customerName || tr('sl.noCustomer')}</p>
                        <div className="flex items-center justify-between mt-2 pt-3 border-t border-white/5">
                          <span className="font-mono text-sm font-medium text-emerald-400/90">{money(deal.value, deal.currency)}</span>
                          {deal.expectedClose && <span className="text-[11px] text-white/40">{new Date(deal.expectedClose).toLocaleDateString()}</span>}
                        </div>
                        {can('deals.write') && (
                          <div className="mt-3"><StagePicker stages={board?.stages ?? []} currentId={deal.stageId} onPick={(sid) => pickStage(deal, sid)} testId="deal-stage-picker" /></div>
                        )}
                      </div>
                    ))}
                    {stage.deals.length === 0 && (
                      <div className="h-full flex items-center justify-center border border-dashed border-white/10 rounded-xl p-8 text-center text-white/50 text-xs">{tr('sl.drop')}</div>
                    )}
                    {stage.count > stage.deals.length && !q && <p className="text-[11px] text-white/30 text-center">{tr('sl.more', { n: stage.count - stage.deals.length })}</p>}
                  </div>
                </div>
              ))}
            </div>
          )}
        </div>
      )}

      {move && <MoveStageDialog deal={move.deal} stage={move.stage} onClose={() => setMove(null)} onDone={() => setSelectedId(move.deal.id)} />}

      {creating && pipelineId && <CreateDeal pipelineId={pipelineId} onClose={() => setCreating(false)} />}

      {createPortal(<aside className={`fixed top-0 right-0 h-full w-full sm:w-96 z-[56] bg-surface/95 border-l border-white/10 backdrop-blur-xl shadow-2xl transition-transform duration-300 flex flex-col ${selected ? 'translate-x-0' : 'translate-x-full'}`} aria-hidden={!selected} inert={!selected} aria-label={tr('sl.deal')}>
        <div className="p-6 border-b border-white/10 flex justify-between items-center shrink-0">
          <h2 className="text-lg font-bold text-white font-display">{tr('sl.deal')}</h2>
          <Button variant="ghost" size="icon" aria-label={tr('sl.close')} onClick={() => setSelectedId(null)} className="size-8 text-white/50 hover:text-white rounded-full bg-white/5"><X className="size-4" /></Button>
        </div>
        {selected && (
          <div className="flex-1 overflow-y-auto custom-scrollbar p-6 space-y-6">
            <div className="space-y-2">
              <h3 className="text-xl font-bold text-white">{selected.title}</h3>
              <p className="text-sm text-indigo-300">{selected.customerName || tr('sl.noCustomer')}</p>
              <div className="grid grid-cols-2 gap-3 pt-3">
                <div className="p-3 bg-white/[0.02] border border-white/5 rounded-xl"><span className="text-[11px] text-white/40 block uppercase tracking-wider font-semibold">{tr('sl.amount')}</span><span className="font-mono text-emerald-400">{money(selected.value, selected.currency)}</span></div>
                <div className="p-3 bg-white/[0.02] border border-white/5 rounded-xl"><span className="text-[11px] text-white/40 block uppercase tracking-wider font-semibold">{tr('sl.stage')}</span><span className="text-sm text-white block truncate">{selected.stage}</span></div>
              </div>
              <Button variant="outline" className="w-full mt-2 bg-transparent border-white/10 text-white/70 hover:text-white" onClick={() => navigate(`/deals/${selected.id}`)}>{tr('sl.openFull')}</Button>
            </div>
            {can('deals.write') && (
              <div>
                <label htmlFor="panel-stage" className="block text-[11px] text-white/40 uppercase tracking-wider font-semibold mb-1">{tr('sl.moveTo')}</label>
                <StagePicker id="panel-stage" stages={board?.stages ?? []} currentId={selected.stageId} onPick={(sid) => pickStage(selected, sid)} className="w-full h-9 rounded-md bg-black/40 border border-white/10 text-white text-sm px-2" />
              </div>
            )}
            <div className="space-y-3">
              <div className="flex items-center gap-2"><History className="size-4 text-white/70" /><h4 className="text-sm font-semibold text-white">{tr('sl.history')}</h4></div>
              <div className="space-y-4 relative pl-4 border-l border-white/10 ml-2 pt-2">
                {historyLoading ? <Loader2 className="size-5 animate-spin text-white/30 mx-auto" /> : history.length === 0 ? <p className="text-xs text-white/40 italic">{tr('sl.noHistory')}</p> : history.map((h) => (
                  <div key={h.id} className="relative space-y-1">
                    <div className="absolute -left-[21px] top-1.5 size-2 rounded-full bg-white/20" />
                    <div className="flex justify-between text-[11px] text-white/40"><span>{new Date(h.timestamp).toLocaleString()}</span><span>{h.userId}</span></div>
                    <div className="p-3 bg-white/[0.01] border border-white/5 rounded-lg text-xs space-y-1.5">
                      <div className="text-white/80">{h.changes?.previousStage || '—'} → <span className="text-indigo-300">{h.changes?.newStage}</span></div>
                      {h.changes?.lostReason && <div className="text-red-300">{tr('sl.reasonLbl', { r: h.changes.lostReason })}</div>}
                      {h.changes?.notes && <div className="text-white/60 bg-black/20 p-2 rounded border border-white/5 flex gap-1.5"><MessageSquare className="size-3 text-indigo-400 shrink-0 mt-0.5" /><span className="italic">«{h.changes.notes}»</span></div>}
                    </div>
                  </div>
                ))}
              </div>
            </div>
          </div>
        )}
      </aside>, document.body)}
    </div>
  );
}

function CreateDeal({ pipelineId, onClose }: { pipelineId: string; onClose: () => void }) {
  const { t: tr } = useI18n();
  const create = useCreateDeal();
  const [title, setTitle] = useState('');
  const [value, setValue] = useState('');
  const { currency: base } = useMoney();
  const [picked, setPicked] = useState('');
  const currency = picked || base;
  const [customerId, setCustomerId] = useState('');
  const [close, setClose] = useState('');
  const submit = (e: React.FormEvent) => {
    e.preventDefault();
    create.mutate({ title: title.trim(), value: value ? Number(value) : undefined, currency, customerId: customerId || undefined, pipelineId, expectedClose: close || undefined }, { onSuccess: onClose });
  };
  return (
    <Modal title={tr('sl.newDeal')} onClose={onClose}>
      <form onSubmit={submit} className="space-y-3">
        <input required maxLength={200} placeholder={tr('sl.dealName')} value={title} onChange={(e) => setTitle(e.target.value)} className={field} />
        <div className="flex gap-2">
          <input type="number" min={0} step="any" placeholder={tr('sl.amountPh')} value={value} onChange={(e) => setValue(e.target.value)} className={field} />
          <CurrencySelect short value={currency} onChange={setPicked} className={`${field} !w-28`} />
        </div>
        <CustomerSelect value={customerId} onChange={(v) => setCustomerId(v)} className={field} ariaLabel={tr('sl.customer')} placeholder={tr('sl.customerOpt')} testId="deal-customer" />
        <label className="block text-xs text-white/60">{tr('sl.expected')}<span className="block mt-1"><DateInput value={close} onChange={setClose} className={field} /></span></label>
        {create.error && <p role="alert" className="text-sm text-red-300">{apiErrorMessage(create.error)}</p>}
        <div className="flex justify-end gap-2">
          <Button type="button" variant="ghost" onClick={onClose} className="text-white hover:bg-white/5">{tr('c.cancel')}</Button>
          <Button type="submit" disabled={create.isPending} className="bg-indigo-500 hover:bg-indigo-600 text-white cursor-pointer">{tr('pl.create')}</Button>
        </div>
      </form>
    </Modal>
  );
}
export default SalesPage;
