import { useState } from 'react';
import { useQuery } from '@tanstack/react-query';
import { useParams, Link } from 'react-router-dom';
import { Card, CardHeader, CardTitle, CardContent } from '../components/ui/card';
import { api } from '../lib/api';
import { useDealHistory } from '../frontend/hooks/useDeals';
import { useAuth } from '../lib/core/auth/AuthContext';
import { usePipelines } from '../frontend/hooks/usePipelines';
import { ChevronLeft, Target, Building2 } from 'lucide-react';
import { Button } from '../components/ui/button';

export function DealDetailPage() {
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
  const { data: history = [] } = useDealHistory(id ?? null);
  const { activeOrgId } = useAuth();
  const { data: pipelines = [] } = usePipelines(activeOrgId);
  const [activeTab, setActiveTab] = useState('Overview');

  if (isLoading) return <p className="text-white/50 p-6">Yuklanmoqda…</p>;
  if (isError || !deal) {
    return (
      <div className="p-6 space-y-3">
        <p className="text-white/70">Bitim topilmadi yoki unga ruxsat yo'q.</p>
        <Link to="/sales" className="text-sky-400 text-sm">← Savdoga qaytish</Link>
      </div>
    );
  }

  const tabs = ['Overview', 'Stage History'];

  const pipeline = pipelines.find((p) => p.id === deal.pipelineId);
  const dealStages = pipeline?.stages ?? [];
  const currentStageIndex = Math.max(0, dealStages.findIndex((s) => s.id === deal.stageId));
  const lost = deal.outcome === 'lost';

  return (
    <div className="space-y-6 flex flex-col h-full">
      <div className="flex items-center gap-4 shrink-0 mb-2">
        <Link to="/sales">
          <Button variant="ghost" size="icon" className="text-white/50 hover:text-white rounded-full bg-black/40 border border-white/5">
             <ChevronLeft className="size-5" />
          </Button>
        </Link>
        <div>
          <h1 className="text-3xl font-display font-bold tracking-tight text-white glow-text">{deal.title}</h1>
          <p className="text-white/60 mt-1 text-sm flex items-center gap-2">
            <Building2 className="size-4" /> {customer?.name || 'Unknown Customer'} • Expected Close: {deal.expectedClose ? new Date(deal.expectedClose).toLocaleDateString() : '—'}
          </p>
        </div>
      </div>

      <div className="grid md:grid-cols-4 gap-6 shrink-0">
        <Card className="glass-card border-white/10 p-6 md:col-span-3">
           <p className="text-xs text-white/40 uppercase tracking-wider mb-4 font-semibold">Deal Pipeline Stage</p>
           <div className="relative pt-4 pb-2">
              <div className="absolute top-1/2 left-0 w-full h-1 bg-white/10 -translate-y-1/2 rounded-full z-0" />
              <div className={`absolute top-1/2 left-0 h-1 ${lost ? 'bg-red-500' : 'bg-emerald-500'} -translate-y-1/2 rounded-full z-0 transition-all duration-1000`} style={{ width: `${(currentStageIndex / Math.max(1, dealStages.length - 1)) * 100}%` }} />
              
              <div className="relative z-10 flex justify-between">
                {dealStages.map((stage, idx) => (
                  <div key={stage.id} className="flex flex-col items-center gap-2 max-w-[80px]">
                    <div className={`size-4 rounded-full border-2 transition-colors ${
                      idx <= currentStageIndex 
                        ? 'bg-emerald-500 border-black shadow-[0_0_10px_rgba(16,185,129,0.5)]' 
                        : 'bg-black border-white/20'
                    }`} />
                    <span className={`text-[10px] font-medium text-center ${idx <= currentStageIndex ? 'text-white' : 'text-white/40'}`}>
                      {stage.name}
                    </span>
                  </div>
                ))}
              </div>
           </div>
        </Card>

        <Card className="glass-card border-white/10 p-6 flex flex-col justify-center items-center text-center">
           <p className="text-xs text-white/40 uppercase tracking-wider mb-2 font-semibold">Deal Value</p>
           <p className="text-4xl font-display font-bold text-white glow-text">${Number(deal.value ?? 0).toLocaleString()}</p>
        </Card>
      </div>

      <div className="flex gap-2 overflow-x-auto custom-scrollbar pb-2 shrink-0 border-b border-white/10">
        {tabs.map(tab => (
          <button
            key={tab}
            onClick={() => setActiveTab(tab)}
            className={`px-4 py-2 rounded-t-lg transition-colors text-sm font-medium border-b-2 ${
              activeTab === tab 
                ? 'text-white border-emerald-500 bg-emerald-500/10' 
                : 'text-white/50 border-transparent hover:text-white hover:bg-white/5'
            }`}
          >
            {tab}
          </button>
        ))}
      </div>

      <div className="flex-1 overflow-y-auto custom-scrollbar pb-10">
        {activeTab === 'Overview' && (
          <div className="grid md:grid-cols-2 gap-6">
            <Card className="glass-card border-white/10">
              <CardHeader>
                <CardTitle className="text-lg text-white">Deal Details</CardTitle>
              </CardHeader>
              <CardContent className="space-y-4">
                 <div className="flex items-center justify-between p-3 rounded-lg bg-white/[0.02] border border-white/5">
                   <span className="text-sm text-white/50">Stage</span>
                   <span className="text-sm font-medium text-white">{deal.stage}</span>
                 </div>
                 <div className="flex items-center justify-between p-3 rounded-lg bg-white/[0.02] border border-white/5">
                   <span className="text-sm text-white/50">Created Date</span>
                   <span className="text-sm font-medium text-white">{new Date(deal.createdAt).toLocaleDateString()}</span>
                 </div>
              </CardContent>
            </Card>

            <Card className="glass-card border-white/10">
              <CardHeader>
                <CardTitle className="text-lg text-white">Related Customer Profile</CardTitle>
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
                         View Full Profile
                       </Button>
                     </Link>
                  </div>
                ) : (
                  <p className="text-white/40 text-sm">Customer data not available.</p>
                )}
              </CardContent>
            </Card>
          </div>
        )}
        {activeTab === 'Stage History' && (
          <Card className="glass-card border-white/10">
            <CardContent className="space-y-3 pt-6">
              {history.length === 0 && <p className="text-sm text-white/40">Bosqich o'zgarishlari hali yo'q.</p>}
              {history.map((h) => (
                <div key={h.id} className="flex items-center justify-between p-3 rounded-lg bg-white/[0.02] border border-white/5 text-sm">
                  <span className="text-white">{h.changes?.previousStage || '—'} → {h.changes?.newStage}</span>
                  <span className="text-white/40">{h.userId} · {new Date(h.timestamp).toLocaleString()}</span>
                </div>
              ))}
            </CardContent>
          </Card>
        )}
      </div>
    </div>
  );
}
