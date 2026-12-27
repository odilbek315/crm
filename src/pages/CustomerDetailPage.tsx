import React, { useState } from 'react';
import { PhoneLink } from '../components/PhoneLink';
import { useCan } from '../frontend/hooks/useCan';
import { useParams, Link } from 'react-router-dom';
import { Card, CardHeader, CardTitle, CardContent } from '../components/ui/card';
import { Mail, Phone, MapPin, Briefcase, Calendar, ChevronLeft, Building2, Plus, Clock, FileText, CheckSquare, Target, Loader2 } from 'lucide-react';
import { Button } from '../components/ui/button';
import { Badge } from '../components/ui/badge';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { RequisitesForm } from '../components/RequisitesForm';
import { api } from '../lib/api';
import { Timeline } from '../components/Timeline';
import { OwnerSelect } from '../components/OwnerSelect';
import { LinkedList } from '../components/LinkedList';
import { AiPanel } from '../components/AiPanel';
import { useI18n } from '../lib/i18n';
import { tv, dataLabel } from '../lib/i18n-util';
import { useMoney } from '../lib/money';
import { PageNotice } from '../components/PageNotice';
import { FormModal, type FormValues } from '../components/FormModal';
import { useUpdateCustomer } from '../frontend/hooks/useCustomers';

