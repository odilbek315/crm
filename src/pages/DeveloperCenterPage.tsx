import { useState } from 'react';
import { Link } from 'react-router-dom';
import { useFeature } from '../frontend/hooks/useBilling';
import { Code2, Copy, Key, Webhook } from 'lucide-react';
import { useI18n } from '../lib/i18n';
import { formatDateTime } from '../lib/locale';
import { Notice, Section, btnDanger, btnGhost, btnPrimary, inputClass, selectClass } from './settings/ui';
import { useApiKeyActions, useApiKeys, useApiScopes, useDeliveries, useWebhookActions, useWebhookEvents, useWebhooks, type WebhookView } from '../frontend/hooks/useIntegrations';
import { askConfirm } from '../components/ui/dialog';

/** Tashqi dasturlar uchun: API kalitlari, webhooklar va qisqa qo'llanma. */
export function DeveloperCenterPage() {
  const { t } = useI18n();
  const has = useFeature();
  return (
    <div className="space-y-6">
      <div className="border-b border-white/10 pb-4">
        <h1 className="text-3xl font-display font-bold tracking-tight text-white glow-text flex items-center gap-3"><Code2 className="size-8 text-emerald-400" />{t('nav.developer')}</h1>
        <p className="text-white/60 mt-1 text-sm">{t('dv.sub')}</p>
      </div>
      {!has('api') && (
        <p role="status" data-testid="plan-locked" className="rounded-lg border border-amber-500/30 bg-amber-500/10 px-4 py-2 text-sm text-amber-200">
          {t('bl.apiLocked')} <Link to="/settings?tab=billing" className="underline">{t('bl.open')}</Link>
        </p>
      )}
      <ApiKeys />
      <Webhooks />
      <Docs />
    </div>
  );
}

/** Bir marta ko'rsatiladigan sir (kalit yoki imzo kaliti). */
function OneTimeSecret({ label, value, onClose }: { label: string; value: string; onClose: () => void }) {
  const { t } = useI18n();
  const [copied, setCopied] = useState(false);
  return (
    <div role="status" className="rounded-md border border-amber-500/30 bg-amber-500/10 p-3 space-y-2">
      <p className="text-sm text-amber-200">{label}</p>
      <div className="flex gap-2 items-center">
        <code data-testid="one-time-secret" className="flex-1 break-all text-xs bg-black/50 rounded px-2 py-1.5 text-white">{value}</code>
        <button type="button" className={btnGhost} onClick={() => { void navigator.clipboard?.writeText(value); setCopied(true); }} aria-label={t('dv.copy')}><Copy className="size-4" /></button>
      </div>
      <div className="flex justify-between items-center">
        <span className="text-xs text-white/50">{copied ? t('dv.copied') : ''}</span>
        <button type="button" className={btnGhost} onClick={onClose}>{t('dv.savedIt')}</button>
      </div>
    </div>
  );
}

