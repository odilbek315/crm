import React, { useState } from 'react';
import { FormModal, toBody, type FormValues } from '../components/FormModal';
import { useCreateProduct, useDeleteProduct, useUpdateProduct, type ProductData } from '../frontend/hooks/useProducts';
import { apiErrorMessage } from '../lib/api';
import { useCan } from '../frontend/hooks/useCan';
import { PackageSearch, Plus, ArrowUpDown, Tag, AlertTriangle, Loader2, Pencil, Trash2, History, X } from 'lucide-react';
import { useStockMovements, useStockPolicy } from '../frontend/hooks/useStock';
import { formatDateTime } from '../lib/locale';
import { Card, CardContent } from '../components/ui/card';
import { Button } from '../components/ui/button';
import { Input } from '../components/ui/input';
import { Badge } from '../components/ui/badge';
import { useProducts } from '../frontend/hooks/useProducts';
import { useI18n } from '../lib/i18n';
import { useMoney } from '../lib/money';
import { convert, useCurrencies } from '../frontend/hooks/useCurrencies';
import { askConfirm, toastError, useDialog } from '../components/ui/dialog';
import { TruncatedNotice } from '../components/TruncatedNotice';

/** Mahsulot qoldig'i harakatlari (faktura, bekor qilish, qo'lda tuzatish, tashqi tizim). */
function MovementsModal({ product, onClose }: { product: ProductData; onClose: () => void }) {
  const { t } = useI18n();
  const { data = [], isLoading } = useStockMovements(product.id ?? null);
  const fmt = (n: number) => n.toLocaleString(undefined, { maximumFractionDigits: 3 });
  const ref = useDialog(onClose);
  return (
    <div ref={ref} tabIndex={-1} className="fixed inset-0 z-50 flex items-center justify-center p-4 bg-black/60 backdrop-blur-sm outline-none" role="dialog" aria-modal="true" aria-labelledby="mv-title">
      <Card className="w-full max-w-2xl max-h-[85vh] overflow-y-auto custom-scrollbar bg-surface border-white/10">
        <div className="p-5 border-b border-white/10 flex justify-between items-center">
          <h2 id="mv-title" className="text-lg font-bold text-white">{t('stk.movements')}: {product.name}</h2>
          <Button variant="ghost" size="icon" onClick={onClose} aria-label={t('sl.close')}><X className="size-4" /></Button>
        </div>
        {isLoading ? <div className="p-8 text-center"><Loader2 className="size-5 animate-spin inline" /></div> : data.length === 0 ? (
          <p className="p-8 text-center text-white/50">{t('stk.noMovements')}</p>
        ) : (
          <table className="w-full text-sm">
            <thead className="text-xs text-white/50"><tr>
              <th className="px-4 py-2 text-left">{t('stk.when')}</th><th className="px-4 py-2 text-left">{t('stk.reason')}</th>
              <th className="px-4 py-2 text-right">{t('stk.delta')}</th><th className="px-4 py-2 text-right">{t('stk.balance')}</th><th className="px-4 py-2 text-left">{t('stk.who')}</th>
            </tr></thead>
            <tbody className="divide-y divide-white/5">
              {data.map((m) => (
                <tr key={m.id}>
                  <td className="px-4 py-2 text-white/70">{formatDateTime(m.createdAt)}</td>
                  <td className="px-4 py-2 text-white">{t(`stk.r.${m.reason}`)}</td>
                  <td className={`px-4 py-2 text-right font-mono ${m.delta < 0 ? 'text-rose-300' : 'text-emerald-300'}`}>{m.delta > 0 ? '+' : ''}{fmt(m.delta)}</td>
                  <td className="px-4 py-2 text-right font-mono text-white">{fmt(m.balance)}</td>
                  <td className="px-4 py-2 text-white/60">{m.user ?? '—'}</td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
      </Card>
    </div>
  );
}

export function WarehousePage() {
  const can = useCan();
  const { money, currency } = useMoney();
  const { t: tr } = useI18n();
  const [searchQuery, setSearchQuery] = useState('');

  // Fetch products from database
  const { data: products = [], isLoading, error } = useProducts();
  const create = useCreateProduct();
  const update = useUpdateProduct();
  const remove = useDeleteProduct();
  const [editing, setEditing] = useState<ProductData | 'new' | null>(null);
  const [history, setHistory] = useState<ProductData | null>(null);
  const { data: stockPolicy } = useStockPolicy();
  const external = stockPolicy?.current.mode === 'external';

  const save = (v: FormValues) => {
    // Xizmat uchun qoldiq yuritilmaydi — yangi xizmat 0 bilan yaratiladi
    const vals = v.kind === 'service' && editing === 'new' ? { ...v, stock: '0' } : v;
    const body = toBody(vals, ['price', 'cost', 'stock'], editing !== 'new') as unknown as ProductData;
    return editing === 'new' || !editing ? create.mutateAsync(body) : update.mutateAsync({ id: editing.id!, data: body });
  };

  const filteredProducts = products.filter(p => 
    p.name.toLowerCase().includes(searchQuery.toLowerCase()) || 
    p.sku.toLowerCase().includes(searchQuery.toLowerCase())
  );

  const { data: fx } = useCurrencies();
  // Asosiy valyutaga o'girib qo'shiladi; kursi yo'q mahsulot kirmaydi (tepada ogohlantirish chiqadi)
  const goods = products.filter(p => p.kind !== 'service');
  const totalStockValue = goods.reduce((sum, p) => sum + (convert(fx, p.price * p.stock, p.currency ?? currency, currency) ?? 0), 0);
  const lowStockAlerts = goods.filter(p => p.stock <= 5 || p.status === 'Low Stock' || p.status === 'Out of Stock').length;

  return (
    <div className="space-y-6">
      <div className="flex flex-col sm:flex-row justify-between items-start sm:items-center gap-4">
        <div>
          <h1 className="text-3xl font-display font-bold tracking-tight text-white glow-text">{tr('wh.title')}</h1>
          <p className="text-white/60 mt-1 text-sm">{tr('wh.sub')}</p>
          {stockPolicy && <p className="text-xs text-white/50 mt-1" data-testid="stock-mode">{tr(`stk.banner.${stockPolicy.current.mode === 'crm' ? `crm.${stockPolicy.current.trigger}` : stockPolicy.current.mode}`)}</p>}
        </div>
        {can('products.write') && (<Button onClick={() => setEditing('new')} className="bg-sky-500/20 text-sky-300 border border-sky-500/30 hover:bg-sky-500/30 shadow-[0_0_15px_rgba(14,165,233,0.15)] cursor-pointer">
          <Plus className="size-4 mr-2" />
          {tr('wh.add')}
        </Button>)}
      </div>

      <TruncatedNotice path="/products" />
      <div className="grid grid-cols-1 md:grid-cols-3 gap-6 mb-8">
        <Card className="glass-card">
          <CardContent className="p-6">
            <div className="flex justify-between items-start">
              <div>
                <p className="text-sm font-medium text-white/50 tracking-wide">{tr('wh.stockValue')}</p>
                <p className="text-3xl font-display font-bold mt-2 text-white glow-text">{money(totalStockValue)}</p>
              </div>
              <div className="p-3 bg-sky-500/10 rounded-lg">
                <Tag className="size-5 text-sky-400" />
              </div>
            </div>
          </CardContent>
        </Card>
        
        <Card className="glass-card">
          <CardContent className="p-6">
            <div className="flex justify-between items-start">
              <div>
                <p className="text-sm font-medium text-white/50 tracking-wide">{tr('wh.lowAlerts')}</p>
                <div className="flex items-end gap-3 mt-2">
                  <p className="text-3xl font-display font-bold text-amber-400 glow-text">
                    {lowStockAlerts}
                  </p>
                  <p className="text-sm text-white/50 mb-1">{tr('wh.items')}</p>
                </div>
              </div>
              <div className="p-3 bg-amber-500/10 rounded-lg">
                <AlertTriangle className="size-5 text-amber-400" />
              </div>
            </div>
          </CardContent>
        </Card>
        
        <Card className="glass-card">
          <CardContent className="p-6">
            <div className="flex justify-between items-start">
              <div>
                <p className="text-sm font-medium text-white/50 tracking-wide">{tr('wh.skus')}</p>
                <p className="text-3xl font-display font-bold mt-2 text-white glow-text">{products.length}</p>
              </div>
              <div className="p-3 bg-indigo-500/10 rounded-lg">
                <PackageSearch className="size-5 text-indigo-400" />
              </div>
            </div>
          </CardContent>
        </Card>
      </div>

      <Card className="glass-card flex flex-col min-h-[500px] overflow-hidden border-white/10 backdrop-blur-md">
        <div className="p-4 border-b border-white/10 flex gap-4 bg-white/[0.02]">
          <div className="relative w-full max-w-sm">
            <PackageSearch className="absolute left-3 top-1/2 -translate-y-1/2 size-4 text-white/40" />
            <Input 
              placeholder={tr('wh.search')} 
              className="pl-9 bg-black/40 border-white/10 text-white placeholder:text-white/30 shadow-[inset_0_2px_4px_rgba(0,0,0,0.2)]"
              value={searchQuery}
              onChange={(e) => setSearchQuery(e.target.value)}
            />
          </div>
        </div>
        
        <div className="overflow-x-auto">
          {isLoading ? (
            <div className="flex h-60 items-center justify-center">
              <Loader2 className="size-8 animate-spin text-white/50" />
            </div>
          ) : error ? (
            <div className="p-12 text-center text-red-400">{tr('wh.loadErr')}</div>
          ) : (
            <table className="w-full text-sm text-left whitespace-nowrap">
              <thead className="text-xs text-muted-foreground uppercase border-b border-white/10">
                <tr>
                  <th className="px-6 py-4 font-medium">{tr('wh.product')}</th>
                  <th className="px-6 py-4 font-medium">{tr('wh.category')}</th>
                  <th className="px-6 py-4 font-medium text-right">{tr('wh.stock')}</th>
                  <th className="px-6 py-4 font-medium">{tr('c.status')}</th>
                  <th className="px-6 py-4 font-medium text-right">{tr('wh.unitPrice')}</th>
                  <th className="px-6 py-4 font-medium text-right">{tr('c.actions')}</th>
                </tr>
              </thead>
              <tbody className="divide-y divide-white/5">
                {filteredProducts.map((product) => (
                  <tr key={product.id} className="hover:bg-white/[0.03] transition-colors">
                    <td className="px-6 py-4">
                      <div className="font-medium text-foreground">{product.name}</div>
                      <div className="text-xs font-mono text-muted-foreground mt-0.5">{product.sku}</div>
                    </td>
                    <td className="px-6 py-4 text-muted-foreground">{product.category}</td>
                    {product.kind === 'service' ? (<>
                      <td className="px-6 py-4 text-right font-mono text-white/30">—</td>
                      <td className="px-6 py-4"><Badge variant="secondary" data-testid="kind-service" className="shadow-none">{tr('wh.kind.service')}</Badge></td>
                    </>) : (<>
                      <td className="px-6 py-4 text-right font-mono">
                        <span className={
                          product.stock === 0 ? 'text-rose-400' : 
                          product.stock < 10 ? 'text-amber-400' : 'text-foreground'
                        }>
                          {product.stock.toLocaleString()}
                        </span>
                      </td>
                      <td className="px-6 py-4">
                        <Badge variant={
                          product.stock > 10 ? 'success' : 
                          product.stock > 0 ? 'warning' : 'destructive'
                        } className="bg-opacity-10 shadow-none border border-transparent">
                          {product.stock > 10 ? tr('wh.in') : product.stock > 0 ? tr('wh.low') : tr('wh.out')}
                        </Badge>
                      </td>
                    </>)}
                    <td className="px-6 py-4 text-right font-mono text-muted-foreground">
                      {money(product.price, product.currency)}
                    </td>
                    <td className="px-6 py-4 text-right">
                      {product.kind !== 'service' && <Button variant="ghost" size="icon" aria-label={`${tr('stk.movements')}: ${product.name}`} onClick={() => setHistory(product)}><History className="size-4 text-white/60" /></Button>}
                      {can('products.write') && <Button variant="ghost" size="icon" aria-label={tr('c.edit')} onClick={() => setEditing(product)}><Pencil className="size-4 text-white/60" /></Button>}
                      {can('products.delete') && <Button variant="ghost" size="icon" aria-label={tr('c.delete')}
                        onClick={() => void askConfirm({ message: tr('c.deleteConfirm', { name: product.name }), danger: true }).then((ok) => ok && remove.mutate(product.id!, { onError: (e) => toastError(apiErrorMessage(e)) }))}><Trash2 className="size-4 text-white/60" /></Button>}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          )}
          {!isLoading && filteredProducts.length === 0 && (
            <div className="p-12 text-center text-white/50">
              {tr('wh.none')}
            </div>
          )}
        </div>
      </Card>

      {history && <MovementsModal product={history} onClose={() => setHistory(null)} />}
      {editing && (
        <FormModal
          title={editing === 'new' ? tr('wh.add') : tr('wh.edit')}
          initial={editing === 'new' ? { currency, price: '0', cost: '0', stock: '0', kind: 'goods' } : {
            kind: editing.kind ?? 'goods', name: editing.name, sku: editing.sku, category: editing.category, brand: editing.brand ?? '',
            price: String(editing.price), cost: String(editing.cost ?? 0), currency: editing.currency ?? currency, stock: String(editing.stock),
            mxikCode: editing.mxikCode ?? '', packageCode: editing.packageCode ?? '', unitName: editing.unitName ?? '',
          }}
          fields={[
            { name: 'kind', label: tr('wh.kind'), type: 'select', options: [{ value: 'goods', label: tr('wh.kind.goods') }, { value: 'service', label: tr('wh.kind.service') }] },
            { name: 'name', label: tr('wh.name'), required: true },
            { name: 'sku', label: 'SKU', required: true, maxLength: 100 },
            { name: 'category', label: tr('wh.category'), required: true, maxLength: 100 },
            { name: 'brand', label: tr('wh.brand'), maxLength: 100 },
            { name: 'price', label: tr('wh.unitPrice'), type: 'number', min: 0, required: true },
            { name: 'cost', label: tr('wh.cost'), type: 'number', min: 0 },
            { name: 'currency', label: tr('org.currency'), type: 'currency' },
            { name: 'stock', label: tr('wh.stock'), type: 'number', min: 0, required: true, disabled: external, hint: external ? tr('stk.externalHint') : undefined, showIf: (v) => v.kind !== 'service' },
            { name: 'mxikCode', label: tr('ef.mxik'), maxLength: 17, hint: tr('ef.mxikHint') },
            { name: 'packageCode', label: tr('ef.package'), maxLength: 20 },
            { name: 'unitName', label: tr('ef.unit'), maxLength: 50 },
          ]}
          onSubmit={save}
          onClose={() => setEditing(null)}
        />
      )}
    </div>
  );
}

export default WarehousePage;
