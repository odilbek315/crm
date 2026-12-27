import React, { useState } from 'react';
import { DateInput } from '../components/DateInput';
import { EInvoiceModal } from '../components/EInvoiceModal';
import { useFeature } from '../frontend/hooks/useBilling';
import { downloadCsv } from '../lib/csv';
import { listAll, apiErrorMessage, listTruncation, LIST_ALL_MAX } from '../lib/api';
import { useCan } from '../frontend/hooks/useCan';
import { 
  BarChart, Bar, XAxis, YAxis, Tooltip as RechartsTooltip, ResponsiveContainer
} from 'recharts';
import { 
  Download, TrendingUp, TrendingDown, ArrowUpRight, ArrowDownRight, Wallet, 
  Plus, Loader2, Calendar, ShoppingBag, Trash2
} from 'lucide-react';
import { Card, CardContent, CardHeader, CardTitle, CardDescription } from '../components/ui/card';
import { Button } from '../components/ui/button';
import { Badge } from '../components/ui/badge';
import { Input } from '../components/ui/input';
import { 
  useFinanceStats, 
  useInvoices, 
  useProducts, 
  useCreateInvoice, 
  usePayInvoice,
  useCancelInvoice,
} from '../frontend/hooks/useFinance';
import { CustomerSelect } from '../components/RemoteSelect';
import { InvoiceViewModal } from '../components/InvoiceViewModal';
import { TruncatedNotice } from '../components/TruncatedNotice';
import { useConfirm, useDialog, useToast } from '../components/ui/dialog';
import { useNewParam } from '../lib/useNewParam';
import { useI18n } from '../lib/i18n';
import { tv, csvValue } from '../lib/i18n-util';
import { useMoney } from '../lib/money';
import { useAuth } from '../lib/core/auth/AuthContext';
import { useMyAccess, type VatMode } from '../frontend/hooks/useOrgAdmin';
import { CurrencySelect } from '../components/CurrencySelect';
import { convert, useCurrencies } from '../frontend/hooks/useCurrencies';

