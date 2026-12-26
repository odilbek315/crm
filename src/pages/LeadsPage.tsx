import React, { useState } from 'react';
import { FormModal, toBody } from '../components/FormModal';
import { useCreateLead, type LeadData } from '../frontend/hooks/useLeads';
import { useCan } from '../frontend/hooks/useCan';
import { Plus, Search, Loader2, Mail, Phone, ExternalLink, Upload } from 'lucide-react';
import { ImportModal } from '../components/ImportModal';
import { useFeature } from '../frontend/hooks/useBilling';
import { Card, CardContent, CardHeader, CardTitle } from '../components/ui/card';
import { Button } from '../components/ui/button';
import { Input } from '../components/ui/input';
import { Badge } from '../components/ui/badge';
import { useLeads } from '../frontend/hooks/useLeads';
import { Link } from 'react-router-dom';
import { useI18n } from '../lib/i18n';
import { tv } from '../lib/i18n-util';
import { sourceOptions, useLeadSources } from '../frontend/hooks/useLeadSources';
import { TruncatedNotice } from '../components/TruncatedNotice';
import { useNewParam } from '../lib/useNewParam';

const STAGES = ['New', 'Contacted', 'Qualified', 'Proposal Sent', 'Negotiation', 'Won', 'Lost', 'Unqualified', 'Converted'] as const;

