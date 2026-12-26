import React from 'react';
import { Link } from 'react-router-dom';
import { Ban, CheckCircle2, Eye, Loader2, MessageSquare, Plug, ShieldCheck, Sparkles, Trash2, XCircle, Zap } from 'lucide-react';
import { cn } from '../lib/utils';
import { useI18n } from '../lib/i18n';
import { formatDateTime } from '../lib/locale';
import { aiChat, useAiChat } from '../lib/aiChatStore';
import { tv } from '../lib/i18n-util';
import { useConfirm, useToast } from '../components/ui/dialog';
import { Section, btnGhost, btnPrimary } from './settings/ui';
import { aiReasonLink, useAiReasonText } from '../components/ai/AiChatWidget';
import {
  AI_PROVIDER_NAMES, aiErrorText, useAiAssistantStatus, useAiConversations, useAiDeleteConversation, useAiSetMode,
  type AiAssistantStatus, type AiMode, type AiTool,
} from '../frontend/hooks/useAiAssistant';

const MODES: AiMode[] = ['off', 'read', 'confirm'];

function StatusCard({ s }: { s: AiAssistantStatus }) {
  const { t } = useI18n();
  const reasonText = useAiReasonText();
  const link = aiReasonLink(s.reason);
  const rows: [string, string][] = [
    [t('aic.c.source'), s.source === 'own' ? t('aic.c.sourceOwn') : s.source === 'platform' ? t('aic.c.sourcePlatform') : '—'],
    [t('aic.c.provider'), s.provider ? AI_PROVIDER_NAMES[s.provider] ?? s.provider : '—'],
    [t('aic.c.model'), s.model ?? '—'],
    [t('aic.c.mode'), t(`aic.mode.${s.mode}`)],
  ];
  return (
    <Section title={t('aic.c.status')}>
      <div className={cn('flex items-start gap-3 rounded-lg border px-3 py-2.5', s.enabled ? 'border-emerald-500/30 bg-emerald-500/10' : 'border-amber-500/30 bg-amber-500/10')} data-testid="ai-center-status">
        {s.enabled ? <CheckCircle2 className="size-5 text-emerald-400 shrink-0" /> : <XCircle className="size-5 text-amber-400 shrink-0" />}
        <div className="min-w-0 text-sm">
          <p className={s.enabled ? 'text-emerald-200 font-medium' : 'text-amber-200 font-medium'}>{s.enabled ? t('aic.c.on') : t('aic.c.off')}</p>
          {!s.enabled && <p className="text-white/70 mt-0.5">{reasonText(s)}</p>}
          {!s.enabled && s.canConfigure && link && link !== '/ai' && (
            <Link to={link} className="mt-1 inline-block text-xs text-sky-400 hover:underline">{t('aic.reasonLink')}</Link>
          )}
        </div>
      </div>
      <dl className="grid grid-cols-1 sm:grid-cols-2 gap-x-6 gap-y-3">
        {rows.map(([k, v]) => (
          <div key={k} className="min-w-0">
            <dt className="text-[11px] uppercase tracking-wider text-white/40">{k}</dt>
            <dd className="text-sm text-white truncate" title={v}>{v}</dd>
          </div>
        ))}
      </dl>
      {s.canConfigure && (
        <Link to={s.source === 'own' && s.provider ? `/integrations?provider=${s.provider}` : '/integrations'} className={`${btnGhost} inline-flex items-center gap-2`} data-testid="ai-center-integrations">
          <Plug className="size-4" /> {t('aic.c.ownKey')}
        </Link>
      )}
    </Section>
  );
}

