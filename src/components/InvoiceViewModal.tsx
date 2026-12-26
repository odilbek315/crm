import React from 'react';
import { createPortal } from 'react-dom';
import { useQuery } from '@tanstack/react-query';
import { Ban, CheckCircle, FileText, Loader2, Printer } from 'lucide-react';
import { api, apiErrorMessage } from '../lib/api';
import { useI18n } from '../lib/i18n';
import { tv } from '../lib/i18n-util';
import { useMoney } from '../lib/money';
import { useTenant } from '../lib/core/tenant/TenantContext';
import { Modal } from './ui/dialog';
import { Button } from './ui/button';

interface InvoiceRow {
  id: string; amount: number | string; currency: string; status: string; dueDate: string; createdAt: string; paidAt: string | null;
  customerId: string; customerName?: string | null; vatMode?: string; vatRate?: number | string; vatAmount?: number | string;
}
interface Item { id: string; productId: string | null; description: string; quantity: number | string; unitPrice: number | string; lineTotal: number | string }
interface Customer { name: string; company?: string | null; email?: string; phone?: string | null; tin?: string | null; legalName?: string | null; legalAddress?: string | null; bankAccount?: string | null; bankMfo?: string | null }

export const invoiceNumber = (id: string) => id.slice(0, 8).toUpperCase();

/** Hisob-fakturani ko'rish (hujjatlar doim modal oynada ochiladi): qatorlar, QQS, mijoz rekvizitlari, chop etish/PDF. */
export function InvoiceViewModal({ invoiceId, onClose, onPay, onCancel, onEInvoice, busy }: {
  invoiceId: string;
  onClose: () => void;
  onPay?: () => void;
  onCancel?: () => void;
  onEInvoice?: () => void;
  busy?: boolean;
}) {
  const { t } = useI18n();
  const inv = useQuery<InvoiceRow>({ queryKey: ['invoices', 'detail', invoiceId], queryFn: async () => (await api.get(`/invoices/${invoiceId}`)).data });
  const items = useQuery<Item[]>({ queryKey: ['invoices', 'items', invoiceId], queryFn: async () => (await api.get(`/invoices/${invoiceId}/items`)).data });
  const customer = useQuery<Customer>({
    queryKey: ['customers', 'detail', inv.data?.customerId], enabled: !!inv.data?.customerId, retry: false,
    queryFn: async () => (await api.get(`/customers/${inv.data!.customerId}`)).data,
  });
  const loading = inv.isLoading || items.isLoading;
  const error = inv.error ?? items.error;
  const unpaid = !!inv.data && inv.data.status !== 'Paid' && inv.data.status !== 'Cancelled';

  return (
    <Modal title={t('iv.title', { n: invoiceNumber(invoiceId) })} onClose={onClose} className="max-w-3xl">
      <div className="p-5" data-testid="invoice-view">
        {loading ? (
          <div className="flex h-40 items-center justify-center"><Loader2 className="size-6 animate-spin text-white/50" /></div>
        ) : error || !inv.data ? (
          <p role="alert" className="text-sm text-red-300">{apiErrorMessage(error)}</p>
        ) : (
          <InvoiceDocument inv={inv.data} items={items.data ?? []} customer={customer.data} />
        )}
      </div>
      {inv.data && (
        <div className="px-5 pb-5 flex flex-wrap justify-end gap-2">
          {onCancel && unpaid && (
            <Button variant="ghost" disabled={busy} onClick={onCancel} data-testid="invoice-cancel" className="mr-auto text-red-400 hover:bg-red-500/10 border border-red-500/20">
              <Ban className="size-4 mr-2" />{t('iv.cancel')}
            </Button>
          )}
          {onEInvoice && <Button variant="ghost" onClick={onEInvoice} className="border border-white/10 text-white/80 hover:bg-white/10"><FileText className="size-4 mr-2" />{t('ef.button')}</Button>}
          <Button variant="ghost" onClick={() => window.print()} data-testid="invoice-print" className="border border-white/10 text-white/80 hover:bg-white/10">
            <Printer className="size-4 mr-2" />{t('iv.print')}
          </Button>
          {onPay && unpaid && (
            <Button disabled={busy} onClick={onPay} className="bg-emerald-500/20 text-emerald-300 border border-emerald-500/30 hover:bg-emerald-500/30">
              <CheckCircle className="size-4 mr-2" />{t('fn.markPaid')}
            </Button>
          )}
        </div>
      )}
      {/* Chop etish nusxasi: ilova ustidan alohida, oq fonda (index.css dagi @media print) */}
      {inv.data && createPortal(
        <div className="print-only"><InvoiceDocument inv={inv.data} items={items.data ?? []} customer={customer.data} print /></div>,
        document.body,
      )}
    </Modal>
  );
}

