import React, { useState } from 'react';
import { DateInput } from './DateInput';
import { X, Download, CheckCircle2, AlertTriangle, XCircle } from 'lucide-react';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { Card } from './ui/card';
import { Button } from './ui/button';
import { api } from '../lib/api';
import { useI18n } from '../lib/i18n';
import { Notice, btnGhost, btnPrimary, btnDanger, inputClass } from '../pages/settings/ui';
import { useDialog } from './ui/dialog';

interface Issue { code: string; message: string }
interface EDoc { provider: string; status: 'draft' | 'sent' | 'signed' | 'rejected' | 'cancelled'; docNumber: string; docDate: string; contractNumber: string | null; contractDate: string | null; externalId: string | null; note: string | null }
interface Line { ordNo: number; name: string; catalogCode: string | null; packageCode: string | null; count: number; price: number; deliverySum: number; vatRate: number | null; vatSum: number; deliverySumWithVat: number }
interface EState {
  document: EDoc | null;
  check: { ready: boolean; errors: Issue[]; warnings: Issue[] };
  preview: { facturaDoc: { number: string }; products: Line[]; totals: { deliverySum: number; vatSum: number; deliverySumWithVat: number } } | null;
}
const NEXT: Record<EDoc['status'], EDoc['status'][]> = { draft: ['sent', 'cancelled'], sent: ['signed', 'rejected', 'cancelled'], rejected: ['cancelled'], signed: ['cancelled'], cancelled: [] };
const fmt = (n: number) => n.toLocaleString(undefined, { minimumFractionDigits: 2, maximumFractionDigits: 2 });

