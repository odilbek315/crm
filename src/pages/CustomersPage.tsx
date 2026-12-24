import React, { useEffect, useState } from 'react';
import { useCan } from '../frontend/hooks/useCan';
import { Plus, Search, Loader2, Trash2, Edit, ChevronLeft, ChevronRight, Upload } from 'lucide-react';
import { ImportModal } from '../components/ImportModal';
import { useFeature } from '../frontend/hooks/useBilling';
import { Card } from '../components/ui/card';
import { Button } from '../components/ui/button';
import { Input } from '../components/ui/input';
import { Badge } from '../components/ui/badge';
import { 
  useCustomers, 
  useCreateCustomer, 
  useUpdateCustomer, 
  useDeleteCustomer 
} from '../frontend/hooks/useCustomers';
import { useI18n } from '../lib/i18n';
import { Link } from 'react-router-dom';
import { apiErrorMessage } from '../lib/api';
import { tv } from '../lib/i18n-util';
import { useMoney } from '../lib/money';
import { CurrencySelect } from '../components/CurrencySelect';
import { useConfirm, useDialog, useToast } from '../components/ui/dialog';
import { useNewParam } from '../lib/useNewParam';

export function CustomersPage() {
  const can = useCan();
  const has = useFeature();
  const [importing, setImporting] = useState(false);
  const { money, currency } = useMoney();
  const { t } = useI18n();
  const [page, setPage] = useState(1);
  const [searchQuery, setSearchQuery] = useState('');
  const [q, setQ] = useState('');
  const confirm = useConfirm();
  const toast = useToast();
  // Qidiruv serverda (barcha sahifalar bo'yicha), kechiktirib; yangi qidiruvda 1-sahifaga qaytadi
  useEffect(() => { const h = setTimeout(() => { setQ(searchQuery.trim()); setPage(1); }, 300); return () => clearTimeout(h); }, [searchQuery]);
  const [isModalOpen, setIsModalOpen] = useState(false);
  const [editingCustomer, setEditingCustomer] = useState<any>(null);
  
  const [formData, setFormData] = useState({
    name: '',
    email: '',
    phone: '',
    company: '',
    status: 'Active',
    value: 0,
    currency: ''
  });

  // Fetch paginated customers from backend
  const { data: customersResponse, isLoading, error, isFetching } = useCustomers(page, 10, q);
  
  // CRUD mutations
  const createCustomerMutation = useCreateCustomer();
  const updateCustomerMutation = useUpdateCustomer();
  const deleteCustomerMutation = useDeleteCustomer();

  const saveError = createCustomerMutation.error ?? updateCustomerMutation.error;

  const handleOpenModal = (customer?: any) => {
    createCustomerMutation.reset();
    updateCustomerMutation.reset();
    if (customer) {
      setEditingCustomer(customer);
      setFormData({
        name: customer.name,
        email: customer.email,
        phone: customer.phone || '',
        company: customer.company || '',
        status: customer.status,
        value: customer.value || 0,
        currency: customer.currency || currency
      });
    } else {
      setEditingCustomer(null);
      resetForm();
    }
    setIsModalOpen(true);
  };

  const resetForm = () => {
    setFormData({ name: '', email: '', phone: '', company: '', status: 'Active', value: 0, currency: '' });
  };
  useNewParam(() => handleOpenModal(), can('customers.write'));
  const closeModal = () => setIsModalOpen(false);
  const dialogRef = useDialog(closeModal);
  const removeCustomer = async (customer: { id?: string; name: string }) => {
    if (!(await confirm({ message: t('cu.deleteConfirm', { name: customer.name }), danger: true, confirmLabel: t('c.delete') }))) return;
    deleteCustomerMutation.mutate(customer.id!, { onError: (e) => toast.error(apiErrorMessage(e)) });
  };

  const handleSubmit = (e: React.FormEvent) => {
    e.preventDefault();
    if (editingCustomer) {
      updateCustomerMutation.mutate({ 
        id: editingCustomer.id, 
        data: { ...formData, currency: formData.currency || currency } 
      }, {
        onSuccess: () => {
          setIsModalOpen(false);
          setEditingCustomer(null);
          resetForm();
        }
      });
    } else {
      createCustomerMutation.mutate({ ...formData, currency: formData.currency || currency }, {
        onSuccess: () => {
          setIsModalOpen(false);
          resetForm();
        }
      });
    }
  };

  const customers = customersResponse?.data || [];
  const meta = customersResponse?.meta;

  // Qidiruv serverda bajariladi (q) — bu yerda faqat joriy sahifa natijasi
  const filteredCustomers = customers;

  return (
    <div className="space-y-6">
      {importing && <ImportModal entity="customers" onClose={() => setImporting(false)} />}
      <div className="flex flex-col sm:flex-row justify-between items-start sm:items-center gap-4">
        <div>
          <h1 className="text-3xl font-display font-bold tracking-tight text-white glow-text">{t('cu.title')}</h1>
          <p className="text-white/60 mt-1 text-sm">{t('cu.sub')}</p>
        </div>
        <div className="flex gap-2">
          {can('customers.write') && has('import') && (<Button variant="ghost" onClick={() => setImporting(true)} className="border border-white/10 text-white/80 hover:bg-white/10 cursor-pointer">
            <Upload className="size-4 mr-2" />{t('imp.button')}
          </Button>)}
          {can('customers.write') && (<Button onClick={() => handleOpenModal()} className="bg-sky-500/20 text-sky-300 border border-sky-500/30 hover:bg-sky-500/30 shadow-[0_0_15px_rgba(14,165,233,0.15)] cursor-pointer">
            <Plus className="size-4 mr-2" />
            {t('cu.new')}
          </Button>)}
        </div>
      </div>

      <Card className="flex flex-col min-h-[500px] overflow-hidden glass-card border-white/10 backdrop-blur-md">
        {/* Search Header */}
        <div className="p-4 border-b border-white/10 flex flex-col sm:flex-row gap-4 items-center bg-white/[0.02]">
          <div className="relative flex-1 w-full max-w-sm">
            <Search className="absolute left-3 top-1/2 -translate-y-1/2 size-4 text-white/40" />
            <Input 
              placeholder={t('cu.search')} 
              className="pl-9 bg-black/40 border-white/10 text-white placeholder:text-white/30 shadow-[inset_0_2px_4px_rgba(0,0,0,0.2)]"
              value={searchQuery}
              aria-label={t('cu.search')}
              data-testid="customer-search"
              onChange={(e) => setSearchQuery(e.target.value)}
            />
            {isFetching && !isLoading && <Loader2 className="absolute right-3 top-1/2 -translate-y-1/2 size-4 animate-spin text-white/40" />}
          </div>
        </div>
        
        {/* Table Content */}
        <div className="flex-1 overflow-x-auto">
          {isLoading ? (
            <div className="flex h-60 items-center justify-center">
               <Loader2 className="size-8 animate-spin text-white/50" />
            </div>
          ) : error ? (
            <div className="p-12 text-center text-red-400">{t('c.loadFailed')}</div>
          ) : (
            <table className="w-full text-sm text-left whitespace-nowrap">
              <thead className="text-xs text-muted-foreground uppercase bg-white/[0.01] border-b border-white/10">
                <tr>
                  <th className="px-6 py-4 font-medium pl-6">{t('cu.col.name')}</th>
                  <th className="px-6 py-4 font-medium">{t('c.status')}</th>
                  <th className="px-6 py-4 font-medium text-right">{t('cu.col.revenue')}</th>
                  <th className="px-6 py-4 font-medium text-right pr-6">{t('c.actions')}</th>
                </tr>
              </thead>
              <tbody className="divide-y divide-white/5">
                {filteredCustomers.map((customer) => (
                  <tr key={customer.id} className="hover:bg-white/[0.03] transition-colors group">
                    <td className="px-6 py-4 pl-6">
                      <div className="flex items-center gap-3">
                        <div className="size-8 rounded bg-gradient-to-br from-white/10 to-white/5 flex items-center justify-center font-display font-bold text-xs border border-white/10">
                          {customer.name.substring(0, 2).toUpperCase()}
                        </div>
                        <div>
                          <Link to={`/customers/${customer.id}`} className="font-medium text-white hover:text-sky-400 hover:underline">{customer.name}</Link>
                          <div className="text-xs text-white/50 mt-0.5">{[customer.email, customer.phone, customer.company].filter(Boolean).join(' • ')}</div>
                        </div>
                      </div>
                    </td>
                    <td className="px-6 py-4">
                      <Badge variant={customer.status === 'Active' ? 'success' : 'secondary'} className="bg-opacity-10 shadow-none">
                        {tv(t, 'cs.', customer.status)}
                      </Badge>
                    </td>
                    <td className="px-6 py-4 text-right font-mono">
                      <span className="font-medium text-white">{money(customer.value, (customer as any).currency)}</span>
                    </td>
                    <td className="px-6 py-4 text-right pr-6">
                      <div className="flex items-center justify-end gap-2 transition-opacity [@media(hover:hover)]:opacity-0 [@media(hover:hover)]:group-hover:opacity-100 focus-within:opacity-100">
                        {can('customers.write') && (<Button variant="ghost" size="icon" className="size-8 cursor-pointer" aria-label={t('cu.editAria', { name: customer.name })} onClick={() => handleOpenModal(customer)}>
                          <Edit className="size-4 text-white/60 hover:text-sky-400" />
                        </Button>)}
                        {can('customers.delete') && (<Button variant="ghost" size="icon" className="size-8 cursor-pointer" aria-label={t('cu.deleteAria', { name: customer.name })} onClick={() => removeCustomer(customer)}>
                          <Trash2 className="size-4 text-white/60 hover:text-red-400" />
                        </Button>)}
                      </div>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          )}
          {!isLoading && filteredCustomers.length === 0 && (
            <div className="p-12 text-center text-white/40">
              {q ? t('cu.noneSearch', { q }) : t('cu.none')}
            </div>
          )}
        </div>

        {/* Server Pagination Footer */}
        {meta && meta.totalPages > 1 && (
          <div className="p-4 border-t border-white/10 flex items-center justify-between bg-white/[0.01]">
            <div className="text-xs text-white/50">
              {t('cu.page', { page: meta.page, pages: meta.totalPages, total: meta.totalItems })}
            </div>
            <div className="flex gap-2">
              <Button 
                variant="ghost" 
                size="sm" 
                disabled={meta.page <= 1} 
                onClick={() => setPage(p => Math.max(1, p - 1))}
                className="text-white hover:bg-white/5 border border-white/10 disabled:opacity-40 disabled:cursor-not-allowed cursor-pointer"
              >
                <ChevronLeft className="size-4 mr-1" />
                {t('c.prev')}
              </Button>
              <Button 
                variant="ghost" 
                size="sm" 
                disabled={meta.page >= meta.totalPages} 
                onClick={() => setPage(p => Math.min(meta.totalPages, p + 1))}
                className="text-white hover:bg-white/5 border border-white/10 disabled:opacity-40 disabled:cursor-not-allowed cursor-pointer"
              >
                {t('c.next')}
                <ChevronRight className="size-4 ml-1" />
              </Button>
            </div>
          </div>
        )}
      </Card>

      {/* New/Edit Customer Modal */}
      {isModalOpen && (
        <div ref={dialogRef} tabIndex={-1} className="fixed inset-0 z-50 flex items-center justify-center p-4 bg-black/60 backdrop-blur-sm outline-none" role="dialog" aria-modal="true" aria-labelledby="cu-modal-title">
          <Card className="w-full max-w-md bg-[#0a0a0a] border-white/10 shadow-2xl">
            <div className="p-6 border-b border-white/10">
              <h2 id="cu-modal-title" className="text-xl font-bold text-white">{editingCustomer ? t('cu.edit') : t('cu.new')}</h2>
            </div>
            <form onSubmit={handleSubmit} className="p-6 space-y-4">
              <div>
                <label htmlFor="cu-name" className="block text-xs text-white/70 mb-1 font-medium">{t('cu.name')}</label>
                <Input id="cu-name" required value={formData.name} onChange={e => setFormData({...formData, name: e.target.value})} className="bg-white/5 border-white/10 text-white placeholder:text-white/30" />
              </div>
              <div>
                <label htmlFor="cu-email" className="block text-xs text-white/70 mb-1 font-medium">{t('c.email')}</label>
                <Input id="cu-email" required type="email" value={formData.email} onChange={e => setFormData({...formData, email: e.target.value})} className="bg-white/5 border-white/10 text-white placeholder:text-white/30" />
              </div>
 <div>
                <label htmlFor="cu-phone" className="block text-xs text-white/70 mb-1 font-medium">{t('c.phone')}</label>
                <Input id="cu-phone" type="tel" inputMode="tel" autoComplete="tel" maxLength={50} value={formData.phone} onChange={e => setFormData({...formData, phone: e.target.value})} placeholder="+998 90 123 45 67" className="bg-white/5 border-white/10 text-white placeholder:text-white/30" />
              </div>
              <div>
                <label htmlFor="cu-company" className="block text-xs text-white/70 mb-1 font-medium">{t('c.company')}</label>
                <Input id="cu-company" value={formData.company} onChange={e => setFormData({...formData, company: e.target.value})} className="bg-white/5 border-white/10 text-white placeholder:text-white/30" />
              </div>
              <div>
                <label htmlFor="cu-status" className="block text-xs text-white/70 mb-1 font-medium">{t('c.status')}</label>
                <select 
                  id="cu-status"
                  className="w-full h-10 px-3 py-2 rounded-md bg-white/5 border border-white/10 text-white text-sm"
                  value={formData.status}
                  onChange={e => setFormData({...formData, status: e.target.value})}
                >
                  <option value="Active" className="bg-[#0a0a0a]">{t('cs.Active')}</option>
                  <option value="Inactive" className="bg-[#0a0a0a]">{t('cs.Inactive')}</option>
                  <option value="Lead" className="bg-[#0a0a0a]">{t('cs.Lead')}</option>
                </select>
              </div>
              <div>
                <label htmlFor="cu-value" className="block text-xs text-white/70 mb-1 font-medium">{t('cu.value')}</label>
                <div className="flex gap-2">
                  <Input id="cu-value" type="number" min={0} step="any" value={formData.value} onChange={e => setFormData({...formData, value: Number(e.target.value)})} className="bg-white/5 border-white/10 text-white placeholder:text-white/30" />
                  <CurrencySelect short value={formData.currency || currency} onChange={v => setFormData({...formData, currency: v})} className="h-10 rounded-md bg-white/5 border border-white/10 text-white text-sm px-2" />
                </div>
              </div>
              {saveError ? <p role="alert" className="text-sm text-red-400">{apiErrorMessage(saveError)}</p> : null}
              <div className="flex justify-end gap-2 mt-6">
                <Button type="button" variant="ghost" onClick={closeModal} className="text-white hover:bg-white/5">{t('c.cancel')}</Button>
                <Button 
                  type="submit" 
                  disabled={createCustomerMutation.isPending || updateCustomerMutation.isPending} 
                  className="bg-sky-500 hover:bg-sky-600 text-white cursor-pointer"
                >
                  {(createCustomerMutation.isPending || updateCustomerMutation.isPending) ? t('c.saving') : t('cu.saveBtn')}
                </Button>
              </div>
            </form>
          </Card>
        </div>
      )}
    </div>
  );
}
export default CustomersPage;
