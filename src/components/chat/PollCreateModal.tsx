import { useId, useState } from 'react';
import { Plus, Trash2 } from 'lucide-react';
import { api, apiErrorMessage } from '../../lib/api';
import { useI18n } from '../../lib/i18n';
import { cn } from '../../lib/utils';
import { Modal } from '../ui/dialog';
import type { ChatMessage } from '../../frontend/hooks/useChat';
import { normalizeMessage } from '../../frontend/hooks/chatCache';

export const POLL_LIMITS = { question: 300, option: 100, explanation: 500, minOptions: 2, maxOptions: 10 } as const;
type Closing = 'none' | '1h' | '1d' | '1w' | 'custom';
const HOUR = 3_600_000;
const PRESET: Record<Exclude<Closing, 'none' | 'custom'>, number> = { '1h': HOUR, '1d': 24 * HOUR, '1w': 7 * 24 * HOUR };

/** `datetime-local` qiymati (mahalliy vaqt) → ISO. */
const localToIso = (v: string) => (v ? new Date(v).toISOString() : '');
const isoToLocal = (d: Date) => new Date(d.getTime() - d.getTimezoneOffset() * 60_000).toISOString().slice(0, 16);

export interface PollDraft { question: string; options: string[]; kind: 'poll' | 'quiz'; anonymous: boolean; multiple: boolean; correct: number | null; explanation: string; closing: Closing; customAt: string }

/** Forma tekshiruvi (sof): xato kaliti yoki null. Server ham tekshiradi — bu faqat tezkor izoh. */
export function validatePoll(d: PollDraft, now = Date.now()): string | null {
  if (!d.question.trim()) return 'ch.pc.err.question';
  const opts = d.options.map((o) => o.trim()).filter(Boolean);
  if (opts.length < POLL_LIMITS.minOptions) return 'ch.pc.err.options';
  if (new Set(opts.map((o) => o.toLocaleLowerCase())).size !== opts.length) return 'ch.pc.err.duplicate';
  if (d.kind === 'quiz' && (d.correct === null || !d.options[d.correct]?.trim())) return 'ch.pc.err.correct';
  if (d.closing === 'custom') {
    const at = d.customAt ? new Date(d.customAt).getTime() : NaN;
    if (!Number.isFinite(at) || at < now + 60_000 || at > now + 30 * 24 * HOUR) return 'ch.pc.err.closes';
  }
  return null;
}

/** So'rov tanasi (docs/CHAT_MEDIA.md → POST /conversations/{id}/polls). Bo'sh variantlar tashlanadi, to'g'ri javob indeksi moslanadi. */
export function pollBody(d: PollDraft, now = Date.now()) {
  const kept = d.options.map((o, i) => ({ text: o.trim(), i })).filter((o) => o.text);
  const body: Record<string, unknown> = { question: d.question.trim(), options: kept.map((o) => o.text), kind: d.kind, anonymous: d.anonymous };
  if (d.kind === 'poll') body.multiple = d.multiple;
  if (d.kind === 'quiz') {
    body.correctOption = kept.findIndex((o) => o.i === d.correct);
    if (d.explanation.trim()) body.explanation = d.explanation.trim();
  }
  if (d.closing === 'custom') body.closesAt = localToIso(d.customAt);
  else if (d.closing !== 'none') body.closesAt = new Date(now + PRESET[d.closing]).toISOString();
  return body;
}

const field = 'w-full rounded-md bg-white/5 border border-white/10 px-3 py-2 text-sm text-white placeholder:text-white/30 outline-none focus:border-sky-500';

