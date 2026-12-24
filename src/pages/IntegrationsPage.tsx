import { useEffect, useMemo, useState } from 'react';
import { useConnectTelegram } from '../frontend/hooks/useLeadSources';
import { useConnectPbx, useExtensions, useRotatePbx, useSetExtension, useThreeCxTemplate } from '../frontend/hooks/useTelephony';
import { Link, useSearchParams } from 'react-router-dom';
import { Plug, CheckCircle, AlertTriangle, Store } from 'lucide-react';
import { useI18n } from '../lib/i18n';
import { formatDateTime } from '../lib/locale';
import { Notice, Section, btnDanger, btnGhost, btnPrimary, inputClass } from './settings/ui';
import { useCatalog, useConnections, useIntegrationActions, useIntegrationLog, type CatalogItem, type Connection } from '../frontend/hooks/useIntegrations';
import { askConfirm } from '../components/ui/dialog';

/** O'rnatilgan ulanishlar: sozlash, tekshirish, o'chirish va jurnal. Kalitlar brauzerga qaytmaydi. */
export function IntegrationsPage() {
  const { t } = useI18n();
  const [params, setParams] = useSearchParams();
  const catalog = useCatalog();
  const connections = useConnections();
  const log = useIntegrationLog();
  const selected = params.get('provider');

  const connectable = useMemo(() => (catalog.data ?? []).filter((x) => x.status === 'available'), [catalog.data]);
  const byProvider = useMemo(() => new Map((connections.data ?? []).map((c) => [c.provider, c])), [connections.data]);
  const item = connectable.find((x) => x.id === selected) ?? null;

  return (
    <div className="space-y-6">
      <div className="flex flex-col sm:flex-row justify-between items-start sm:items-center gap-4 border-b border-white/10 pb-4">
        <div>
          <h1 className="text-3xl font-display font-bold tracking-tight text-white glow-text flex items-center gap-3"><Plug className="size-8 text-sky-400" />{t('nav.integrations')}</h1>
          <p className="text-white/60 mt-1 text-sm">{t('in.sub')}</p>
        </div>
        <Link to="/marketplace" className={`${btnGhost} flex items-center gap-2`}><Store className="size-4" />{t('nav.marketplace')}</Link>
      </div>

      <div className="grid grid-cols-1 lg:grid-cols-3 gap-6">
        <Section title={t('in.list')} hint={t('in.listHint')}>
          <ul className="space-y-1">
            {connectable.map((x) => {
              const c = byProvider.get(x.id);
              return (
                <li key={x.id}>
                  <button onClick={() => setParams({ provider: x.id })}
                    className={`w-full text-left px-3 py-2 rounded-md text-sm flex items-center justify-between gap-2 ${selected === x.id ? 'bg-white/10 text-white' : 'text-white/70 hover:bg-white/5'}`}>
                    <span>{x.name}</span>
                    {c ? (c.status === 'error' ? <AlertTriangle className="size-4 text-red-400" aria-label={t('mk.st.error')} /> : <CheckCircle className={`size-4 ${c.enabled ? 'text-emerald-400' : 'text-white/30'}`} aria-label={t('mk.st.connected')} />) : null}
                  </button>
                </li>
              );
            })}
          </ul>
        </Section>

        <div className="lg:col-span-2 space-y-6">
          {item ? <ConnectionForm key={item.id} item={item} conn={byProvider.get(item.id)} /> : (
            <Section title={t('in.pick')}><p className="text-sm text-white/60">{t('in.pickHint')}</p></Section>
          )}
          <Section title={t('in.log')}>
            {(log.data ?? []).length === 0 ? <p className="text-sm text-white/50">{t('in.logEmpty')}</p> : (
              <ul className="divide-y divide-white/5 text-sm max-h-80 overflow-y-auto custom-scrollbar">
                {log.data!.map((e) => (
                  <li key={e.id} className="py-2 flex gap-3">
                    <span className="text-white/40 whitespace-nowrap text-xs pt-0.5">{formatDateTime(e.at)}</span>
                    <span className="text-white/50 text-xs pt-0.5 w-28 shrink-0">{e.source}</span>
                    <span className={e.level === 'error' ? 'text-red-300' : 'text-white/80'}>{e.message}</span>
                  </li>
                ))}
              </ul>
            )}
          </Section>
        </div>
      </div>
    </div>
  );
}