function ModeCard({ s }: { s: AiAssistantStatus }) {
  const { t } = useI18n();
  const toast = useToast();
  const setMode = useAiSetMode();
  const choose = (m: AiMode) => {
    if (m === s.mode || setMode.isPending) return;
    setMode.mutate(m, {
      onSuccess: () => toast.success(t('aic.mode.saved')),
      onError: (e) => toast.error(aiErrorText(e, t)),
    });
  };
  return (
    <Section title={t('aic.mode.title')} hint={s.canConfigure ? t('aic.mode.hint') : t('aic.mode.readonly')}>
      <div role="radiogroup" aria-label={t('aic.mode.title')} className="grid grid-cols-1 sm:grid-cols-3 gap-2">
        {MODES.map((m) => {
          const active = s.mode === m;
          const Icon = m === 'off' ? Ban : m === 'read' ? Eye : Zap;
          return (
            <button key={m} type="button" role="radio" aria-checked={active} disabled={!s.canConfigure || setMode.isPending}
              onClick={() => choose(m)} data-testid={`ai-mode-${m}`}
              className={cn('text-left rounded-xl border p-3 transition-colors disabled:cursor-default',
                active ? 'border-sky-500/50 bg-sky-500/10' : 'border-white/10 bg-white/5',
                s.canConfigure && !active && 'hover:bg-white/10',
                !s.canConfigure && !active && 'opacity-50')}>
              <span className="flex items-center gap-2 text-sm font-medium text-white">
                {setMode.isPending && setMode.variables === m ? <Loader2 className="size-4 animate-spin" /> : <Icon className={cn('size-4', active ? 'text-sky-300' : 'text-white/50')} />}
                {t(`aic.mode.${m}`)}
              </span>
              <span className="mt-1 block text-xs text-white/50">{t(`aic.mode.${m}.hint`)}</span>
            </button>
          );
        })}
      </div>
    </Section>
  );
}

function ToolList({ title, tools, mode }: { title: string; tools: AiTool[]; mode: AiMode }) {
  const { t } = useI18n();
  if (tools.length === 0) return null;
  return (
    <div>
      <p className="text-[11px] uppercase tracking-wider text-white/40 mb-2">{title}</p>
      <ul className="space-y-1.5">
        {tools.map((x) => {
          // Rejim o'chiq bo'lsa chat umuman ishlamaydi; yozish amallari faqat "tasdiq bilan" rejimida
          const modeBlocks = mode === 'off' || (x.write && mode !== 'confirm');
          const allowed = x.allowed && !modeBlocks;
          const label = tv(t, 'ai.tool.', x.name) === x.name ? x.title : tv(t, 'ai.tool.', x.name); // backend nomi — zaxira
          return (
            <li key={x.name} data-testid={`ai-tool-${x.name}`} data-allowed={allowed}
              className={cn('flex items-center justify-between gap-3 rounded-lg border px-3 py-2 text-sm', allowed ? 'border-white/10 bg-white/5 text-white' : 'border-white/5 text-white/35')}>
              <span className="min-w-0 flex items-center gap-2">
                {allowed ? <CheckCircle2 className="size-4 text-emerald-400 shrink-0" /> : <Ban className="size-4 shrink-0" />}
                <span className="truncate" title={label}>{label}</span>
              </span>
              {!allowed && <span className="shrink-0 text-[11px] text-white/40">{modeBlocks ? t('aic.tools.modeOff') : t('aic.tools.noPerm')}</span>}
            </li>
          );
        })}
      </ul>
    </div>
  );
}