export function PollCreateModal({ conversationId, onClose, onCreated }: { conversationId: string; onClose: () => void; onCreated: (m: ChatMessage) => void }) {
  const { t } = useI18n();
  const uid = useId();
  const [d, setD] = useState<PollDraft>({ question: '', options: ['', ''], kind: 'poll', anonymous: false, multiple: false, correct: null, explanation: '', closing: 'none', customAt: '' });
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const set = (p: Partial<PollDraft>) => { setD((s) => ({ ...s, ...p })); setError(null); };
  const setOption = (i: number, v: string) => set({ options: d.options.map((o, j) => (j === i ? v : o)) });
  const removeOption = (i: number) => set({
    options: d.options.filter((_, j) => j !== i),
    correct: d.correct === null ? null : d.correct === i ? null : d.correct > i ? d.correct - 1 : d.correct,
  });
  const quiz = d.kind === 'quiz';

  const submit = async (e: React.FormEvent) => {
    e.preventDefault();
    const bad = validatePoll(d);
    if (bad) { setError(t(bad)); return; }
    setBusy(true); setError(null);
    try {
      const m = normalizeMessage((await api.post(`/chat/conversations/${conversationId}/polls`, pollBody(d))).data);
      onCreated(m);
      onClose();
    } catch (err) { setError(apiErrorMessage(err)); setBusy(false); }
  };

  const seg = (on: boolean) => cn('flex-1 h-10 rounded-md text-sm font-medium transition-colors', on ? 'bg-sky-500 text-white' : 'text-white/70 hover:bg-white/5');
  const now = new Date();
  return (
    <Modal title={quiz ? t('ch.pc.titleQuiz') : t('ch.pc.title')} onClose={onClose} closeOnBackdrop={false} className="max-w-lg">
      <form onSubmit={submit} className="p-5 space-y-4" data-testid="chat-poll-modal" noValidate>
        <div className="flex gap-1 p-1 rounded-lg bg-white/5 border border-white/10" role="radiogroup" aria-label={t('ch.pc.type')}>
          <button type="button" role="radio" aria-checked={!quiz} className={seg(!quiz)} onClick={() => set({ kind: 'poll' })}>{t('ch.poll.poll')}</button>
          <button type="button" role="radio" aria-checked={quiz} className={seg(quiz)} onClick={() => set({ kind: 'quiz', multiple: false })}>{t('ch.poll.quiz')}</button>
        </div>

        <div>
          <label htmlFor={`${uid}-q`} className="block text-xs text-white/70 mb-1 font-medium">{t('ch.pc.question')} *</label>
          <textarea id={`${uid}-q`} data-autofocus rows={2} maxLength={POLL_LIMITS.question} value={d.question} onChange={(e) => set({ question: e.target.value })}
            className={cn(field, 'resize-none')} placeholder={t('ch.pc.questionPh')} />
          <p className="mt-0.5 text-right text-[11px] text-white/40">{d.question.length}/{POLL_LIMITS.question}</p>
        </div>

        <fieldset>
          <legend className="block text-xs text-white/70 mb-1 font-medium">{quiz ? t('ch.pc.optionsQuiz') : t('ch.pc.options')}</legend>
          <ol className="space-y-2">
            {d.options.map((o, i) => (
              <li key={i} className="flex items-center gap-2">
                {quiz && (
                  <input type="radio" name={`${uid}-correct`} checked={d.correct === i} onChange={() => set({ correct: i })}
                    aria-label={t('ch.pc.correctN', { n: i + 1 })} className="size-5 shrink-0 accent-emerald-500" />
                )}
                <input value={o} maxLength={POLL_LIMITS.option} onChange={(e) => setOption(i, e.target.value)} aria-label={t('ch.pc.optionN', { n: i + 1 })}
                  placeholder={t('ch.pc.optionN', { n: i + 1 })} className={field} />
                {d.options.length > POLL_LIMITS.minOptions && (
                  <button type="button" onClick={() => removeOption(i)} aria-label={t('ch.pc.removeN', { n: i + 1 })}
                    className="size-10 shrink-0 inline-flex items-center justify-center rounded-md text-white/50 hover:text-red-300 hover:bg-white/5"><Trash2 className="size-4" /></button>
                )}
              </li>
            ))}
          </ol>
          {d.options.length < POLL_LIMITS.maxOptions && (
            <button type="button" onClick={() => set({ options: [...d.options, ''] })} className="mt-2 inline-flex items-center gap-1.5 h-10 px-2 rounded-md text-sm text-sky-300 hover:bg-white/5">
              <Plus className="size-4" aria-hidden />{t('ch.pc.addOption')}
            </button>
          )}
        </fieldset>

        <div className="space-y-2">
          <label className="flex items-center gap-2.5 min-h-10 text-sm text-white cursor-pointer">
            <input type="checkbox" checked={d.anonymous} onChange={(e) => set({ anonymous: e.target.checked })} className="size-4 accent-sky-500" />
            <span>{t('ch.pc.anonymous')}<span className="block text-xs text-white/50">{t('ch.pc.anonymousHint')}</span></span>
          </label>
          {!quiz && (
            <label className="flex items-center gap-2.5 min-h-10 text-sm text-white cursor-pointer">
              <input type="checkbox" checked={d.multiple} onChange={(e) => set({ multiple: e.target.checked })} className="size-4 accent-sky-500" />
              <span>{t('ch.pc.multiple')}</span>
            </label>
          )}
        </div>

        {quiz && (
          <div>
            <label htmlFor={`${uid}-ex`} className="block text-xs text-white/70 mb-1 font-medium">{t('ch.pc.explanation')}</label>
            <textarea id={`${uid}-ex`} rows={2} maxLength={POLL_LIMITS.explanation} value={d.explanation} onChange={(e) => set({ explanation: e.target.value })}
              className={cn(field, 'resize-none')} placeholder={t('ch.pc.explanationPh')} />
          </div>
        )}

        <div>
          <label htmlFor={`${uid}-cl`} className="block text-xs text-white/70 mb-1 font-medium">{t('ch.pc.closing')}</label>
          <div className="flex flex-wrap gap-2">
            <select id={`${uid}-cl`} value={d.closing} onChange={(e) => set({ closing: e.target.value as Closing, customAt: e.target.value === 'custom' && !d.customAt ? isoToLocal(new Date(now.getTime() + 24 * HOUR)) : d.customAt })}
              className={cn(field, 'w-auto min-w-40 h-10')}>
              <option value="none" className="bg-surface">{t('ch.pc.close.none')}</option>
              <option value="1h" className="bg-surface">{t('ch.pc.close.1h')}</option>
              <option value="1d" className="bg-surface">{t('ch.pc.close.1d')}</option>
              <option value="1w" className="bg-surface">{t('ch.pc.close.1w')}</option>
              <option value="custom" className="bg-surface">{t('ch.pc.close.custom')}</option>
            </select>
            {d.closing === 'custom' && (
              <input type="datetime-local" value={d.customAt} onChange={(e) => set({ customAt: e.target.value })} aria-label={t('ch.pc.closesAtLabel')}
                min={isoToLocal(new Date(now.getTime() + 2 * 60_000))} max={isoToLocal(new Date(now.getTime() + 30 * 24 * HOUR))}
                className={cn(field, 'w-auto flex-1 min-w-48 h-10')} />
            )}
          </div>
        </div>

        {error && <p role="alert" className="text-sm text-red-400">{error}</p>}
        <div className="flex justify-end gap-2 pt-1">
          <button type="button" onClick={onClose} className="h-10 px-4 rounded-md text-sm text-white hover:bg-white/5">{t('c.cancel')}</button>
          <button type="submit" disabled={busy} data-testid="chat-poll-create" className="h-10 px-4 rounded-md text-sm font-medium bg-sky-500 hover:bg-sky-600 text-white disabled:opacity-50">
            {busy ? t('c.saving') : t('ch.pc.submit')}
          </button>
        </div>
      </form>
    </Modal>
  );
}
