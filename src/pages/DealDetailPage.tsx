import { useState } from 'react';
import { dataLabel } from '../lib/i18n-util';
import { formatDate } from '../lib/locale';
import { useNavigate } from 'react-router-dom';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { FormModal, toBody, type FormValues } from '../components/FormModal';
import { apiErrorMessage } from '../lib/api';
import { useCan } from '../frontend/hooks/useCan';
import { useQuery } from '@tanstack/react-query';
import { useParams, Link } from 'react-router-dom';
import { Card, CardHeader, CardTitle, CardContent } from '../components/ui/card';
import { api } from '../lib/api';
import { Timeline } from '../components/Timeline';
import { OwnerSelect } from '../components/OwnerSelect';
import { LinkedList } from '../components/LinkedList';
import { AiPanel } from '../components/AiPanel';
import { useAuth } from '../lib/core/auth/AuthContext';
import { usePipelines } from '../frontend/hooks/usePipelines';
import { ChevronLeft, Target, Building2 } from 'lucide-react';
import { Button } from '../components/ui/button';
import { useI18n } from '../lib/i18n';
import { useMoney } from '../lib/money';
import { MoveStageDialog, StagePicker } from '../components/MoveStageDialog';
import { useConfirm, useToast } from '../components/ui/dialog';
import type { PipelineStage } from '../frontend/hooks/usePipelines';