export function LeadsPage() {
  const can = useCan();
  const { t } = useI18n();
  const [view, setView] = useState<'kanban' | 'list'>('kanban');
  const [searchQuery, setSearchQuery] = useState('');

  // Fetch leads from database
  const { data: leads = [], isLoading, error } = useLeads();
  const create = useCreateLead();
  const sources = useLeadSources();
  const [creating, setCreating] = useState(false);
  const [importing, setImporting] = useState(false);
  const has = useFeature();
  useNewParam(() => setCreating(true), can('leads.write'));

  const q = searchQuery.toLowerCase();
  const filteredLeads = leads.filter(lead =>
    [lead.company, lead.name, lead.email, lead.phone].some((v) => (v || '').toLowerCase().includes(q))
  );

  return (
    <div className="space-y-6 h-full flex flex-col">
      <div className="flex flex-col sm:flex-row justify-between items-start sm:items-center gap-4 shrink-0">
        <div>
          <h1 className="text-3xl font-display font-bold tracking-tight text-white glow-text">{t('ld.title')}</h1>
          <p className="text-white/60 mt-1 text-sm">{t('ld.sub')}</p>
        </div>
        <div className="flex gap-2">
          {can('leads.write') && has('import') && (<Button variant="ghost" onClick={() => setImporting(true)} className="border border-white/10 text-white/80 hover:bg-white/10 cursor-pointer">
            <Upload className="size-4 mr-2" />{t('imp.button')}
          </Button>)}
          {can('leads.write') && (<Button onClick={() => setCreating(true)} className="bg-sky-500/20 text-sky-300 border border-sky-500/30 hover:bg-sky-500/30 shadow-[0_0_15px_rgba(14,165,233,0.15)] cursor-pointer">
            <Plus className="size-4 mr-2" />
            {t('ld.add')}
          </Button>)}
        </div>
      </div>
      {importing && <ImportModal entity="leads" onClose={() => setImporting(false)} />}
      <TruncatedNotice path="/leads" />

      <div className="flex flex-col sm:flex-row gap-4 items-center shrink-0">
        <div className="relative flex-1 w-full max-w-sm">
          <Search className="absolute left-3 top-1/2 -translate-y-1/2 size-4 text-muted-foreground" />
          <Input 
            placeholder={t('ld.search')} 
            className="pl-9 bg-black/40 border-white/10 shadow-[inset_0_2px_4px_rgba(0,0,0,0.2)]"
            value={searchQuery}
            onChange={(e) => setSearchQuery(e.target.value)}
          />
        </div>
        <div className="glass-card flex rounded-lg p-1 ml-auto w-full sm:w-auto overflow-hidden">
          <button 
            onClick={() => setView('kanban')}
            className={`px-4 py-1.5 text-sm font-medium rounded-md transition-all cursor-pointer ${view === 'kanban' ? 'bg-white/10 text-foreground shadow-sm' : 'text-muted-foreground hover:text-foreground'}`}
          >
            {t('ld.board')}
          </button>
          <button 
            onClick={() => setView('list')}
            className={`px-4 py-1.5 text-sm font-medium rounded-md transition-all cursor-pointer ${view === 'list' ? 'bg-white/10 text-foreground shadow-sm' : 'text-muted-foreground hover:text-foreground'}`}
          >
            {t('ld.list')}
          </button>
        </div>
      </div>

      {isLoading ? (
        <div className="flex h-80 items-center justify-center">
          <Loader2 className="size-8 animate-spin text-white/50" />
        </div>
      ) : error ? (
        <div className="p-12 text-center text-red-400">{t('c.loadFailed')}</div>
      ) : view === 'kanban' ? (
        <div className="flex-1 overflow-x-auto custom-scrollbar pb-4 min-h-[500px]">
          <div className="flex gap-4 h-full min-w-max">
            {STAGES.map(stage => {
              const stageLeads = filteredLeads.filter(l => l.status === stage);
              return (
                <div key={stage} className="glass-card w-80 flex flex-col gap-3 rounded-2xl p-4 shrink-0 transition-all hover:bg-black/20">
                  <div className="flex items-center justify-between px-2 mb-2">
                    <h3 className="font-semibold text-sm tracking-wide">{tv(t, 'ls.', stage)}</h3>
                    <Badge variant="secondary" className="bg-white/10">{stageLeads.length}</Badge>
                  </div>
                  <div className="flex flex-col gap-3 overflow-y-auto custom-scrollbar flex-1 pr-1">
                    {stageLeads.map(lead => (
                      <LeadCard key={lead.id} lead={lead} />
                    ))}
                    {stageLeads.length === 0 && (
                      <div className="p-8 text-center text-xs text-white/50 border border-dashed border-white/10 rounded-xl">
                        {t('ld.empty')}
                      </div>
                    )}
                  </div>
                </div>
              );
            })}
          </div>
        </div>
      ) : (
        <Card className="flex-1 overflow-hidden flex flex-col border-white/10 glass-card">
          <div className="overflow-x-auto flex-1">
            <table className="w-full text-sm text-left">
              <thead className="text-xs text-muted-foreground uppercase bg-white/5 border-b border-white/10 sticky top-0 backdrop-blur-md">
                <tr>
                  <th className="px-6 py-4 font-medium">{t('ld.details')}</th>
                  <th className="px-6 py-4 font-medium">{t('c.status')}</th>
                  <th className="px-6 py-4 font-medium">{t('lp.score')}</th>
                  <th className="px-6 py-4 font-medium text-right">{t('c.actions')}</th>
                </tr>
              </thead>
              <tbody className="divide-y divide-white/5">
                {filteredLeads.map((lead) => (
                  <tr key={lead.id} className="hover:bg-white/[0.02] transition-colors group">
                    <td className="px-6 py-4">
                      <div className="font-medium text-foreground group-hover:text-sky-400 transition-colors">
                        <Link to={`/leads/${lead.id}`}>{lead.company || t('c.noCompany')}</Link>
                      </div>
                      <div className="text-xs text-muted-foreground mt-1">{lead.name}</div>
                    </td>
                    <td className="px-6 py-4">
                      <Badge variant="outline" className="bg-white/5">{tv(t, 'ls.', lead.status)}</Badge>
                    </td>
                    <td className="px-6 py-4 font-mono text-muted-foreground">
                      {lead.score || 0}
                    </td>
                    <td className="px-6 py-4 text-right">
                      <Link to={`/leads/${lead.id}`} aria-label={t('ld.openAria', { name: lead.name })}
                        className="inline-flex size-9 items-center justify-center rounded-md hover:bg-white/10 transition-opacity [@media(hover:hover)]:opacity-0 group-hover:opacity-100 focus-visible:opacity-100">
                        <ExternalLink className="size-4" aria-hidden="true" />
                      </Link>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </Card>
      )}

      {creating && (
        <FormModal
          title={t('ld.add')}
          fields={[
            { name: 'name', label: t('lp.fullName'), required: true },
            { name: 'email', label: t('c.email'), type: 'email', hint: t('lsrc.contactHint') },
            { name: 'phone', label: t('lp.phone'), maxLength: 30 },
            { name: 'company', label: t('lp.companyName') },
            { name: 'source', label: t('lp.sourceLbl'), type: 'select', options: sourceOptions(sources.data, null, t('lsrc.none')) },
          ]}
          onSubmit={(v) => create.mutateAsync(toBody(v) as unknown as LeadData)}
          onClose={() => setCreating(false)}
        />
      )}
    </div>
  );
}

function LeadCard({ lead }: { lead: any }) {
  const { t } = useI18n();
  return (
    <div className="p-4 rounded-xl bg-black/40 border border-white/5 outline outline-1 outline-transparent hover:outline-white/20 hover:bg-black/60 transition-all cursor-pointer group shadow-[inset_0_1px_1px_rgba(255,255,255,0.05)]">
      <Link to={`/leads/${lead.id}`} className="block">
        <div className="flex justify-between items-start mb-3">
          <div>
            <h4 className="font-semibold text-foreground text-sm group-hover:text-sky-400 transition-colors">{lead.company || t('c.noCompany')}</h4>
            <p className="text-xs text-muted-foreground mt-0.5">{lead.name}</p>
          </div>
        </div>
      </Link>
      
      <div className="flex items-center justify-between mt-4">
        <div className="flex gap-2 text-muted-foreground">
          {lead.email && (
            <a href={`mailto:${lead.email}`} aria-label={t('ld.mailAria', { v: lead.email })} title={lead.email} data-testid="lead-mail"
              className="hover:text-foreground transition-colors p-1 rounded-md hover:bg-white/10"><Mail className="size-3.5" aria-hidden="true" /></a>
          )}
          {lead.phone && (
            <a href={`tel:${String(lead.phone).replace(/[^\d+]/g, '')}`} aria-label={t('ld.callAria', { v: lead.phone })} title={lead.phone} data-testid="lead-phone"
              className="hover:text-foreground transition-colors p-1 rounded-md hover:bg-white/10"><Phone className="size-3.5" aria-hidden="true" /></a>
          )}
        </div>
        <div className="font-mono text-xs font-medium text-accent">
          {t('ld.score', { n: lead.score || 0 })}
        </div>
      </div>
    </div>
  );
}

export default LeadsPage;