export function CustomerDetailPage() {
  const can = useCan();
  const { money } = useMoney();
  const { t: tr } = useI18n();
  const { id } = useParams();
  const qc = useQueryClient();
  
  const { data: customer, isLoading, error } = useQuery({
    queryKey: ['customers', id],
    queryFn: async () => {
      const res = await api.get(`/customers/${id}`);
      return res.data;
    }
  });

  const [activeTab, setActiveTab] = useState('overview');
  const [editing, setEditing] = useState(false);
  const update = useUpdateCustomer();
  const saveEdit = (v: FormValues) => update.mutateAsync({ id: id!, data: {
    name: v.name, email: v.email, phone: v.phone || null, company: v.company || null, status: v.status,
    value: v.value === '' ? 0 : Number(v.value), currency: v.currency || undefined,
  } });

  const tabs = ['overview', 'activity', 'deals', 'tasks', 'docs', 'invoices', 'requisites', 'ai'];
  const { data: deals = [] } = useQuery({
    queryKey: ['deals', 'by-customer', id], enabled: activeTab === 'deals',
    queryFn: async () => (await api.get('/deals', { params: { customerId: id, limit: 100 } })).data.items ?? [],
  });

  if (isLoading) return <div className="flex h-full items-center justify-center"><Loader2 className="size-8 animate-spin text-white/50" /></div>;
  if ((error as { response?: { status?: number } } | null)?.response?.status === 404) return <PageNotice title={tr('cd.notFound')} text={tr('cd.notFoundText')} />;
  if (error || !customer) return <div className="p-12 text-center text-red-400">{tr('cd.loadErr')}</div>;

  return (
    <div className="space-y-6 flex flex-col h-full">
      <div className="flex flex-wrap items-start sm:items-center gap-3 sm:gap-4 shrink-0 mb-2">
        <Link to="/customers" aria-label={tr('c.backTo', { name: tr('nav.customers') })}
          className="shrink-0 inline-flex size-10 items-center justify-center text-white/50 hover:text-white rounded-full bg-black/40 border border-white/5 focus:outline-none focus-visible:ring-2 focus-visible:ring-sky-400/60">
          <ChevronLeft className="size-5" aria-hidden="true" />
        </Link>
        <div className="min-w-0 flex-1">
          <h1 className="text-2xl sm:text-3xl font-display font-bold tracking-tight text-white glow-text break-words">{customer.name}</h1>
          <p className="text-white/60 mt-1 text-sm flex items-center gap-2 min-w-0">
            <Building2 className="size-4 shrink-0" /> <span className="truncate">{customer.company || '—'}</span>
          </p>
        </div>
        <div className="w-full sm:w-auto flex flex-wrap items-center justify-end gap-2">
          <OwnerSelect resource="customers" id={customer.id} ownerUserId={customer.ownerUserId} />
          {can('customers.write') && <Button variant="outline" onClick={() => setEditing(true)} data-testid="customer-edit"
            className="bg-black/40 backdrop-blur-md border-white/10 text-white/70 hover:text-white">{tr('c.edit')}</Button>}
        </div>
      </div>

      <div className="flex gap-1 overflow-x-auto custom-scrollbar shrink-0 border-b border-white/10 rounded-t-xl bg-black/40 backdrop-blur-md px-1 pt-1">
        {tabs.map(tab => (
          <button
            key={tab}
            onClick={() => setActiveTab(tab)}
            className={`shrink-0 whitespace-nowrap px-3 sm:px-4 py-2 rounded-t-lg transition-colors text-sm font-medium border-b-2 ${
              activeTab === tab 
                ? 'text-white border-sky-500 bg-sky-500/10' 
                : 'text-white/50 border-transparent hover:text-white hover:bg-white/5'
            }`}
          >
            {tr(`dd.tab.${tab}`)}
          </button>
        ))}
      </div>

      <div className="flex-1 overflow-y-auto custom-scrollbar pb-10">
        {activeTab === 'overview' && (
          <div className="grid md:grid-cols-3 gap-6">
            <Card className="md:col-span-1 glass-card border-white/10 h-max">
              <CardContent className="p-6">
                <div className="size-20 rounded-2xl bg-indigo-500/20 text-indigo-300 border border-indigo-500/30 flex items-center justify-center text-3xl font-bold mb-6">
                  {customer.name.charAt(0)}
                </div>
                
                <div className="space-y-4">
                  <div>
                    <p className="text-xs text-white/40 uppercase tracking-wider font-semibold mb-1">{tr('c.status')}</p>
                    <Badge className={customer.status === 'Active' ? 'bg-emerald-500/10 text-emerald-400 border-emerald-500/20' : 'bg-red-500/10 text-red-400 border-red-500/20'}>
                      {tv(tr, 'cs.', customer.status)}
                    </Badge>
                  </div>
                  <div>
                    <p className="text-xs text-white/40 uppercase tracking-wider font-semibold mb-1">{tr('cd.totalRevenue')}</p>
                    <p className="text-xl font-mono text-white glow-text">{money(customer.value, (customer as any).currency)}</p>
                  </div>
                  <div className="pt-4 border-t border-white/10 space-y-3">
                    <div className="flex items-center gap-3 text-sm text-white/70">
                      <Mail className="size-4 text-white/40" />
                      {customer.email}
                    </div>
                    <div className="flex items-center gap-3 text-sm text-white/70">
                      <Phone className="size-4 text-white/40" />
                      {customer.phone ? <PhoneLink number={customer.phone} /> : '—'}
                    </div>
                    <div className="flex items-center gap-3 text-sm text-white/70">
                      <Calendar className="size-4 text-white/40" />
                      {tr('cd.since', { d: new Date(customer.createdAt).toLocaleDateString() })}
                    </div>
                  </div>
                </div>
              </CardContent>
            </Card>

            <div className="md:col-span-2"><Timeline entity="customers" id={id} canWrite={can('customers.write')} /></div>
          </div>
        )}

        {activeTab === 'activity' && <Timeline entity="customers" id={id} canWrite={can('customers.write')} />}

        {activeTab === 'ai' && <AiPanel kind="customers" id={customer.id} />}
        {activeTab === 'requisites' && (
          <Card className="glass-card border-white/10"><CardContent className="p-6 space-y-3">
            <p className="text-xs text-white/50">{tr('rq.customerHint')}</p>
            <RequisitesForm fields={['tin', 'pinfl', 'legalName', 'legalAddress', 'bankAccount', 'bankMfo', 'vatRegCode']} initial={customer}
              canEdit={can('customers.write')}
              onSave={async (b) => { await api.patch(`/customers/${id}`, b); await qc.invalidateQueries({ queryKey: ['customers', id] }); }} />
          </CardContent></Card>
        )}
        {activeTab === 'tasks' && <LinkedList route="tasks" filter={{ customerId: id }} empty={tr('cd.noTasks')} />}
        {activeTab === 'docs' && <LinkedList route="documents" filter={{ customerId: id }} empty={tr('cd.noDocs')} />}
        {activeTab === 'invoices' && <LinkedList route="invoices" filter={{ customerId: id }} quickAdd={false} empty={tr('cd.noInvoices')}
          subtitle={(r) => tr('cd.invSub', { a: money(Number(r.amount), r.currency), s: r.status === 'Paid' ? tr('cd.paid') : r.status === 'Cancelled' ? tr('fn.st.Cancelled') : tr('cd.unpaid'), d: new Date(r.dueDate).toLocaleDateString() })} />}

        {activeTab === 'deals' && (
          <Card className="glass-card border-white/10">
            <CardContent className="p-4 space-y-2">
              {deals.length === 0 && <p className="text-sm text-white/40">{tr('cd.noDeals')}</p>}
              {deals.map((d: any) => (
                <Link key={d.id} to={`/deals/${d.id}`} className="flex items-center justify-between p-3 rounded-lg bg-white/[0.02] border border-white/5 hover:bg-white/5 text-sm">
                  <span className="text-white">{d.title}</span>
                  <span className="text-white/50">{dataLabel(tr, d.stageName ?? d.stage)} · {money(Number(d.value ?? 0), d.currency)}</span>
                </Link>
              ))}
            </CardContent>
          </Card>
        )}

      </div>
      {editing && (
        <FormModal
          title={tr('cu.edit')}
          initial={{ name: customer.name ?? '', email: customer.email ?? '', phone: customer.phone ?? '', company: customer.company ?? '', status: customer.status ?? 'Active', value: String(customer.value ?? 0), currency: customer.currency ?? '' }}
          fields={[
            { name: 'name', label: tr('cu.name'), required: true, maxLength: 200 },
            { name: 'email', label: tr('c.email'), type: 'email', required: true },
            { name: 'phone', label: tr('c.phone') },
            { name: 'company', label: tr('c.company') },
            { name: 'status', label: tr('c.status'), type: 'select', options: ['Active', 'Inactive', 'Lead'].map((s) => ({ value: s, label: tr(`cs.${s}`) })) },
            { name: 'value', label: tr('cu.value'), type: 'number', min: 0 },
            { name: 'currency', label: tr('org.currency'), type: 'currency' },
          ]}
          onSubmit={saveEdit}
          onClose={() => setEditing(false)}
        />
      )}
    </div>
  );
}