function InvoiceDocument({ inv, items, customer, print }: { inv: InvoiceRow; items: Item[]; customer?: Customer; print?: boolean }) {
  const { t } = useI18n();
  const { money } = useMoney();
  const { currentTenant } = useTenant();
  const vatMode = inv.vatMode ?? 'none';
  const vat = Number(inv.vatAmount ?? 0);
  const total = Number(inv.amount);
  const subtotal = vatMode === 'added' ? total - vat : total;
  const muted = print ? 'text-gray-600' : 'text-white/50';
  const strong = print ? 'text-gray-900' : 'text-white';
  const line = print ? 'border-gray-300' : 'border-white/10';
  const date = (d: string | null) => (d ? new Date(d).toLocaleDateString() : '—');
  const status = tv(t, 'fn.st.', inv.status === 'Unpaid' && new Date(inv.dueDate) < new Date(new Date().toDateString()) ? 'Overdue' : inv.status);

  return (
    <div className={`space-y-5 text-sm ${strong}`}>
      <div className="flex flex-wrap justify-between gap-4">
        <div>
          <p className={`text-xs uppercase tracking-wider ${muted}`}>{t('iv.seller')}</p>
          <p className="font-semibold">{currentTenant?.name ?? '—'}</p>
        </div>
        <div className="text-right">
          <p className="text-lg font-bold">{t('iv.title', { n: invoiceNumber(inv.id) })}</p>
          <p className={muted}>{t('iv.issued')}: {date(inv.createdAt)}</p>
          <p className={muted}>{t('fn.dueDate')}: {date(inv.dueDate)}</p>
          <p className="mt-1 font-medium" data-testid="invoice-status">{status}{inv.paidAt ? ` · ${date(inv.paidAt)}` : ''}</p>
        </div>
      </div>

      <div className={`rounded-lg border ${line} p-3`}>
        <p className={`text-xs uppercase tracking-wider ${muted}`}>{t('iv.buyer')}</p>
        <p className="font-semibold">{customer?.legalName || customer?.name || inv.customerName || '—'}</p>
        {customer && (
          <div className={`text-xs ${muted} space-y-0.5 mt-1`}>
            {customer.company && <p>{customer.company}</p>}
            {customer.tin && <p>{t('iv.tin')}: {customer.tin}</p>}
            {customer.legalAddress && <p>{customer.legalAddress}</p>}
            {customer.bankAccount && <p>{t('iv.bank')}: {customer.bankAccount}{customer.bankMfo ? ` · MFO ${customer.bankMfo}` : ''}</p>}
            {(customer.phone || customer.email) && <p>{[customer.phone, customer.email].filter(Boolean).join(' · ')}</p>}
          </div>
        )}
      </div>

      <div className="overflow-x-auto">
        <table className="w-full text-left">
          <thead className={`text-xs ${muted} border-b ${line}`}>
            <tr><th className="py-2 pr-2 font-medium">#</th><th className="py-2 pr-2 font-medium">{t('iv.item')}</th><th className="py-2 pr-2 font-medium text-right">{t('fn.qty')}</th><th className="py-2 pr-2 font-medium text-right">{t('iv.price')}</th><th className="py-2 font-medium text-right">{t('iv.sum')}</th></tr>
          </thead>
          <tbody>
            {items.map((it, i) => (
              <tr key={it.id} className={`border-b ${line}`}>
                <td className="py-2 pr-2">{i + 1}</td>
                <td className="py-2 pr-2">{it.description}</td>
                <td className="py-2 pr-2 text-right font-mono">{Number(it.quantity).toLocaleString()}</td>
                <td className="py-2 pr-2 text-right font-mono">{money(Number(it.unitPrice), inv.currency)}</td>
                <td className="py-2 text-right font-mono">{money(Number(it.lineTotal), inv.currency)}</td>
              </tr>
            ))}
            {items.length === 0 && <tr><td colSpan={5} className={`py-3 ${muted}`}>{t('iv.noItems')}</td></tr>}
          </tbody>
        </table>
      </div>

      <div className="ml-auto w-full sm:w-72 space-y-1">
        <div className="flex justify-between"><span className={muted}>{t('fn.subtotal')}</span><span className="font-mono">{money(subtotal, inv.currency)}</span></div>
        {vatMode !== 'none' && (
          <div className="flex justify-between"><span className={muted}>{t(vatMode === 'included' ? 'vat.lineIncluded' : 'vat.lineAdded', { r: Number(inv.vatRate ?? 0) })}</span><span className="font-mono">{money(vat, inv.currency)}</span></div>
        )}
        <div className={`flex justify-between font-bold border-t ${line} pt-1`}><span>{t('fn.total')}</span><span className="font-mono">{money(total, inv.currency)}</span></div>
      </div>
    </div>
  );
}
