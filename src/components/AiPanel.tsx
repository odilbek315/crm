import { useMutation, useQuery } from '@tanstack/react-query';
import { Sparkles, Flame } from 'lucide-react';
import { Card, CardContent } from './ui/card';
import { Button } from './ui/button';
import { api } from '../lib/api';
import { useI18n } from '../lib/i18n';

interface Insight { summary: string; nextSteps: string[]; risks: string[]; generatedAt: string }

/** Bitim bali (mahalliy) va AI xulosa (tashqi provayder, tugma bosilganda). */
export function AiPanel({ kind, id }: { kind: 'deals' | 'customers'; id: string }) {
  const { t } = useI18n();
  const score = useQuery<{ score: number; factors: { text: string; delta: number }[] }>({
    queryKey: ['ai-score', id], enabled: kind === 'deals',
    queryFn: async () => (await api.get(`/ai/deals/${id}/score`)).data,
  });
  const insight = useMutation<Insight>({ mutationFn: async () => (await api.post(`/ai/${kind}/${id}/insight`, {})).data });
  const err = (insight.error as any)?.response?.data?.title as string | undefined;

  return (
    <div className="space-y-4">
      {kind === 'deals' && score.data && (
        <Card className="glass-card border-white/10">
          <CardContent className="p-4">
            <div className="flex items-center gap-3 mb-3">
              <Flame className={`size-5 ${score.data.score >= 60 ? 'text-emerald-400' : score.data.score >= 30 ? 'text-amber-400' : 'text-red-400'}`} />
              <span className="text-2xl font-bold text-white">{score.data.score}%</span>
              <span className="text-sm text-white/50">{t('ai.score')}</span>
            </div>
            <ul className="space-y-1">
              {score.data.factors.map((f, i) => (
                <li key={i} className="text-sm text-white/70 flex justify-between"><span>{f.text}</span>{f.delta !== 0 && <span className={f.delta > 0 ? 'text-emerald-400' : 'text-red-400'}>{f.delta > 0 ? '+' : ''}{f.delta}</span>}</li>
              ))}
            </ul>
          </CardContent>
        </Card>
      )}
      <Card className="glass-card border-white/10">
        <CardContent className="p-4 space-y-3">
          <div className="flex items-center justify-between">
            <span className="flex items-center gap-2 text-white font-medium"><Sparkles className="size-4 text-sky-400" /> {t('ai.title')}</span>
            <Button onClick={() => insight.mutate()} disabled={insight.isPending}>{insight.isPending ? t('ai.working') : insight.data ? t('ai.refresh') : t('ai.generate')}</Button>
          </div>
          {err && <p className="text-sm text-amber-300">{err}</p>}
          {insight.data && (
            <div className="space-y-3 text-sm">
              <p className="text-white/80 whitespace-pre-wrap">{insight.data.summary}</p>
              {insight.data.nextSteps.length > 0 && (<div><p className="text-xs uppercase text-white/40 mb-1">{t('ai.next')}</p><ul className="list-disc pl-5 text-white/80 space-y-1">{insight.data.nextSteps.map((x, i) => <li key={i}>{x}</li>)}</ul></div>)}
              {insight.data.risks.length > 0 && (<div><p className="text-xs uppercase text-white/40 mb-1">{t('ai.risks')}</p><ul className="list-disc pl-5 text-red-300/80 space-y-1">{insight.data.risks.map((x, i) => <li key={i}>{x}</li>)}</ul></div>)}
              <p className="text-[11px] text-white/30">{t('ai.disclaimer')}</p>
            </div>
          )}
        </CardContent>
      </Card>
    </div>
  );
}
