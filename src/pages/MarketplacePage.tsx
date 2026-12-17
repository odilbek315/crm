import { useMemo, useState } from 'react';
import { Link } from 'react-router-dom';
import { Store, Search, CheckCircle, AlertTriangle, Clock, Settings2, Code2, Lock } from 'lucide-react';
import { Card, CardContent } from '../components/ui/card';
import { Input } from '../components/ui/input';
import { Badge } from '../components/ui/badge';
import { useI18n } from '../lib/i18n';
import { TIER_RANK, useBilling } from '../frontend/hooks/useBilling';
import { useCan } from '../frontend/hooks/useCan';
import { useCatalog, useConnections, type CatalogItem, type Connection } from '../frontend/hooks/useIntegrations';

const CATEGORY_ORDER = ['ai', 'leads', 'telephony', 'notifications', 'einvoice', 'erp', 'marketplace', 'developer'];

/** Ulanishlar katalogi: nima bor, nima ulangan, nima rejada. Sozlash Integratsiyalar sahifasida. */
export function MarketplacePage() {
  const { t } = useI18n();
  const can = useCan();
  const manage = can('integrations.manage');
  const catalog = useCatalog();
  const connections = useConnections(manage);
  const [search, setSearch] = useState('');

  const byProvider = useMemo(() => new Map((connections.data ?? []).map((c) => [c.provider, c])), [connections.data]);
  const groups = useMemo(() => {
    const q = search.trim().toLowerCase();
    const items = (catalog.data ?? []).filter((x) => !q || x.name.toLowerCase().includes(q) || t(`mk.desc.${x.id}`).toLowerCase().includes(q));
    return CATEGORY_ORDER.map((cat) => ({ cat, items: items.filter((x) => x.category === cat) })).filter((g) => g.items.length > 0);
  }, [catalog.data, search, t]);

  return (
    <div className="space-y-6">
      <div className="flex flex-col sm:flex-row justify-between items-start sm:items-center gap-4 border-b border-white/10 pb-4">
        <div>
          <h1 className="text-3xl font-display font-bold tracking-tight text-white glow-text flex items-center gap-3">
            <Store className="size-8 text-sky-400" /> {t('mk.title')}
          </h1>
          <p className="text-white/60 mt-1 text-sm">{t('mk.sub')}</p>
        </div>
        {manage && (
          <div className="flex gap-2">
            <Link to="/integrations" className="px-3 py-2 rounded-md text-sm border bg-sky-500/20 text-sky-300 border-sky-500/30 hover:bg-sky-500/30 flex items-center gap-2"><Settings2 className="size-4" />{t('nav.integrations')}</Link>
            <Link to="/developer" className="px-3 py-2 rounded-md text-sm border bg-white/5 text-white/80 border-white/10 hover:bg-white/10 flex items-center gap-2"><Code2 className="size-4" />{t('nav.developer')}</Link>
          </div>
        )}
      </div>

      <div className="relative w-full max-w-xl">
        <Search className="absolute left-3 top-1/2 -translate-y-1/2 size-4 text-white/40" />
        <Input aria-label={t('mk.search')} placeholder={t('mk.search')} className="pl-9 bg-black/60 border-white/10 text-white placeholder:text-white/30 h-11"
          value={search} onChange={(e) => setSearch(e.target.value)} />
      </div>

      {catalog.isLoading && <p className="text-white/50 text-sm">{t('c.loading')}</p>}
      {groups.map((g) => (
        <section key={g.cat} className="space-y-3">
          <h2 className="text-sm font-semibold uppercase tracking-wider text-white/50">{t(`mk.cat.${g.cat}`)}</h2>
          <div className="grid grid-cols-1 md:grid-cols-2 xl:grid-cols-3 gap-4">
            {g.items.map((item) => <CatalogCard key={item.id} item={item} conn={byProvider.get(item.id)} manage={manage} />)}
          </div>
        </section>
      ))}
    </div>
  );
}

function CatalogCard({ item, conn, manage }: { item: CatalogItem; conn?: Connection; manage: boolean }) {
  const { t } = useI18n();
  const { data: billing } = useBilling();
  const locked = !!billing && billing.plan.rank < (TIER_RANK[item.tier] ?? 0);
  const target = item.id === 'rest_api' || item.id === 'webhooks' ? '/developer' : `/integrations?provider=${item.id}`;
  return (
    <Card className="glass-card border-white/10 flex flex-col" data-testid={`catalog-${item.id}`}>
      <CardContent className="p-5 flex-1 flex flex-col gap-3">
        <div className="flex justify-between items-start gap-2">
          <div className="size-11 rounded-xl bg-white/5 border border-white/10 flex items-center justify-center text-lg font-bold text-white">{item.name.charAt(0)}</div>
          <StatusBadge item={item} conn={conn} />
        </div>
        <div>
          <h3 className="font-semibold text-white">{item.name}</h3>
          <p className="text-sm text-white/60 mt-1">{t(`mk.desc.${item.id}`)}</p>
        </div>
        <div className="flex items-center justify-between pt-3 border-t border-white/5 mt-auto">
          <Badge className="bg-white/5 text-white/60 border-white/10">{t(`mk.tier.${item.tier}`)}</Badge>
          {item.status === 'planned' ? (
            <span className="text-xs text-white/40 flex items-center gap-1"><Clock className="size-3" />{t('mk.soon')}</span>
          ) : locked ? (
            <Link to="/settings?tab=billing" className="text-xs text-amber-300 flex items-center gap-1" data-testid="plan-locked"><Lock className="size-3" />{t('bl.needPlan', { plan: billing?.plans.find((p) => p.rank >= (TIER_RANK[item.tier] ?? 0))?.name ?? '' })}</Link>
          ) : manage ? (
            <Link to={target} className="text-xs px-3 py-1.5 rounded-md bg-white/10 text-white hover:bg-white/20 border border-white/10">
              {item.status === 'builtin' ? t('mk.open') : conn ? t('mk.configure') : t('mk.install')}
            </Link>
          ) : (
            <span className="text-xs text-white/40">{t('mk.adminOnly')}</span>
          )}
        </div>
      </CardContent>
    </Card>
  );
}

function StatusBadge({ item, conn }: { item: CatalogItem; conn?: Connection }) {
  const { t } = useI18n();
  if (item.status === 'builtin') return <Badge className="bg-sky-500/10 text-sky-300 border-sky-500/20">{t('mk.st.builtin')}</Badge>;
  if (item.status === 'planned') return <Badge className="bg-white/5 text-white/50 border-white/10">{t('mk.st.planned')}</Badge>;
  if (!conn) return <Badge className="bg-white/5 text-white/60 border-white/10">{t('mk.st.notConnected')}</Badge>;
  if (conn.status === 'error') return <Badge className="bg-red-500/10 text-red-300 border-red-500/20"><AlertTriangle className="size-3 mr-1" />{t('mk.st.error')}</Badge>;
  if (!conn.enabled) return <Badge className="bg-white/5 text-white/60 border-white/10">{t('mk.st.disabled')}</Badge>;
  return <Badge className="bg-emerald-500/10 text-emerald-300 border-emerald-500/20"><CheckCircle className="size-3 mr-1" />{t('mk.st.connected')}</Badge>;
}

export default MarketplacePage;