function ConnectionForm({ item, conn }: { item: CatalogItem; conn?: Connection }) {
  const { t } = useI18n();
  const { save, remove, test } = useIntegrationActions();
  const tg = useConnectTelegram();
  const [config, setConfig] = useState<Record<string, string>>(() => ({
    ...Object.fromEntries(item.fields.filter((f) => f.kind === 'bool').map((f) => [f.name, 'true'])), // yoqilgan — standart
    ...(conn?.config ?? {}),
  }));
  const [secrets, setSecrets] = useState<Record<string, string>>({});
  const [enabled, setEnabled] = useState(conn?.enabled ?? true);
  const [ok, setOk] = useState<string | null>(null);
  useEffect(() => { save.reset(); test.reset(); remove.reset(); tg.reset(); setOk(null); }, [item.id]); // eslint-disable-line react-hooks/exhaustive-deps

  const submit = (e: React.FormEvent) => {
    e.preventDefault(); setOk(null);
    const filledSecrets = Object.fromEntries(Object.entries(secrets).filter(([, v]) => v.trim() !== ''));
    const cleanConfig = Object.fromEntries(Object.entries(config).filter(([, v]) => v.trim() !== ''));
    save.mutate({ provider: item.id, enabled, config: cleanConfig, secrets: filledSecrets }, {
      onSuccess: () => { setSecrets({}); setOk(t('in.saved')); },
    });
  };

  const testResult = test.data ? (test.data.ok ? t('in.testOk') : null) : null;
  return (
    <Section title={item.name} hint={t(`mk.desc.${item.id}`)}>
      {item.category === 'ai' && <p className="text-xs text-white/60">{t('in.aiHint')}</p>}
      {conn && (
        <p className="text-xs text-white/50">
          {t('in.status')}: <span className={conn.status === 'error' ? 'text-red-300' : conn.status === 'ok' ? 'text-emerald-300' : 'text-white/70'}>{t(`in.st.${conn.status}`)}</span>
          {conn.lastCheckedAt && <> · {t('in.checkedAt')} {formatDateTime(conn.lastCheckedAt)}</>}
          {conn.lastError && <> · {conn.lastError}</>}
        </p>
      )}
      {item.id === 'telegram_bot' && <p className="text-xs text-white/60">{t('in.tgHint')}</p>}
      <Notice error={save.error ?? remove.error ?? tg.error ?? test.error ?? (test.data && !test.data.ok ? { response: { data: { title: test.data.error } } } : null)} ok={ok ?? testResult} />
      <form className="space-y-3" onSubmit={submit}>
        {item.fields.map((f) => {
          const id = `in-${item.id}-${f.name}`;
          return (
            <div key={f.name}>
              <label htmlFor={id} className="block text-xs text-white/70 mb-1 font-medium">{t(`in.f.${f.name}`)}{f.required && !(f.secret && conn?.hasSecret) ? ' *' : ''}</label>
              {f.kind === 'bool' ? (
                <input id={id} type="checkbox" checked={config[f.name] !== 'false'}
                  onChange={(e) => setConfig((s) => ({ ...s, [f.name]: e.target.checked ? 'true' : 'false' }))} />
              ) : f.secret ? (
                <input id={id} type="password" autoComplete="off" className={`${inputClass} w-full`} value={secrets[f.name] ?? ''}
                  placeholder={conn?.hasSecret ? t('in.secretKept', { hint: conn.secretHint ?? '' }) : ''}
                  required={f.required && !conn?.hasSecret} onChange={(e) => setSecrets((s) => ({ ...s, [f.name]: e.target.value }))} />
              ) : (
                <input id={id} className={`${inputClass} w-full`} value={config[f.name] ?? ''} required={f.required} maxLength={500}
                  placeholder={t(`in.ph.${item.id}.${f.name}`) === `in.ph.${item.id}.${f.name}` ? '' : t(`in.ph.${item.id}.${f.name}`)}
                  onChange={(e) => setConfig((s) => ({ ...s, [f.name]: e.target.value }))} />
              )}
            </div>
          );
        })}
        <label className="flex items-center gap-2 text-sm text-white/80">
          <input type="checkbox" checked={enabled} onChange={(e) => setEnabled(e.target.checked)} /> {t('in.enabled')}
        </label>
        <div className="flex flex-wrap gap-2 pt-1">
          <button type="submit" className={btnPrimary} disabled={save.isPending}>{save.isPending ? t('c.saving') : t('c.save')}</button>
          {conn && item.testable && <button type="button" className={btnGhost} disabled={test.isPending} onClick={() => { setOk(null); test.mutate(item.id); }}>{test.isPending ? t('in.testing') : t('in.test')}</button>}
          {conn?.enabled && item.id === 'telegram_bot' && <button type="button" className={btnGhost} disabled={tg.isPending}
            onClick={() => { setOk(null); tg.mutate(undefined, { onSuccess: (r) => setOk(t('in.tgConnected', { bot: r.username ? '@' + r.username : '' })) }); }}>{t('in.tgConnect')}</button>}
          {conn && <button type="button" className={`${btnDanger} ml-auto`} disabled={remove.isPending}
            onClick={() => { void askConfirm({ message: t('in.removeConfirm', { name: item.name }), danger: true }).then((ok) => { if (ok) remove.mutate(item.id); }); }}>{t('in.remove')}</button>}
        </div>
      </form>
      {item.id === 'pbx' && conn?.enabled && <PbxSetup />}
    </Section>
  );
}