function History() {
  const { t } = useI18n();
  const confirm = useConfirm();
  const toast = useToast();
  const { data = [], isLoading } = useAiConversations();
  const remove = useAiDeleteConversation();
  const { conversationId } = useAiChat();
  const del = async (id: string, title: string) => {
    if (!(await confirm({ message: t('aic.h.deleteConfirm', { title }), danger: true, confirmLabel: t('aic.h.delete') }))) return;
    remove.mutate(id, {
      onSuccess: () => { if (conversationId === id) aiChat.setConversation(null); toast.success(t('aic.h.deleted')); },
      onError: (e) => toast.error(aiErrorText(e, t)),
    });
  };
  return (
    <Section title={t('aic.h.title')} hint={t('aic.h.hint')}>
      {isLoading && <div className="flex justify-center py-4 text-white/40"><Loader2 className="size-5 animate-spin" /></div>}
      {!isLoading && data.length === 0 && <p className="text-sm text-white/40">{t('aic.h.empty')}</p>}
      <ul className="divide-y divide-white/5">
        {data.map((c) => (
          <li key={c.id} className="flex items-center gap-3 py-2.5" data-testid="ai-history-item">
            <MessageSquare className="size-4 text-white/40 shrink-0" aria-hidden="true" />
            <div className="flex-1 min-w-0">
              <p className="text-sm text-white truncate" title={c.title}>{c.title || t('aic.h.untitled')}</p>
              <p className="text-[11px] text-white/40">{formatDateTime(c.updatedAt)} · {t('aic.h.count', { n: c.messageCount })}</p>
            </div>
            <button type="button" onClick={() => aiChat.open(c.id)} className={`${btnPrimary} shrink-0`} data-testid="ai-history-open">{t('aic.open')}</button>
            <button type="button" onClick={() => del(c.id, c.title)} disabled={remove.isPending} aria-label={t('aic.h.delete')} title={t('aic.h.delete')}
              className="shrink-0 size-8 inline-flex items-center justify-center rounded-md text-white/40 hover:text-red-300 hover:bg-red-500/10 disabled:opacity-40" data-testid="ai-history-delete">
              <Trash2 className="size-4" />
            </button>
          </li>
        ))}
      </ul>
    </Section>
  );
}

/** AI markazi: holat, rejim, imkoniyatlar, qoidalar va suhbatlar tarixi. */
export function AiCenterPage() {
  const { t } = useI18n();
  const { data: s, isLoading, error } = useAiAssistantStatus();
  const rules = ['aic.r.crmOnly', 'aic.r.confirm', 'aic.r.perms', 'aic.r.pii', 'aic.r.private'];
  return (
    <div className="space-y-6 pb-16">
      <div className="flex flex-col sm:flex-row justify-between items-start sm:items-center gap-4 border-b border-white/10 pb-4">
        <div>
          <h1 className="text-3xl font-display font-bold tracking-tight text-white glow-text flex items-center gap-3"><Sparkles className="size-8 text-sky-400" />{t('nav.ai')}</h1>
          <p className="text-white/60 mt-1 text-sm">{t('aic.sub')}</p>
        </div>
        <button type="button" onClick={() => aiChat.open()} className={`${btnPrimary} flex items-center gap-2`} data-testid="ai-center-open-chat">
          <Sparkles className="size-4" /> {t('aic.openPanel')}
        </button>
      </div>

      {isLoading && <div className="flex justify-center py-10 text-white/40"><Loader2 className="size-6 animate-spin" /></div>}
      {error && <p role="alert" className="text-sm text-red-300">{aiErrorText(error, t)}</p>}

      {s && (
        <div className="grid grid-cols-1 xl:grid-cols-2 gap-6 items-start">
          <div className="space-y-6 min-w-0">
            <StatusCard s={s} />
            <ModeCard s={s} />
            <Section title={t('aic.r.title')}>
              <ul className="space-y-2">
                {rules.map((k) => (
                  <li key={k} className="flex items-start gap-2 text-sm text-white/75">
                    <ShieldCheck className="size-4 mt-0.5 text-sky-300 shrink-0" aria-hidden="true" /> <span>{t(k)}</span>
                  </li>
                ))}
              </ul>
            </Section>
          </div>
          <div className="space-y-6 min-w-0">
            <Section title={t('aic.tools.title')} hint={t('aic.tools.hint')}>
              <ToolList title={t('aic.tools.read')} tools={s.tools.filter((x) => !x.write)} mode={s.mode} />
              <ToolList title={t('aic.tools.write')} tools={s.tools.filter((x) => x.write)} mode={s.mode} />
            </Section>
            <History />
          </div>
        </div>
      )}
    </div>
  );
}
