import React, { useState } from 'react';
import { PhoneLink } from '../components/PhoneLink';
import { useNavigate } from 'react-router-dom';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { FormModal, toBody, type FormValues } from '../components/FormModal';
import { api, apiErrorMessage } from '../lib/api';
import { useMoney } from '../lib/money';
import { useCan } from '../frontend/hooks/useCan';
import { useParams, Link } from 'react-router-dom';
import { Card, CardHeader, CardTitle, CardContent } from '../components/ui/card';
import { Mail, Phone, Clock, Target, Trophy, Flame, Loader2, ChevronLeft } from 'lucide-react';
import { Button } from '../components/ui/button';
import { Badge } from '../components/ui/badge';
import { useLeadDetail } from '../frontend/hooks/useLeads';
import { Timeline } from '../components/Timeline';
import { OwnerSelect } from '../components/OwnerSelect';
import { useI18n } from '../lib/i18n';
import { tv } from '../lib/i18n-util';
import { sourceName, sourceOptions, useLeadSources } from '../frontend/hooks/useLeadSources';
import { askConfirm, toastError } from '../components/ui/dialog';

export function LeadDetailPage() {
  const can = useCan();
  const { t: tr } = useI18n();
  const { id } = useParams<{ id: string }>();
  const [activeTab, setActiveTab] = useState('profile');

  // Fetch lead details and audit log
  const { data: lead, isLoading, error } = useLeadDetail(id);
  const navigate = useNavigate();
  const qc = useQueryClient();
  const { currency } = useMoney();
  const sources = useLeadSources();
  const [dialog, setDialog] = useState<'edit' | 'convert' | null>(null);
  const refresh = () => qc.invalidateQueries();
  const edit = useMutation({ mutationFn: async (v: FormValues) => api.patch(`/leads/${id}`, toBody(v, ['score'], true)), onSuccess: refresh });
  const remove = useMutation({
    mutationFn: async () => api.delete(`/leads/${id}`),
    onSuccess: () => { refresh(); navigate('/leads'); },
    onError: (e) => toastError(apiErrorMessage(e)),
  });
  const convert = useMutation({
    mutationFn: async (v: FormValues) => (await api.post(`/leads/${id}/convert`, toBody(v, ['value']))).data as { customerId: string; dealId: string | null },
    onSuccess: (r) => { refresh(); navigate(r.dealId ? `/deals/${r.dealId}` : `/customers/${r.customerId}`); },
  });

  const tabs = ['profile', 'activity'];

  const workflowStages = ['New', 'Contacted', 'Qualified', 'Proposal Sent', 'Negotiation', 'Won', 'Lost'];
  const currentStageIndex = lead ? workflowStages.findIndex(s => s === lead.status) : 0;

  if (isLoading) {
    return (
      <div className="flex h-[80vh] items-center justify-center">
        <Loader2 className="size-8 animate-spin text-sky-400" />
        <span className="ml-3 text-white/70">{tr('lp.loading')}</span>
      </div>
    );
  }

  if (error || !lead) {
    return (
      <div className="p-12 text-center text-red-400">
        {tr('lp.notFound')}
        <br />
        <Link to="/leads" className="text-sky-400 hover:underline mt-4 inline-block">{tr('lp.back')}</Link>
      </div>
    );
  }
  // Lid qayerdan kelgani (UTM, sahifa) — faqat to'ldirilganlari
  const utm = ([['utmSource', lead.utmSource], ['utmMedium', lead.utmMedium], ['utmCampaign', lead.utmCampaign], ['utmTerm', lead.utmTerm],
    ['utmContent', lead.utmContent], ['landingPage', lead.landingPage], ['referrer', lead.referrer]] as const)
    .filter((x): x is readonly [typeof x[0], string] => !!x[1]);


  return (
    <div className="space-y-6 flex flex-col h-full">
      <div className="flex items-center gap-4 shrink-0 mb-2">
        <Link to="/leads" aria-label={tr('c.backTo', { name: tr('nav.leads') })}
          className="inline-flex size-10 items-center justify-center text-white/50 hover:text-white rounded-full bg-black/40 border border-white/5 focus:outline-none focus-visible:ring-2 focus-visible:ring-sky-400/60">
          <ChevronLeft className="size-5" aria-hidden="true" />
        </Link>
        <div>
          <h1 className="text-3xl font-display font-bold tracking-tight text-white glow-text">{lead.company || tr('c.noCompany')}</h1>
          <p className="text-white/60 mt-1 text-sm flex items-center gap-2">
            <Target className="size-4" /> {lead.name} • {tr('lp.source', { s: sourceName(sources.data, lead.source) || tr('lp.unknown') })}
          </p>
        </div>
        <OwnerSelect resource="leads" id={id!} ownerUserId={lead.ownerUserId} />
        <div className="flex gap-3">
          {can('leads.write') && <Button variant="outline" onClick={() => setDialog('edit')} className="bg-transparent border-white/10 text-white/70 hover:text-white">{tr('c.edit')}</Button>}
          {can('leads.delete') && <Button variant="outline" onClick={() => void askConfirm({ message: tr('c.deleteConfirm', { name: lead.name }), danger: true }).then((ok) => ok && remove.mutate())} className="bg-transparent border-red-500/30 text-red-400 hover:bg-red-500/10">{tr('c.delete')}</Button>}
          {can('leads.write') && can('customers.write') && lead.status !== 'Converted' && (<Button onClick={() => setDialog('convert')} className="bg-sky-500/20 text-sky-300 border border-sky-500/30 hover:bg-sky-500/30 shadow-[0_0_15px_rgba(14,165,233,0.15)] cursor-pointer">
            <Trophy className="size-4 mr-2" />
            {tr('lp.convert')}
          </Button>)}
        </div>
      </div>

      <Card className="glass-card border-white/10 p-6 shrink-0">
         <div className="flex flex-col md:flex-row md:items-center justify-between gap-6">
            <div className="flex-1 max-w-2xl relative">
              <div className="absolute top-1/2 left-0 w-full h-1 bg-white/10 -translate-y-1/2 rounded-full z-0" />
              <div className="absolute top-1/2 left-0 h-1 bg-sky-500 -translate-y-1/2 rounded-full z-0 transition-all duration-1000" style={{ width: `${(currentStageIndex / (workflowStages.length - 1)) * 100}%` }} />
              
              <div className="relative z-10 flex justify-between">
                {workflowStages.map((stage, idx) => (
                  <div key={stage} className="flex flex-col items-center gap-2">
                    <div className={`size-6 rounded-full flex items-center justify-center text-[11px] font-bold border transition-colors ${
                      idx <= currentStageIndex 
                        ? 'bg-sky-500 border-sky-400 text-white shadow-[0_0_10px_rgba(14,165,233,0.5)]' 
                        : 'bg-black/60 border-white/20 text-white/40'
                    }`}>
                      {idx < currentStageIndex ? '✓' : idx + 1}
                    </div>
                    <span className={`text-xs font-medium ${idx <= currentStageIndex ? 'text-white' : 'text-white/40'}`}>
                      {tv(tr, 'ls.', stage)}
                    </span>
                  </div>
                ))}
              </div>
            </div>

            <div className="flex items-center gap-6 p-4 rounded-xl bg-black/40 border border-white/5 shrink-0">
               <div className="text-center border-r border-white/10 pr-6">
                 <p className="text-xs text-white/40 uppercase tracking-wider mb-1">{tr('lp.score')}</p>
                 <div className="flex items-center gap-2 justify-center">
                   <Flame className={`size-5 ${(lead.score || 0) > 70 ? 'text-red-500' : 'text-amber-500'}`} />
                   <span className="text-2xl font-bold text-white">{lead.score || 0}</span>
                 </div>
               </div>
               <div className="text-center">
                 <p className="text-xs text-white/40 uppercase tracking-wider mb-1">{tr('c.status')}</p>
                 <span className="text-sm font-medium text-white">{tv(tr, 'ls.', lead.status)}</span>
               </div>
            </div>
         </div>
      </Card>

      <div className="flex gap-1 overflow-x-auto custom-scrollbar shrink-0 border-b border-white/10 rounded-t-xl bg-black/40 backdrop-blur-md px-1 pt-1">
        {tabs.map(tab => (
          <button
            key={tab}
            onClick={() => setActiveTab(tab)}
            className={`px-4 py-2 rounded-t-lg transition-colors text-sm font-medium border-b-2 cursor-pointer ${
              activeTab === tab 
                ? 'text-white border-sky-500 bg-sky-500/10' 
                : 'text-white/50 border-transparent hover:text-white hover:bg-white/5'
            }`}
          >
            {tr(tab === 'profile' ? 'lp.tab.profile' : 'dd.tab.activity')}
          </button>
        ))}
      </div>

      <div className="flex-1 overflow-y-auto custom-scrollbar pb-10">
        {activeTab === 'profile' && (
          <div className="grid md:grid-cols-2 gap-6">
            <Card className="glass-card border-white/10">
              <CardHeader>
                <CardTitle className="text-lg text-white">{tr('lp.contact')}</CardTitle>
              </CardHeader>
              <CardContent className="space-y-4">
                 <div className="flex items-center justify-between p-3 rounded-lg bg-white/[0.02] border border-white/5">
                   <span className="text-sm text-white/50">{tr('lp.fullName')}</span>
                   <span className="text-sm font-medium text-white">{lead.name}</span>
                 </div>
                 <div className="flex items-center justify-between p-3 rounded-lg bg-white/[0.02] border border-white/5">
                   <span className="text-sm text-white/50">{tr('c.email')}</span>
                   <span className="text-sm font-medium text-white">{lead.email || tr('lp.notEntered')}</span>
                 </div>
                 <div className="flex items-center justify-between p-3 rounded-lg bg-white/[0.02] border border-white/5">
                   <span className="text-sm text-white/50">{tr('lp.phone')}</span>
                   <PhoneLink number={lead.phone} />
                 </div>
              </CardContent>
            </Card>

            <Card className="glass-card border-white/10">
              <CardHeader>
                <CardTitle className="text-lg text-white">{tr('lp.details')}</CardTitle>
              </CardHeader>
              <CardContent className="space-y-4">
                 <div className="flex items-center justify-between p-3 rounded-lg bg-white/[0.02] border border-white/5">
                   <span className="text-sm text-white/50">{tr('lp.companyName')}</span>
                   <span className="text-sm font-medium text-white">{lead.company || tr('c.noCompany')}</span>
                 </div>
                 <div className="flex items-center justify-between p-3 rounded-lg bg-white/[0.02] border border-white/5">
                   <span className="text-sm text-white/50">{tr('lp.sourceLbl')}</span>
                   <span className="text-sm font-medium text-white" data-testid="lead-source">{sourceName(sources.data, lead.source) || tr('lp.unknown')}</span>
                 </div>
                 {utm.map(([k, v]) => (
                   <div key={k} className="flex items-center justify-between gap-3 p-3 rounded-lg bg-white/[0.02] border border-white/5">
                     <span className="text-sm text-white/50 shrink-0">{tr(`lsrc.utm.${k}`)}</span>
                     <span className="text-sm font-medium text-white truncate" title={v}>{v}</span>
                   </div>
                 ))}
              </CardContent>
            </Card>
          </div>
        )}

        {activeTab === 'activity' && <Timeline entity="leads" id={id} canWrite={can('leads.write')} />}
      </div>

      {dialog === 'edit' && (
        <FormModal
          title={tr('lp.editTitle')}
          initial={{ name: lead.name, email: lead.email ?? '', phone: lead.phone ?? '', company: lead.company ?? '', source: lead.source ?? '', status: lead.status ?? 'New', score: String(lead.score ?? 0) }}
          fields={[
            { name: 'name', label: tr('lp.fullName'), required: true },
            { name: 'email', label: tr('c.email'), type: 'email', hint: tr('lsrc.contactHint') },
            { name: 'phone', label: tr('lp.phone'), maxLength: 30 },
            { name: 'company', label: tr('lp.companyName') },
            { name: 'source', label: tr('lp.sourceLbl'), type: 'select', options: sourceOptions(sources.data, lead.source, tr('lsrc.none')) },
            { name: 'status', label: tr('c.status'), type: 'select', options: [...workflowStages, 'Unqualified', ...(lead.status === 'Converted' ? ['Converted'] : [])].map((s) => ({ value: s, label: tv(tr, 'ls.', s) })) },
            { name: 'score', label: tr('lp.score'), type: 'number', min: 0, max: 100 },
          ]}
          onSubmit={(v) => edit.mutateAsync(v)}
          onClose={() => setDialog(null)}
        />
      )}
      {dialog === 'convert' && (
        <FormModal
          title={tr('lp.convert')}
          submitLabel={tr('lp.convert')}
          initial={{ dealTitle: lead.company || lead.name, currency }}
          fields={can('deals.write') ? [
            { name: 'dealTitle', label: tr('lp.dealTitle') },
            { name: 'value', label: tr('sl.amount'), type: 'number', min: 0 },
            { name: 'currency', label: tr('org.currency'), type: 'currency' },
          ] : []}
          onSubmit={(v) => convert.mutateAsync(can('deals.write') ? v : {})}
          onClose={() => setDialog(null)}
        />
      )}
    </div>
  );
}

export default LeadDetailPage;
