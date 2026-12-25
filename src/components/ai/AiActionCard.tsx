import React, { useState } from 'react';
import { useNavigate } from 'react-router-dom';
import { Check, ExternalLink, Loader2, X, Zap } from 'lucide-react';
import { cn } from '../../lib/utils';
import { useI18n } from '../../lib/i18n';
import { isInternalPath } from '../../lib/aiMarkdown';
import { aiErrorText, useAiActionDecision, type AiAction } from '../../frontend/hooks/useAiAssistant';

const BADGE: Record<AiAction['status'], string> = {
  pending: 'bg-amber-500/10 text-amber-300 border-amber-500/30',
  running: 'bg-sky-500/10 text-sky-300 border-sky-500/30',
  done: 'bg-emerald-500/10 text-emerald-300 border-emerald-500/30',
  failed: 'bg-red-500/10 text-red-300 border-red-500/30',
  canceled: 'bg-white/5 text-white/50 border-white/10',
  expired: 'bg-white/5 text-white/50 border-white/10',
};

/** AI taklif qilgan amal: foydalanuvchi tasdiqlamaguncha hech narsa o'zgarmaydi. */
export function AiActionCard({ action, conversationId, onNavigate }: { action: AiAction; conversationId: string | null; onNavigate?: () => void }) {
  const { t } = useI18n();
  const navigate = useNavigate();
  const decide = useAiActionDecision(conversationId);
  const [error, setError] = useState<string | null>(null);
  const busy = decide.isPending || action.status === 'running';

  const run = (decision: 'confirm' | 'cancel') => {
    setError(null);
    decide.mutate({ id: action.id, decision }, { onError: (e) => setError(aiErrorText(e, t)) });
  };

  return (
    <div data-testid="ai-action" data-status={action.status}
      className={cn('rounded-xl border p-3 text-sm', action.status === 'pending' ? 'border-amber-500/30 bg-amber-500/5' : 'border-white/10 bg-white/5')}>
      <div className="flex items-start gap-2">
        <Zap className="size-4 mt-0.5 shrink-0 text-amber-300" aria-hidden="true" />
        <p className="flex-1 min-w-0 text-white/90 whitespace-pre-wrap break-words">{action.summary}</p>
        {action.status !== 'pending' && (
          <span className={cn('shrink-0 rounded-full border px-2 py-0.5 text-[10px] font-semibold uppercase tracking-wide', BADGE[action.status])}>
            {t(`aic.st.${action.status}`)}
          </span>
        )}
      </div>
      {action.result && (action.status === 'done' || action.status === 'failed') && (
        <p className={cn('mt-2 text-xs whitespace-pre-wrap break-words', action.status === 'done' ? 'text-emerald-200/80' : 'text-red-200/80')}>{action.result}</p>
      )}
      {error && <p role="alert" className="mt-2 text-xs text-amber-300">{error}</p>}
      {action.status === 'pending' && (
        <div className="mt-3 flex flex-wrap gap-2">
          <button type="button" onClick={() => run('confirm')} disabled={busy} data-testid="ai-action-confirm"
            className="inline-flex items-center gap-1.5 h-8 px-3 rounded-lg bg-emerald-600 hover:bg-emerald-500 text-white text-xs font-semibold disabled:opacity-50">
            {decide.isPending && decide.variables?.decision === 'confirm' ? <Loader2 className="size-3.5 animate-spin" /> : <Check className="size-3.5" />}
            {t('aic.confirm')}
          </button>
          <button type="button" onClick={() => run('cancel')} disabled={busy} data-testid="ai-action-cancel"
            className="inline-flex items-center gap-1.5 h-8 px-3 rounded-lg border border-white/10 text-white/70 hover:bg-white/10 hover:text-white text-xs disabled:opacity-50">
            <X className="size-3.5" /> {t('aic.cancel')}
          </button>
        </div>
      )}
      {action.status === 'running' && (
        <p className="mt-2 flex items-center gap-1.5 text-xs text-sky-300"><Loader2 className="size-3.5 animate-spin" /> {t('aic.running')}</p>
      )}
      {action.status === 'done' && action.link && isInternalPath(action.link) && (
        <button type="button" onClick={() => { onNavigate?.(); navigate(action.link!); }} data-testid="ai-action-open"
          className="mt-2 inline-flex items-center gap-1.5 h-7 px-2.5 rounded-lg border border-emerald-500/30 text-emerald-200 hover:bg-emerald-500/10 text-xs">
          <ExternalLink className="size-3.5" /> {t('aic.open')}
        </button>
      )}
    </div>
  );
}