export function FinancePage() {
  const can = useCan();
  const { money, compact, currency: base } = useMoney();
  const { data: fx } = useCurrencies();
  const [picked, setPicked] = useState('');
  const invoiceCurrency = picked || base;
  const { activeOrgId } = useAuth();
  const access = useMyAccess(activeOrgId).data;
  const [pickedVat, setPickedVat] = useState<VatMode | ''>('');
  const vatMode: VatMode = pickedVat || access?.vatMode || 'none';
  const vatRate = access?.vatRate ?? 12;
  const { t: tr } = useI18n();
  const [page, setPage] = useState(1);
  const limit = 8;

  // Live queries
  const { data: stats, isLoading: isStatsLoading, error: statsError } = useFinanceStats();
  const { data: invoicesResponse, isLoading: isInvoicesLoading, error: invoicesError } = useInvoices(page, limit);
  const { data: products } = useProducts();
  const confirm = useConfirm();
  const toast = useToast();
  const [viewing, setViewing] = useState<string | null>(null);
  const cancelInvoiceMutation = useCancelInvoice();
  // Ko'rsatkich yuklanmasa — 0 emas, "—"
  const statMoney = (v: number | undefined) => (statsError ? '—' : money(v));
  const monthNames = tr('c.months').split(','); // Intl'da o'zbekcha oy nomlari hamma brauzerda yo'q
  const monthLabel = (ym: string) => { const [y, m] = ym.split('-'); return m ? `${monthNames[Number(m) - 1] ?? m} ${y.slice(2)}` : ym; };

  // Mutations
  const createInvoiceMutation = useCreateInvoice();
  const payInvoiceMutation = usePayInvoice();

  // Modal & form states
  const [isModalOpen, setIsModalOpen] = useState(false);
  const [einvoice, setEinvoice] = useState<string | null>(null);
  const has = useFeature();
  const [createError, setCreateError] = useState('');
  const [customerId, setCustomerId] = useState('');
  const [dueDate, setDueDate] = useState('');
  const [formItems, setFormItems] = useState<{ productId: string; quantity: number }[]>([
    { productId: '', quantity: 1 }
  ]);

  const invoices = invoicesResponse?.data || [];
  const meta = invoicesResponse?.meta;

  // Form handling
  const handleAddItem = () => {
    setFormItems([...formItems, { productId: '', quantity: 1 }]);
  };

  const handleRemoveItem = (index: number) => {
    setFormItems(formItems.filter((_, i) => i !== index));
  };

  // Holat o'zgarmas (immutable) yangilanadi: eski massiv/obyekt o'zgartirilmaydi
  const handleItemChange = (index: number, field: 'productId' | 'quantity', value: string) => {
    setFormItems((items) => items.map((it, i) => i !== index ? it
      : field === 'productId' ? { ...it, productId: value } : { ...it, quantity: Math.max(1, Number(value) || 1) }));
  };

  // Real-time subtotal calculation for form preview
  const calculateFormPreview = () => {
    let subtotal = 0;
    let noRate = false;
    formItems.forEach(item => {
      if (item.productId && products) {
        const prod = products.find(p => p.id === item.productId);
        if (prod) {
          const price = convert(fx, prod.price, prod.currency, invoiceCurrency);
          if (price === null) noRate = true; else subtotal += price * item.quantity;
        }
      }
    });
    // Server bilan bir xil qoida (yaxlitlashni server qiladi)
    const tax = vatMode === 'added' ? (subtotal * vatRate) / 100 : vatMode === 'included' ? (subtotal * vatRate) / (100 + vatRate) : 0;
    const total = vatMode === 'added' ? subtotal + tax : subtotal;
    return { subtotal, tax, total, noRate };
  };

  const preview = calculateFormPreview();

  const handleCreateInvoice = (e: React.FormEvent) => {
    e.preventDefault();
    if (!customerId || !dueDate || formItems.some(item => !item.productId)) {
      setCreateError(tr('fn.fillAll'));
      return;
    }
    setCreateError('');

    createInvoiceMutation.mutate({
      customerId,
      dueDate,
      currency: invoiceCurrency,
      vatMode,
      items: formItems
    }, {
      onSuccess: () => {
        setIsModalOpen(false);
        setCustomerId('');
        setDueDate('');
        setFormItems([{ productId: '', quantity: 1 }]);
      },
      onError: (err: unknown) => setCreateError(apiErrorMessage(err, tr('fn.errGeneric'))),
    });
  };

  const handlePayInvoice = async (id: string) => {
    if (!(await confirm({ message: tr('fn.payConfirm'), confirmLabel: tr('fn.markPaid') }))) return;
    payInvoiceMutation.mutate(id, {
      onError: (err: unknown) => toast.error(tr('fn.payErr', { msg: apiErrorMessage(err, tr('fn.errGeneric')) })),
    });
  };
  const handleCancelInvoice = async (id: string) => {
    if (!(await confirm({ message: tr('iv.cancelConfirm'), danger: true, confirmLabel: tr('iv.cancelDo'), cancelLabel: tr('cf.back') }))) return;
    cancelInvoiceMutation.mutate(id, {
      onSuccess: () => toast.success(tr('iv.cancelled')),
      onError: (err: unknown) => toast.error(apiErrorMessage(err)),
    });
  };
  const openCreate = () => { setCreateError(''); setIsModalOpen(true); };
  useNewParam(openCreate, can('invoices.write'));
  const closeCreate = () => setIsModalOpen(false);
  const createDialogRef = useDialog(closeCreate);

  // Loading indicator for stats
  if (isStatsLoading) {
    return (
      <div className="flex h-[80vh] items-center justify-center">
        <Loader2 className="size-8 animate-spin text-sky-400" />
        <span className="ml-3 text-white/70">{tr('fn.loading')}</span>
      </div>
    );
  }

  return (
    <div className="space-y-6">
      {/* Header section */}
      <div className="flex flex-col sm:flex-row justify-between items-start sm:items-center gap-4">
        <div>
          <h1 className="text-3xl font-display font-bold tracking-tight text-white glow-text">{tr('fn.title')}</h1>
          <p className="text-white/60 mt-1 text-sm">{tr('fn.sub')}</p>
        </div>
        <div className="flex gap-3">
          {can('invoices.write') && (<Button 
            onClick={openCreate}
            className="bg-emerald-500/20 text-emerald-300 border border-emerald-500/30 hover:bg-emerald-500/30 shadow-[0_0_15px_rgba(16,185,129,0.15)] cursor-pointer"
          >
            <Plus className="size-4 mr-2" />
            {tr('fn.issue')}
          </Button>)}
          <Button 
            onClick={async () => {
              try {
                downloadCsv(`invoices-${new Date().toLocaleDateString('sv-SE')}.csv`,
                  ['customerName', 'amount', 'currency', 'vatMode', 'vatRate', 'vatAmount', 'status', 'dueDate', 'paidAt', 'createdAt'],
                  await listAll('/invoices'), (c) => tr(`csv.${c}`), csvValue(tr, 'invoices'));
                if (listTruncation.get('/invoices')) toast.info(tr('fn.exportTruncated', { n: LIST_ALL_MAX }));
              } catch (e) { toast.error(apiErrorMessage(e)); }
            }}
            variant="outline" 
            className="border-white/10 bg-white/5 text-white hover:bg-white/10 cursor-pointer"
          >
            <Download className="size-4 mr-2" />
            {tr('fn.export')}
          </Button>
        </div>
      </div>

      {statsError && <p role="alert" data-testid="finance-stats-error" className="rounded-lg border border-red-500/30 bg-red-500/10 px-4 py-3 text-sm text-red-200">{tr('fn.statsErr')}</p>}
      {/* Stats Cards */}
      <div className="grid grid-cols-1 md:grid-cols-3 gap-6 mb-6">
        <Card className="glass-card shadow-[inset_0_1px_1px_rgba(255,255,255,0.05)] relative overflow-hidden">
          <div className="absolute top-0 right-0 p-4 opacity-5 text-indigo-400">
            <Wallet className="size-16" />
          </div>
          <CardContent className="p-6">
            <p className="text-sm font-medium text-indigo-300 tracking-wide">{tr('fn.revenue')}</p>
            <p className="text-4xl font-display font-bold mt-2 text-white glow-text">
              {statMoney(stats?.totalRevenue)}
            </p>
            <div className="flex items-center gap-2 mt-4 text-sm text-white/50">
              <span className="flex items-center text-emerald-400 font-medium bg-emerald-500/10 px-1.5 py-0.5 rounded">
                <ArrowUpRight className="size-3 mr-1 text-emerald-400" />
                {statsError ? '—' : `${stats?.paidRatio || 0}%`}
              </span>
              {tr('fn.paidRatio')}
            </div>
          </CardContent>
        </Card>

        <Card className="glass-card">
          <CardContent className="p-6">
            <p className="text-sm font-medium text-white/50 tracking-wide">{tr('fn.outstanding')}</p>
            <p className="text-3xl font-display font-bold mt-2 text-rose-400">
              {statMoney(stats?.outstandingReceivables)}
            </p>
            <div className="flex items-center gap-2 mt-4 text-sm text-white/50">
              <span className="text-rose-400 font-medium bg-rose-500/10 px-1.5 py-0.5 rounded">
                {tr('fn.pending', { n: statsError ? '—' : stats?.unpaidCount || 0 })}
              </span>
              {tr('fn.overdue', { n: statsError ? '—' : stats?.overdueCount || 0 })}
            </div>
          </CardContent>
        </Card>

        <Card className="glass-card">
          <CardContent className="p-6">
            <p className="text-sm font-medium text-white/50 tracking-wide">{tr('fn.inventory')}</p>
            <p className="text-3xl font-display font-bold mt-2 text-emerald-400">
              {statMoney(stats?.inventoryValuation)}
            </p>
            <div className="flex items-center gap-2 mt-4 text-sm text-white/50">
              <span className="text-emerald-400 font-medium bg-emerald-500/10 px-1.5 py-0.5 rounded">
                {tr('fn.kinds', { n: products?.length || 0 })}
              </span>
              {tr('fn.activeProducts')}
            </div>
          </CardContent>
        </Card>
      </div>

      {/* Chart & Recent Activity */}
      <div className="grid gap-6 lg:grid-cols-2 mt-8">
        {/* Cash Flow Chart */}
        <Card className="glass-card">
          <CardHeader>
            <CardTitle className="text-white">{tr('fn.cashFlow')}</CardTitle>
            <CardDescription className="text-white/50">{tr('fn.cashFlowSub')}</CardDescription>
          </CardHeader>
          <CardContent className="h-[300px] w-full">
            {stats?.cashFlow && stats.cashFlow.length > 0 ? (
              <ResponsiveContainer width="100%" height="100%">
                <BarChart data={stats.cashFlow} margin={{ top: 20, right: 30, left: 20, bottom: 5 }}>
                  <XAxis dataKey="month" stroke="#a1a1aa" fontSize={12} tickLine={false} axisLine={false} tickFormatter={monthLabel} />
                  <YAxis stroke="#a1a1aa" fontSize={12} tickLine={false} axisLine={false} tickFormatter={(v) => compact(Number(v))} width={110} />
                  <RechartsTooltip 
                    cursor={{fill: 'rgba(255,255,255,0.05)'}}
                    contentStyle={{ backgroundColor: '#18181b', borderRadius: '8px', border: '1px solid rgba(255,255,255,0.1)' }}
                    itemStyle={{ color: '#fff' }}
                    labelFormatter={(m) => monthLabel(String(m))}
                    formatter={(v) => money(Number(v))}
                  />
                  <Bar dataKey="income" name={tr('fn.paidSeries')} fill="#10b981" radius={[4, 4, 0, 0]} barSize={20} />
                  <Bar dataKey="pending" name={tr('fn.pendingSeries')} fill="#f59e0b" radius={[4, 4, 0, 0]} barSize={20} />
                </BarChart>
              </ResponsiveContainer>
            ) : (
              <div className="flex h-full items-center justify-center text-white/40">{tr('fn.noChart')}</div>
            )}
          </CardContent>
        </Card>

        {/* Recent Invoices Table / List */}
        <Card className="flex flex-col glass-card">
          <CardHeader className="flex flex-row justify-between items-start">
            <div>
              <CardTitle className="text-white">{tr('fn.invoices')}</CardTitle>
              <CardDescription className="text-white/50">{tr('fn.invoicesSub')}</CardDescription>
            </div>
          </CardHeader>
          <CardContent className="flex-1 overflow-auto custom-scrollbar">
            {isInvoicesLoading ? (
              <div className="flex h-[200px] items-center justify-center">
                <Loader2 className="size-6 animate-spin text-sky-400" />
              </div>
            ) : invoicesError ? (
              <div role="alert" className="flex h-[200px] items-center justify-center text-center text-red-300 text-sm px-4">{tr('fn.invoicesErr', { msg: apiErrorMessage(invoicesError) })}</div>
            ) : invoices.length > 0 ? (
              <div className="space-y-4">
                {invoices.map(inv => (
                  <div key={inv.id} className="flex flex-wrap items-center justify-between gap-3 p-3 rounded-lg hover:bg-white/5 transition-colors border border-transparent hover:border-white/5" data-testid="invoice-row">
                    <button type="button" onClick={() => setViewing(inv.id)} aria-label={tr('iv.viewAria', { name: inv.customer?.name || tr('fn.unknownCustomer') })}
                      className="flex items-center gap-4 text-left min-w-0 rounded-md focus:outline-none focus-visible:ring-2 focus-visible:ring-sky-400/60">
                      <div className={`p-2 rounded-full ${inv.status === 'Paid' ? 'bg-emerald-500/10 text-emerald-400' : inv.status === 'Overdue' ? 'bg-rose-500/10 text-rose-400' : 'bg-amber-500/10 text-amber-400'}`}>
                        {inv.status === 'Paid' ? <TrendingUp className="size-4" /> : <TrendingDown className="size-4" />}
                      </div>
                      <div>
                        <p className="text-sm font-medium text-white">{inv.customer?.name || tr('fn.unknownCustomer')}</p>
                        <p className="text-xs text-white/50">{tr('fn.due', { d: new Date(inv.dueDate).toLocaleDateString() })}</p>
                      </div>
                    </button>
                    <div className="text-right flex flex-wrap items-center justify-end gap-2 sm:gap-4">
                      <div>
                        <p className="font-mono font-medium text-white">
                          {money(inv.amount, inv.currency)}
                        </p>
                        {inv.vatMode !== 'none' && inv.vatMode && (
                          <p className="text-[11px] text-white/40">{tr(inv.vatMode === 'included' ? 'vat.lineIncluded' : 'vat.lineAdded', { r: inv.vatRate })}: {money(inv.vatAmount, inv.currency)}</p>
                        )}
                        <Badge className={`mt-1 text-[11px] leading-tight px-1.5 py-0 bg-transparent border ${
                          inv.status === 'Paid' ? 'border-emerald-500/30 text-emerald-300' : 
                          inv.status === 'Cancelled' ? 'border-white/20 text-white/50 line-through' :
                          inv.status === 'Overdue' ? 'border-rose-500/30 text-rose-300' : 
                          'border-amber-500/30 text-amber-300'
                        }`}>
                          {tv(tr, 'fn.st.', inv.status === 'Paid' || inv.status === 'Overdue' || inv.status === 'Cancelled' ? inv.status : 'Unpaid')}
                        </Badge>
                      </div>
                      {has('einvoice') && (
                        <Button size="sm" variant="ghost" onClick={() => setEinvoice(inv.id)} className="border border-white/10 text-white/70 hover:bg-white/10 cursor-pointer">
                          {tr('ef.button')}
                        </Button>
                      )}
                      <Button size="sm" variant="ghost" onClick={() => setViewing(inv.id)} data-testid="invoice-view-btn" className="border border-white/10 text-white/70 hover:bg-white/10 cursor-pointer">
                        {tr('iv.view')}
                      </Button>
                      {inv.status !== 'Paid' && inv.status !== 'Cancelled' && can('invoices.write') && (
                        <Button
                          size="sm"
                          variant="ghost"
                          disabled={payInvoiceMutation.isPending}
                          onClick={() => handlePayInvoice(inv.id)}
                          className="bg-emerald-500/10 text-emerald-400 hover:bg-emerald-500/20 border border-emerald-500/20 cursor-pointer min-w-[75px] flex items-center justify-center"
                        >
                          {payInvoiceMutation.isPending && payInvoiceMutation.variables === inv.id ? (
                            <Loader2 className="size-3.5 animate-spin" />
                          ) : (
                            tr('fn.markPaid')
                          )}
                        </Button>
                      )}
                    </div>
                  </div>
                ))}
              </div>
            ) : (
              <div className="flex h-[200px] items-center justify-center text-white/40">{tr('fn.empty')}</div>
            )}
          </CardContent>
          
          {/* Pagination */}
          {meta && meta.totalPages > 1 && (
            <div className="p-4 border-t border-white/10 flex items-center justify-between">
              <span className="text-xs text-white/50">{tr('fn.page', { p: meta.page, n: meta.totalPages })}</span>
              <div className="flex gap-2">
                <Button 
                  size="sm" 
                  disabled={meta.page <= 1} 
                  onClick={() => setPage(p => Math.max(1, p - 1))}
                  className="bg-white/5 text-white border border-white/10 disabled:opacity-40"
                >
                  {tr('fn.back')}
                </Button>
                <Button 
                  size="sm" 
                  disabled={meta.page >= meta.totalPages} 
                  onClick={() => setPage(p => Math.min(meta.totalPages, p + 1))}
                  className="bg-white/5 text-white border border-white/10 disabled:opacity-40"
                >
                  {tr('fn.forward')}
                </Button>
              </div>
            </div>
          )}
        </Card>
      </div>

      {viewing && (
        <InvoiceViewModal invoiceId={viewing} onClose={() => setViewing(null)}
          busy={payInvoiceMutation.isPending || cancelInvoiceMutation.isPending}
          onPay={can('invoices.write') ? () => handlePayInvoice(viewing) : undefined}
          onCancel={can('invoices.write') ? () => handleCancelInvoice(viewing) : undefined}
          onEInvoice={has('einvoice') ? () => { setEinvoice(viewing); setViewing(null); } : undefined} />
      )}
      {einvoice && <EInvoiceModal invoiceId={einvoice} canWrite={can('invoices.write')} onClose={() => setEinvoice(null)} />}
      {/* Invoice Creation Modal */}
      {isModalOpen && (
        <div ref={createDialogRef} tabIndex={-1} className="fixed inset-0 z-50 flex items-center justify-center p-4 bg-black/70 backdrop-blur-md outline-none" role="dialog" aria-modal="true" aria-label={tr('fn.modal')}>
          <Card className="w-full max-w-2xl max-h-[92vh] overflow-y-auto custom-scrollbar bg-surface border-white/10 shadow-2xl">
            <div className="p-6 border-b border-white/10 flex justify-between items-center bg-white/[0.02]">
              <h2 className="text-xl font-bold text-white flex items-center gap-2">
                <ShoppingBag className="size-5 text-emerald-400" />
                {tr('fn.modal')}
              </h2>
              <Button variant="ghost" onClick={closeCreate} aria-label={tr('sl.close')} className="text-white/60 hover:text-white">✕</Button>
            </div>
            
            <form onSubmit={handleCreateInvoice} className="p-6 space-y-4">
              <div className="grid grid-cols-1 md:grid-cols-2 gap-4">
                <div>
                  <label htmlFor="inv-customer" className="block text-xs text-white/70 mb-1 font-medium">{tr('fn.customer')}</label>
                  <CustomerSelect id="inv-customer" required value={customerId} onChange={(v) => setCustomerId(v)} placeholder={tr('fn.pickCustomer')}
                    className="w-full h-10 px-3 py-2 rounded-md bg-white/5 border border-white/10 text-white text-sm placeholder:text-white/40" testId="invoice-customer" />
                </div>
                <div>
                  <label htmlFor="inv-due" className="block text-xs text-white/70 mb-1 font-medium">{tr('fn.dueDate')}</label>
                  <DateInput id="inv-due" required value={dueDate} onChange={setDueDate}
                    className="flex h-9 w-full rounded-md border border-input bg-transparent px-3 py-1 text-sm shadow-sm transition-colors placeholder:text-muted-foreground focus-visible:outline-none focus-visible:ring-1 focus-visible:ring-ring disabled:cursor-not-allowed disabled:opacity-50 bg-white/5 border-white/10 text-white" />
                </div>
              </div>

              {access?.vatMode && access.vatMode !== 'none' && (
                <div>
                  <label className="block text-xs text-white/70 mb-1 font-medium" htmlFor="inv-vat">{tr('vat.title')}</label>
                  <select id="inv-vat" value={vatMode} onChange={(e) => setPickedVat(e.target.value as VatMode)} className="w-full h-10 px-3 py-2 rounded-md bg-white/5 border border-white/10 text-white text-sm">
                    <option value="included" className="bg-surface">{tr('vat.included')} ({vatRate}%)</option>
                    <option value="added" className="bg-surface">{tr('vat.added')} ({vatRate}%)</option>
                    <option value="none" className="bg-surface">{tr('vat.none')}</option>
                  </select>
                </div>
              )}
              <div>
                <label htmlFor="inv-currency" className="block text-xs text-white/70 mb-1 font-medium">{tr('org.currency')}</label>
                <CurrencySelect id="inv-currency" value={invoiceCurrency} onChange={setPicked} className="w-full h-10 px-3 py-2 rounded-md bg-white/5 border border-white/10 text-white text-sm" />
                {preview.noRate && <p className="text-xs text-amber-300 mt-1">{tr('fx.noRatePreview')}</p>}
              </div>

              <TruncatedNotice path="/products" />
              {/* Items Section */}
              <div className="space-y-3 pt-2">
                <div className="flex justify-between items-center">
                  <h3 className="text-sm font-semibold text-white/90">{tr('fn.items')}</h3>
                  <Button 
                    type="button" 
                    size="sm" 
                    onClick={handleAddItem}
                    className="bg-white/5 border border-white/10 text-white hover:bg-white/10"
                  >
                    {tr('fn.addItem')}
                  </Button>
                </div>

                <div className="max-h-[200px] overflow-y-auto space-y-2 pr-1 custom-scrollbar">
                  {formItems.map((item, idx) => (
                    <div key={idx} className="flex gap-2 items-center">
                      <div className="flex-1">
                        <select
                          required
                          aria-label={`${tr('fn.pickProduct')} ${idx + 1}`}
                          className="w-full h-10 px-3 py-2 rounded-md bg-white/5 border border-white/10 text-white text-sm"
                          value={item.productId}
                          onChange={e => handleItemChange(idx, 'productId', e.target.value)}
                        >
                          <option value="" className="bg-surface">{tr('fn.pickProduct')}</option>
                          {products?.map(p => (
                            <option key={p.id} value={p.id} disabled={p.kind !== 'service' && p.stock <= 0} className="bg-surface">
                              {p.kind === 'service' ? tr('fn.serviceOpt', { name: p.name, price: money(p.price, p.currency) }) : tr('fn.productOpt', { name: p.name, price: money(p.price, p.currency), stock: p.stock })}
                            </option>
                          ))}
                        </select>
                      </div>
                      <div className="w-24">
                        <Input 
                          required
                          type="number"
                          min="1"
                          aria-label={`${tr('fn.qty')} ${idx + 1}`}
                          placeholder={tr('fn.qty')}
                          value={item.quantity}
                          onChange={e => handleItemChange(idx, 'quantity', e.target.value)}
                          className="bg-white/5 border-white/10 text-white text-center"
                        />
                      </div>
                      {formItems.length > 1 && (
                        <Button 
                          type="button" 
                          variant="ghost" 
                          onClick={() => handleRemoveItem(idx)}
                          aria-label={tr('fn.removeItem', { n: idx + 1 })}
                          className="text-rose-400 hover:bg-rose-500/10 border border-transparent hover:border-rose-500/20"
                        >
                          <Trash2 className="size-4" />
                        </Button>
                      )}
                    </div>
                  ))}
                </div>
              </div>

              {/* Total Calculation Preview */}
              <div className="p-4 rounded-lg bg-white/[0.02] border border-white/10 space-y-2 mt-4">
                <div className="flex justify-between text-sm text-white/50">
                  <span>{tr('fn.subtotal')}</span>
                  <span>{money(preview.subtotal, invoiceCurrency)}</span>
                </div>
                {vatMode !== 'none' && (
                  <div className="flex justify-between text-sm text-white/50">
                    <span>{tr(vatMode === 'included' ? 'vat.lineIncluded' : 'vat.lineAdded', { r: vatRate })}</span>
                    <span>{money(preview.tax, invoiceCurrency)}</span>
                  </div>
                )}
                <div className="flex justify-between text-base font-bold text-white border-t border-white/5 pt-2">
                  <span>{tr('fn.total')}</span>
                  <span className="text-emerald-400">{money(preview.total, invoiceCurrency)}</span>
                </div>
              </div>

              {createError && <p role="alert" className="text-sm text-red-400">{tr('fn.createErr', { msg: createError })}</p>}
              <div className="flex justify-end gap-3 pt-4 border-t border-white/10">
                <Button type="button" variant="ghost" onClick={closeCreate} className="text-white hover:bg-white/5">
                  {tr('c.cancel')}
                </Button>
                <Button 
                  type="submit" 
                  disabled={createInvoiceMutation.isPending}
                  className="bg-emerald-500 hover:bg-emerald-600 text-white cursor-pointer shadow-lg shadow-emerald-500/20"
                >
                  {createInvoiceMutation.isPending ? (
                    <>
                      <Loader2 className="size-4 mr-2 animate-spin text-white" />
                      {tr('fn.creating')}
                    </>
                  ) : tr('fn.issue')}
                </Button>
              </div>
            </form>
          </Card>
        </div>
      )}
    </div>
  );
}

export default FinancePage;