/** ATS: webhook manzili (ATS sozlamasiga qo'yiladi) va operatorlarning ichki raqamlari. */
function PbxSetup() {
  const { t } = useI18n();
  const connect = useConnectPbx();
  const rotate = useRotatePbx();
  const ext = useExtensions();
  const setExt = useSetExtension();
  const tpl = useThreeCxTemplate();
  const [draft, setDraft] = useState<Record<string, string>>({});
  return (
    <div className="space-y-4 border-t border-white/10 pt-4">
      <div className="space-y-2 rounded-lg border border-sky-500/20 bg-sky-500/5 p-3" data-testid="pbx-3cx">
        <p className="text-sm text-white/80 font-medium">{t('tel.3cx')}</p>
        <ol className="text-xs text-white/60 list-decimal pl-4 space-y-1">
          <li>{t('tel.3cx.s1')}</li><li>{t('tel.3cx.s2')}</li><li>{t('tel.3cx.s3')}</li>
        </ol>
        <button type="button" className={btnGhost} disabled={tpl.isPending} onClick={() => tpl.mutate()}>{t('tel.3cx.download')}</button>
        <Notice error={tpl.error} />
      </div>
      <div className="space-y-2">
        <p className="text-sm text-white/80 font-medium">{t('tel.webhook')}</p>
        <p className="text-xs text-white/50">{t('tel.webhookHint')}</p>
        <button type="button" className={btnGhost} disabled={connect.isPending} onClick={() => connect.mutate()}>{t('tel.getWebhook')}</button>
        {connect.data && !rotate.data && <code data-testid="pbx-webhook" className="block text-xs break-all bg-black/60 border border-white/10 rounded p-2 text-white/80">{connect.data.webhookUrl}</code>}
        {connect.data?.token && !rotate.data && (
          <p className="text-xs text-white/60">{t('tel.token')}: <code data-testid="pbx-token" className="break-all text-white/80">{connect.data.token}</code>
            <span className="block text-white/40">{t('tel.tokenHint')}</span></p>
        )}
        <button type="button" className={btnGhost} disabled={rotate.isPending} data-testid="pbx-rotate"
          onClick={() => confirm(t('tel.rotateConfirm')) && rotate.mutate()}>{t('tel.rotate')}</button>
        <Notice error={rotate.error} />
        {rotate.data && (
          <div className="space-y-1 rounded border border-amber-500/30 bg-amber-500/5 p-2 text-xs" data-testid="pbx-rotated">
            <p className="text-amber-200">{t('tel.rotated')}</p>
            <code className="block break-all text-white/80">{rotate.data.webhookUrl}</code>
            <p className="text-white/60">{t('tel.token')}: <code className="break-all text-white/80">{rotate.data.token}</code></p>
          </div>
        )}
        <pre className="text-[11px] bg-black/60 border border-white/10 rounded p-2 text-white/60 whitespace-pre-wrap">{'{ "event": "ringing | answered | ended | missed", "callId": "…", "direction": "in | out",\n  "from": "+998…", "to": "…", "ext": "101", "duration": 95, "talk": 80, "recordingUrl": "https://…" }'}</pre>
      </div>
      <div className="space-y-2">
        <p className="text-sm text-white/80 font-medium">{t('tel.extensions')}</p>
        <p className="text-xs text-white/50">{t('tel.extensionsHint')}</p>
        <Notice error={setExt.error ?? connect.error} />
        <table className="w-full text-sm" data-testid="pbx-extensions">
          <tbody className="divide-y divide-white/5">
            {(ext.data ?? []).map((m) => (
              <tr key={m.userId}>
                <td className="py-1.5 text-white/90">{m.name}<span className="ml-2 text-xs text-white/40">{m.email}</span></td>
                <td className="py-1.5 text-right">
                  <input aria-label={t('tel.extFor', { name: m.name })} className={`${inputClass} w-24`} maxLength={20}
                    value={draft[m.userId] ?? m.ext ?? ''} onChange={(e) => setDraft((d) => ({ ...d, [m.userId]: e.target.value }))}
                    onBlur={(e) => { const v = e.target.value.trim(); if (v !== (m.ext ?? '')) setExt.mutate({ userId: m.userId, ext: v || null }); }} />
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
    </div>
  );
}

export default IntegrationsPage;