/** Faktura → e-faktura: tekshiruv ro'yxati, ko'rinish, qoralama yaratish, holat (provayder ulanmaguncha qo'lda), JSON eksport. */
export function EInvoiceModal({ invoiceId, canWrite, onClose }: { invoiceId: string; canWrite: boolean; onClose: () => void }) {
  const { t } = useI18n();
  const dialogRef = useDialog(onClose);
  const qc = useQueryClient();
  const key = ['einvoice', invoiceId];
  const { data, isLoading, error: loadError } = useQuery<EState>({ queryKey: key, queryFn: async () => (await api.get(`/einvoice/invoices/${invoiceId}`)).data });
  const [form, setForm] = useState({ docNumber: '', contractNumber: '', contractDate: '' });
  const [extId, setExtId] = useState('');
  const [error, setError] = useState<unknown>(null);
  const [busy, setBusy] = useState(false);
  const doc = data?.document;
  const editable = !doc || doc.status === 'draft' || doc.status === 'cancelled';

  const act = async (fn: () => Promise<unknown>) => {
    setBusy(true); setError(null);
    try { await fn(); await qc.invalidateQueries({ queryKey: key }); } catch (e) { setError(e); } finally { setBusy(false); }
  };
  const create = () => act(() => api.post(`/einvoice/invoices/${invoiceId}`, {
    docNumber: form.docNumber || null, contractNumber: form.contractNumber || null, contractDate: form.contractDate || null,
  }));
  const setStatus = (status: EDoc['status']) => act(() => api.patch(`/einvoice/invoices/${invoiceId}/status`, { status, externalId: extId || null }));
  const download = () => act(async () => {
    const r = await api.get(`/einvoice/invoices/${invoiceId}/export`, { responseType: 'blob' });
    const url = URL.createObjectURL(r.data as Blob);
    const a = document.createElement('a'); a.href = url; a.download = `e-faktura-${doc?.docNumber ?? 'doc'}.json`; a.click();
    URL.revokeObjectURL(url);
  });

  return (
    <div ref={dialogRef} tabIndex={-1} className="fixed inset-0 z-50 flex items-center justify-center p-4 bg-black/60 backdrop-blur-sm outline-none" role="dialog" aria-modal="true" aria-label={t('ef.title')}>
      <Card className="w-full max-w-3xl max-h-[90vh] overflow-y-auto custom-scrollbar bg-surface border-white/10 shadow-2xl">
        <div className="p-5 border-b border-white/10 flex justify-between items-center">
          <h2 className="text-lg font-bold text-white">{t('ef.title')}</h2>
          <Button type="button" variant="ghost" size="icon" onClick={onClose} aria-label={t('sl.close')} className="size-8 text-white/50 hover:text-white rounded-full"><X className="size-4" /></Button>
        </div>
        <div className="p-5 space-y-4">
          <p className="text-xs text-white/50">{t('ef.hint')}</p>
          {isLoading && <p className="text-sm text-white/50">{t('c.loading')}</p>}
          <Notice error={loadError ?? error} />
          {data && (
            <>
              {doc && (
                <div className="rounded-lg border border-white/10 p-3 flex flex-wrap items-center gap-3" data-testid="ef-status">
                  <span className="text-sm text-white">№ {doc.docNumber} · {new Date(doc.docDate).toLocaleDateString()}</span>
                  <span className={`text-xs px-2 py-0.5 rounded border ${doc.status === 'signed' ? 'border-emerald-500/30 text-emerald-300' : doc.status === 'rejected' || doc.status === 'cancelled' ? 'border-rose-500/30 text-rose-300' : 'border-amber-500/30 text-amber-300'}`}>{t(`ef.s.${doc.status}`)}</span>
                  {doc.externalId && <span className="text-xs text-white/50">ID: {doc.externalId}</span>}
                  <button type="button" className={`${btnGhost} ml-auto`} disabled={busy} onClick={download}><Download className="size-3.5 inline mr-1" />{t('ef.export')}</button>
                </div>
              )}

              <ul className="space-y-1 text-sm" data-testid="ef-check">
                {data.check.ready && <li className="text-emerald-300 flex items-center gap-2"><CheckCircle2 className="size-4" />{t('ef.ready')}</li>}
                {data.check.errors.map((e) => <li key={e.code + e.message} className="text-rose-300 flex items-start gap-2"><XCircle className="size-4 mt-0.5 shrink-0" />{e.message}</li>)}
                {data.check.warnings.map((e) => <li key={e.code + e.message} className="text-amber-300/80 flex items-start gap-2"><AlertTriangle className="size-4 mt-0.5 shrink-0" />{e.message}</li>)}
              </ul>

              {data.preview && (
                <div className="overflow-x-auto">
                  <table className="w-full text-xs text-white/70" data-testid="ef-lines">
                    <thead><tr className="text-white/50 text-left">
                      <th className="py-1 pr-2">#</th><th className="pr-2">{t('ef.name')}</th><th className="pr-2">{t('ef.mxik')}</th><th className="pr-2 text-right">{t('ef.qty')}</th>
                      <th className="pr-2 text-right">{t('ef.sum')}</th><th className="pr-2 text-right">{t('ef.vat')}</th><th className="text-right">{t('ef.total')}</th>
                    </tr></thead>
                    <tbody>
                      {data.preview.products.map((l) => (
                        <tr key={l.ordNo} className="border-t border-white/5">
                          <td className="py-1 pr-2">{l.ordNo}</td><td className="pr-2">{l.name}</td><td className="pr-2 font-mono">{l.catalogCode ?? '—'}</td>
                          <td className="pr-2 text-right">{l.count}</td><td className="pr-2 text-right">{fmt(l.deliverySum)}</td>
                          <td className="pr-2 text-right">{l.vatRate == null ? t('ef.noVat') : `${l.vatRate}% · ${fmt(l.vatSum)}`}</td><td className="text-right">{fmt(l.deliverySumWithVat)}</td>
                        </tr>
                      ))}
                      <tr className="border-t border-white/10 text-white">
                        <td colSpan={4} className="py-1 pr-2">{t('ef.totals')} (UZS)</td><td className="pr-2 text-right">{fmt(data.preview.totals.deliverySum)}</td>
                        <td className="pr-2 text-right">{fmt(data.preview.totals.vatSum)}</td><td className="text-right" data-testid="ef-total">{fmt(data.preview.totals.deliverySumWithVat)}</td>
                      </tr>
                    </tbody>
                  </table>
                </div>
              )}

              {canWrite && editable && (
                <form onSubmit={(e) => { e.preventDefault(); create(); }} className="grid sm:grid-cols-3 gap-2 border-t border-white/10 pt-4">
                  <label className="text-xs text-white/60 space-y-1"><span>{t('ef.docNumber')}</span>
                    <input className={`${inputClass} w-full`} maxLength={50} placeholder={data.preview?.facturaDoc.number} value={form.docNumber} onChange={(e) => setForm({ ...form, docNumber: e.target.value })} /></label>
                  <label className="text-xs text-white/60 space-y-1"><span>{t('ef.contractNumber')}</span>
                    <input className={`${inputClass} w-full`} maxLength={50} value={form.contractNumber} onChange={(e) => setForm({ ...form, contractNumber: e.target.value })} /></label>
                  <label className="text-xs text-white/60 space-y-1"><span>{t('ef.contractDate')}</span>
                    <DateInput className={`${inputClass} w-full`} value={form.contractDate} onChange={(v) => setForm({ ...form, contractDate: v })} /></label>
                  <div className="sm:col-span-3 flex justify-end">
                    <button type="submit" className={btnPrimary} disabled={busy || !data.check.ready}>{doc?.status === 'draft' ? t('ef.regenerate') : t('ef.create')}</button>
                  </div>
                </form>
              )}

              {canWrite && doc && NEXT[doc.status].length > 0 && (
                <div className="flex flex-wrap items-center gap-2 border-t border-white/10 pt-4" data-testid="ef-actions">
                  {doc.status === 'draft' && <input className={inputClass} maxLength={100} placeholder={t('ef.externalId')} aria-label={t('ef.externalId')} value={extId} onChange={(e) => setExtId(e.target.value)} />}
                  {NEXT[doc.status].map((s) => (
                    <button key={s} type="button" disabled={busy} className={s === 'cancelled' || s === 'rejected' ? btnDanger : btnPrimary} onClick={() => setStatus(s)}>{t(`ef.to.${s}`)}</button>
                  ))}
                </div>
              )}
            </>
          )}
        </div>
      </Card>
    </div>
  );
}