export function DealDetailPage() {
  const can = useCan();
  const { money } = useMoney();
  const { t: tr } = useI18n();
  const { id } = useParams();
  const { data: deal, isLoading, isError } = useQuery({
    queryKey: ['deals', 'detail', id],
    enabled: !!id,
    queryFn: async () => (await api.get(`/deals/${id}`)).data,
  });
  const { data: customer } = useQuery({
    queryKey: ['customers', 'detail', deal?.customerId],
    enabled: !!deal?.customerId,
    queryFn: async () => (await api.get(`/customers/${deal.customerId}`)).data,
  });
  const { activeOrgId } = useAuth();
  const { data: pipelines = [] } = usePipelines(activeOrgId);
  const [activeTab, setActiveTab] = useState('overview');
  const [editing, setEditing] = useState(false);
  const navigate = useNavigate();
  const qc = useQueryClient();
  const confirm = useConfirm();
  const toast = useToast();
  const [moveTo, setMoveTo] = useState<PipelineStage | null>(null);
  const edit = useMutation({ mutationFn: async (v: FormValues) => api.patch(`/deals/${id}`, toBody(v, ['value'], true)), onSuccess: () => qc.invalidateQueries() });
  const remove = useMutation({
    mutationFn: async () => api.delete(`/deals/${id}`),
    onSuccess: () => { qc.invalidateQueries(); navigate('/sales'); },
    onError: (e) => toast.error(apiErrorMessage(e)),
  });

  if (isLoading) return <p className="text-white/50 p-6">{tr('c.loading')}</p>;
  if (isError || !deal) {
    return (
      <div className="p-6 space-y-3">
        <p className="text-white/70">{tr('dd.notFound')}</p>
        <Link to="/sales" className="text-sky-400 text-sm">{tr('dd.backSales')}</Link>
      </div>
    );
  }

  const tabs = ['overview', 'activity', 'tasks', 'docs', 'ai'];

  const pipeline = pipelines.find((p) => p.id === deal.pipelineId);
  const dealStages = pipeline?.stages ?? [];
  const currentStageIndex = Math.max(0, dealStages.findIndex((s) => s.id === deal.stageId));
  const lost = deal.outcome === 'lost';
  const pickStage = (stageId: string) => { const st = dealStages.find((x) => x.id === stageId); if (st && st.id !== deal.stageId) setMoveTo(st); };
  const canMove = can('deals.write');
  const removeDeal = async () => {
    if (await confirm({ message: tr('c.deleteConfirm', { name: deal.title }), danger: true, confirmLabel: tr('c.delete') })) remove.mutate();
  };
  // Tahrirlash: oddiy maydonlar PATCH bilan; bosqich o'zgarsa — bosqich oynasi (izoh, yutqazish sababi)
  const saveEdit = async (v: FormValues) => {
    const { stageId, ...rest } = v;
    await edit.mutateAsync(rest);
    if (stageId && stageId !== deal.stageId) setTimeout(() => pickStage(stageId), 0);
  };

  return (
    <div className="space-y-6 flex flex-col h-full">
      <div className="flex flex-wrap items-start sm:items-center gap-3 sm:gap-4 shrink-0 mb-2">
        <Link to="/sales" aria-label={tr('dd.backSales')} className="shrink-0 inline-flex size-9 items-center justify-center text-white/50 hover:text-white rounded-full bg-black/40 border border-white/5">
          <ChevronLeft className="size-5" />
        </Link>
        <div className="min-w-0 flex-1">
          <h1 className="text-2xl sm:text-3xl font-display font-bold tracking-tight text-white glow-text break-words">{deal.title}</h1>
          <p className="text-white/60 mt-1 text-sm flex flex-wrap items-center gap-x-2 gap-y-0.5">
            <span className="inline-flex items-center gap-2 min-w-0"><Building2 className="size-4 shrink-0" /> {customer?.name || tr('sl.noCustomer')}</span>
            <span aria-hidden="true">•</span>
            <span>{tr('dd.expected')}: {deal.expectedClose ? formatDate(deal.expectedClose) : '—'}</span>
          </p>
        </div>
        <div className="flex flex-wrap items-center justify-between sm:justify-end gap-2 w-full sm:w-auto">
        <OwnerSelect resource="deals" id={deal.id} ownerUserId={deal.ownerUserId} />
        <div className="flex gap-2">
          {can('deals.write') && <Button variant="outline" onClick={() => setEditing(true)} className="bg-black/40 backdrop-blur-md border-white/10 text-white/70 hover:text-white">{tr('c.edit')}</Button>}
          {can('deals.delete') && <Button variant="outline" onClick={removeDeal} className="bg-black/40 backdrop-blur-md border-red-500/30 text-red-400 hover:bg-red-500/10">{tr('c.delete')}</Button>}
        </div>
        </div>
      </div>

      <div className="grid md:grid-cols-3 gap-6 shrink-0">
        <Card className="glass-card border-white/10 p-6 md:col-span-2">
           <div className="flex flex-wrap items-center justify-between gap-3 mb-4">
             <p className="text-xs text-white/40 uppercase tracking-wider font-semibold">{tr('dd.stagePath')}</p>
             {canMove && dealStages.length > 0 && (
               <StagePicker stages={dealStages} currentId={deal.stageId} onPick={pickStage} testId="deal-stage-select"
                 className="h-8 rounded-md bg-black/40 border border-white/10 text-white text-xs px-2 max-w-[60%]" />
             )}
           </div>
           <div className="relative pt-4 pb-2">
              <div className="absolute top-1/2 left-0 w-full h-1 bg-white/10 -translate-y-1/2 rounded-full z-0" />
              <div className={`absolute top-1/2 left-0 h-1 ${lost ? 'bg-red-500' : 'bg-emerald-500'} -translate-y-1/2 rounded-full z-0 transition-all duration-1000`} style={{ width: `${(currentStageIndex / Math.max(1, dealStages.length - 1)) * 100}%` }} />
              
              <div className="relative z-10 flex justify-between">
                {dealStages.map((stage, idx) => (
                  <button type="button" key={stage.id} disabled={!canMove || stage.id === deal.stageId} onClick={() => pickStage(stage.id)}
                    aria-label={tr('dd.moveToStage', { stage: dataLabel(tr, stage.name) })} aria-current={stage.id === deal.stageId ? 'step' : undefined}
                    className="flex flex-col items-center gap-2 max-w-[80px] enabled:cursor-pointer disabled:cursor-default rounded focus:outline-none focus-visible:ring-2 focus-visible:ring-emerald-400/60">
                    <div className={`size-4 rounded-full border-2 transition-colors ${
                      idx <= currentStageIndex 
                        ? 'bg-emerald-500 border-black shadow-[0_0_10px_rgba(16,185,129,0.5)]' 
                        : 'bg-black border-white/20'
                    }`} />
                    <span className={`hidden sm:block text-[11px] leading-tight font-medium text-center ${idx <= currentStageIndex ? 'text-white' : 'text-white/40'}`}>
                      {dataLabel(tr, stage.name)}
                    </span>
                  </button>
                ))}
              </div>
           </div>
        </Card>

        <Card className="glass-card border-white/10 p-6 flex flex-col justify-center items-center text-center">
           <p className="text-xs text-white/40 uppercase tracking-wider mb-2 font-semibold">{tr('dd.value')}</p>
           <p className="max-w-full whitespace-nowrap overflow-hidden text-ellipsis text-[clamp(1.5rem,2.4vw,2.25rem)] font-display font-bold text-white glow-text"
             title={money(deal.value, (deal as any).currency)}>{money(deal.value, (deal as any).currency)}</p>
        </Card>
      </div>

      <div className="flex gap-1 overflow-x-auto custom-scrollbar shrink-0 border-b border-white/10 rounded-t-xl bg-black/40 backdrop-blur-md px-1 pt-1">
        {tabs.map(tab => (
          <button
            key={tab}
            onClick={() => setActiveTab(tab)}
            className={`shrink-0 whitespace-nowrap px-3 sm:px-4 py-2 rounded-t-lg transition-colors text-sm font-medium border-b-2 ${
              activeTab === tab 
                ? 'text-white border-emerald-500 bg-emerald-500/10' 
                : 'text-white/50 border-transparent hover:text-white hover:bg-white/5'
            }`}
          >
            {tr(`dd.tab.${tab}`)}
          </button>
        ))}
      </div>

      <div className="flex-1 overflow-y-auto custom-scrollbar pb-10">
        {activeTab === 'overview' && (
          <div className="grid md:grid-cols-2 gap-6">
            <Card className="glass-card border-white/10">
              <CardHeader>
                <CardTitle className="text-lg text-white">{tr('dd.info')}</CardTitle>
              </CardHeader>
              <CardContent className="space-y-4">
                 <div className="flex items-center justify-between p-3 rounded-lg bg-white/[0.02] border border-white/5">
                   <span className="text-sm text-white/50">{tr('sl.stage')}</span>
                   <span className="text-sm font-medium text-white">{dataLabel(tr, deal.stage)}</span>
                 </div>
                 <div className="flex items-center justify-between p-3 rounded-lg bg-white/[0.02] border border-white/5">
                   <span className="text-sm text-white/50">{tr('dd.created')}</span>
                   <span className="text-sm font-medium text-white">{new Date(deal.createdAt).toLocaleDateString()}</span>
                 </div>
              </CardContent>
            </Card>

            <Card className="glass-card border-white/10">
              <CardHeader>
                <CardTitle className="text-lg text-white">{tr('dd.linkedCustomer')}</CardTitle>
              </CardHeader>
              <CardContent>
                {customer ? (
                  <div className="space-y-4">
                     <div className="flex items-center gap-4">
                       <div className="size-12 rounded-xl bg-indigo-500/20 text-indigo-300 flex items-center justify-center text-xl font-bold border border-indigo-500/30">
                         {customer.name.charAt(0)}
                       </div>
                       <div>
                         <p className="font-medium text-white">{customer.name}</p>
                         <p className="text-sm text-white/50">{customer.company ?? customer.email}</p>
                       </div>
                     </div>
                     <Link to={`/customers/${customer.id}`}>
                       <Button variant="outline" className="w-full mt-4 bg-transparent border-white/10 text-white/70 hover:text-white hover:bg-white/5">
                         {tr('dd.fullProfile')}
                       </Button>
                     </Link>
                  </div>
                ) : (
                  <p className="text-white/40 text-sm">{tr('dd.noCustomer')}</p>
                )}
              </CardContent>
            </Card>
          </div>
        )}
        {activeTab === 'activity' && <Timeline entity="deals" id={id} canWrite={can('deals.write')} />}
        {activeTab === 'ai' && <AiPanel kind="deals" id={deal.id} />}
        {activeTab === 'tasks' && <LinkedList route="tasks" filter={{ dealId: id }} empty={tr('dd.noTasks')} />}
        {activeTab === 'docs' && <LinkedList route="documents" filter={{ dealId: id }} empty={tr('dd.noDocs')} />}
      </div>

      {moveTo && <MoveStageDialog deal={{ id: deal.id, title: deal.title, stage: deal.stage }} stage={moveTo} onClose={() => setMoveTo(null)} />}

      {editing && (
        <FormModal
          title={tr('dd.editTitle')}
          initial={{ title: deal.title, value: String(deal.value ?? ''), currency: deal.currency, expectedClose: deal.expectedClose ?? '', customerId: deal.customerId ?? '', stageId: deal.stageId ?? '' }}
          fields={[
            { name: 'title', label: tr('sl.dealName'), required: true },
            { name: 'value', label: tr('sl.amount'), type: 'number', min: 0, required: true },
            { name: 'currency', label: tr('org.currency'), type: 'currency' },
            { name: 'expectedClose', label: tr('sl.expected'), type: 'date' },
            { name: 'customerId', label: tr('sl.customer'), type: 'customer', initialLabel: customer?.name },
            ...(dealStages.length ? [{ name: 'stageId', label: tr('sl.stage'), type: 'select' as const, options: dealStages.map((st) => ({ value: st.id, label: st.name })),
              hint: tr('dd.stageHint') }] : []),
          ]}
          onSubmit={saveEdit}
          onClose={() => setEditing(false)}
        />
      )}
    </div>
  );
}