function ApiKeys() {
  const { t } = useI18n();
  const keys = useApiKeys();
  const scopes = useApiScopes();
  const { create, revoke } = useApiKeyActions();
  const [name, setName] = useState('');
  const [picked, setPicked] = useState<string[]>([]);
  const [days, setDays] = useState('');
  const [shown, setShown] = useState<string | null>(null);

  const toggle = (s: string) => setPicked((p) => (p.includes(s) ? p.filter((x) => x !== s) : [...p, s]));
  const submit = (e: React.FormEvent) => {
    e.preventDefault();
    create.mutate({ name, scopes: picked, expiresInDays: days ? Number(days) : undefined }, {
      onSuccess: (r) => { setShown(r.key); setName(''); setPicked([]); setDays(''); },
    });
  };

  return (
    <Section title={t('dv.keys')} hint={t('dv.keysHint')}>
      <Notice error={create.error ?? revoke.error} />
      {shown && <OneTimeSecret label={t('dv.keyOnce')} value={shown} onClose={() => setShown(null)} />}
      <form onSubmit={submit} className="space-y-3">
        <div className="flex flex-wrap gap-2">
          <input className={inputClass} aria-label={t('dv.keyName')} placeholder={t('dv.keyName')} required maxLength={100} value={name} onChange={(e) => setName(e.target.value)} />
          <select className={selectClass} aria-label={t('dv.expires')} value={days} onChange={(e) => setDays(e.target.value)}>
            <option value="">{t('dv.noExpiry')}</option>
            <option value="30">{t('dv.days', { n: 30 })}</option>
            <option value="90">{t('dv.days', { n: 90 })}</option>
            <option value="365">{t('dv.days', { n: 365 })}</option>
          </select>
        </div>
        <fieldset>
          <legend className="text-xs text-white/60 mb-1">{t('dv.scopes')}</legend>
          <div className="flex flex-wrap gap-x-4 gap-y-1">
            {(scopes.data ?? []).map((s) => (
              <label key={s} className="flex items-center gap-1.5 text-sm text-white/80">
                <input type="checkbox" checked={picked.includes(s)} onChange={() => toggle(s)} /> <code className="text-xs">{s}</code>
              </label>
            ))}
          </div>
        </fieldset>
        <button type="submit" className={btnPrimary} disabled={!name.trim() || picked.length === 0 || create.isPending}><Key className="size-4 inline mr-1" />{t('dv.createKey')}</button>
      </form>

      <div className="overflow-x-auto">
        <table className="w-full text-sm">
          <thead className="text-left text-white/50 text-xs uppercase"><tr><th className="py-2">{t('dv.keyName')}</th><th>{t('dv.scopes')}</th><th>{t('dv.lastUsed')}</th><th>{t('dv.expires')}</th><th /></tr></thead>
          <tbody className="divide-y divide-white/5">
            {(keys.data ?? []).map((k) => (
              <tr key={k.id} className={k.revokedAt ? 'opacity-50' : ''}>
                <td className="py-2"><p className="text-white">{k.name}</p><p className="text-xs text-white/40 font-mono">{k.prefix}</p></td>
                <td className="text-xs text-white/70 max-w-xs">{k.scopes.join(', ')}</td>
                <td className="text-xs text-white/60">{formatDateTime(k.lastUsedAt)}</td>
                <td className="text-xs text-white/60">{k.revokedAt ? t('dv.revoked') : formatDateTime(k.expiresAt)}</td>
                <td className="text-right">{!k.revokedAt && (
                  <button className={btnDanger} disabled={revoke.isPending} onClick={() => { void askConfirm({ message: t('dv.revokeConfirm', { name: k.name }), danger: true }).then((ok) => { if (ok) revoke.mutate(k.id); }); }}>{t('dv.revoke')}</button>
                )}</td>
              </tr>
            ))}
          </tbody>
        </table>
        {(keys.data ?? []).length === 0 && <p className="text-sm text-white/50 py-2">{t('dv.noKeys')}</p>}
      </div>
    </Section>
  );
}

function Webhooks() {
  const { t } = useI18n();
  const hooks = useWebhooks();
  const events = useWebhookEvents();
  const { create, patch, remove, ping } = useWebhookActions();
  const [url, setUrl] = useState('');
  const [picked, setPicked] = useState<string[]>([]);
  const [secret, setSecret] = useState<string | null>(null);
  const [open, setOpen] = useState<string | null>(null);

  const submit = (e: React.FormEvent) => {
    e.preventDefault();
    create.mutate({ url, events: picked }, { onSuccess: (r) => { setSecret(r.secret); setUrl(''); setPicked([]); } });
  };

  return (
    <Section title={t('dv.hooks')} hint={t('dv.hooksHint')}>
      <Notice error={create.error ?? patch.error ?? remove.error ?? ping.error} />
      {secret && <OneTimeSecret label={t('dv.secretOnce')} value={secret} onClose={() => setSecret(null)} />}
      <form onSubmit={submit} className="space-y-3">
        <input className={`${inputClass} w-full`} type="url" required aria-label={t('dv.url')} placeholder="https://example.uz/crm-webhook" value={url} onChange={(e) => setUrl(e.target.value)} />
        <fieldset>
          <legend className="text-xs text-white/60 mb-1">{t('dv.events')}</legend>
          <div className="grid grid-cols-2 md:grid-cols-4 gap-x-4 gap-y-1">
            {(events.data ?? []).map((ev) => (
              <label key={ev} className="flex items-center gap-1.5 text-sm text-white/80">
                <input type="checkbox" checked={picked.includes(ev)} onChange={() => setPicked((p) => (p.includes(ev) ? p.filter((x) => x !== ev) : [...p, ev]))} /> <code className="text-xs">{ev}</code>
              </label>
            ))}
          </div>
        </fieldset>
        <button type="submit" className={btnPrimary} disabled={!url || picked.length === 0 || create.isPending}><Webhook className="size-4 inline mr-1" />{t('dv.addHook')}</button>
      </form>

      <ul className="divide-y divide-white/5">
        {(hooks.data ?? []).map((h) => (
          <li key={h.id} className="py-3 space-y-2">
            <div className="flex flex-wrap items-center gap-2 justify-between">
              <div className="min-w-0">
                <p className="text-sm text-white break-all">{h.url}</p>
                <p className="text-xs text-white/50">{h.events.join(', ')}</p>
                <p className="text-xs text-white/40">{t('dv.lastDelivery')}: {h.lastStatus ?? '—'} · {formatDateTime(h.lastDeliveryAt)}{h.failureCount > 0 && <span className="text-red-300"> · {t('dv.failures', { n: h.failureCount })}</span>}</p>
              </div>
              <div className="flex gap-2">
                <label className="flex items-center gap-1 text-xs text-white/70"><input type="checkbox" checked={h.enabled} onChange={(e) => patch.mutate({ id: h.id, enabled: e.target.checked })} />{t('in.enabled')}</label>
                <button className={btnGhost} onClick={() => ping.mutate(h.id)}>{t('dv.ping')}</button>
                <button className={btnGhost} onClick={() => setOpen(open === h.id ? null : h.id)}>{t('dv.deliveries')}</button>
                <button className={btnDanger} onClick={() => { void askConfirm({ message: t('dv.deleteHookConfirm'), danger: true }).then((ok) => { if (ok) remove.mutate(h.id); }); }}>{t('c.delete')}</button>
              </div>
            </div>
            {open === h.id && <Deliveries hook={h} />}
          </li>
        ))}
      </ul>
      {(hooks.data ?? []).length === 0 && <p className="text-sm text-white/50">{t('dv.noHooks')}</p>}
    </Section>
  );
}

function Deliveries({ hook }: { hook: WebhookView }) {
  const { t } = useI18n();
  const d = useDeliveries(hook.id);
  if ((d.data ?? []).length === 0) return <p className="text-xs text-white/50">{t('dv.noDeliveries')}</p>;
  return (
    <table className="w-full text-xs">
      <thead className="text-left text-white/40"><tr><th>{t('dv.event')}</th><th>{t('in.status')}</th><th>HTTP</th><th>{t('dv.attempts')}</th><th>{t('dv.time')}</th></tr></thead>
      <tbody>
        {d.data!.map((x) => (
          <tr key={x.id} className="text-white/70">
            <td className="py-1 font-mono">{x.event}</td>
            <td className={x.status === 'failed' ? 'text-red-300' : x.status === 'delivered' ? 'text-emerald-300' : 'text-amber-300'}>{t(`dv.st.${x.status}`)}{x.lastError ? ` — ${x.lastError}` : ''}</td>
            <td>{x.lastStatus ?? '—'}</td>
            <td>{x.attempts}</td>
            <td>{formatDateTime(x.deliveredAt ?? x.createdAt)}</td>
          </tr>
        ))}
      </tbody>
    </table>
  );
}

function Docs() {
  const { t } = useI18n();
  const base = `${window.location.origin}/api/v1`;
  return (
    <Section title={t('dv.docs')}>
      <div className="space-y-3 text-sm text-white/70">
        <p>{t('dv.docAuth')}</p>
        <pre className="bg-black/60 rounded p-3 text-xs text-white/80 overflow-x-auto">{`curl -H "Authorization: Bearer crm_xxxxxxxxxxxx_..." \\
     ${base}/customers?limit=50

curl -X POST -H "Authorization: Bearer crm_..." -H "Content-Type: application/json" \\
     -d '{"name":"Ali Valiyev","email":"ali@example.uz","source":"sayt"}' \\
     ${base}/leads`}</pre>
        <p>{t('dv.docScope')}</p>
        <p>{t('dv.docSig')}</p>
        <pre className="bg-black/60 rounded p-3 text-xs text-white/80 overflow-x-auto">{`// X-CRM-Signature: t=1734400000,v1=<hex>
const [t, v1] = header.split(',').map(p => p.split('=')[1]);
const expected = crypto.createHmac('sha256', secret).update(\`\${t}.\${rawBody}\`).digest('hex');
const valid = crypto.timingSafeEqual(Buffer.from(expected), Buffer.from(v1))
           && Math.abs(Date.now() / 1000 - Number(t)) < 300;`}</pre>
        <p>{t('dv.docRetry')}</p>
        <p>{t('dv.docOpenApi')} <code className="text-xs">/openapi/v1.json</code></p>
      </div>
    </Section>
  );
}

export default DeveloperCenterPage;
