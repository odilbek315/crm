import { useState } from 'react';
import { Check, Loader2, Lock, X } from 'lucide-react';
import type { ChatMessage, ChatPoll } from '../../frontend/hooks/useChat';
import { usePeople } from '../../frontend/hooks/usePersonName';
import { useI18n } from '../../lib/i18n';
import { cn } from '../../lib/utils';
import { Avatar } from '../Avatar';
import { useConfirm } from '../ui/dialog';
import { pollPercents, pollResultsVisible } from './format';
import { usePollActions } from './useChatActions';

const fmtDateTime = (iso: string) => new Date(iso).toLocaleString(undefined, { day: '2-digit', month: '2-digit', hour: '2-digit', minute: '2-digit' });

/**
 * So'rovnoma/viktorina. Natija (foiz, son) — ovoz bergandan keyin, yopilganda yoki muallifga (server qaroriga ko'ra:
 * `votes !== null`). Viktorinada to'g'ri javob ✓, mening noto'g'ri tanlovim ✗ va izoh.
 */
export function PollCard({ message, poll, myId, orgId, nameOf, mine }: {
  message: ChatMessage; poll: ChatPoll; myId: string | null; orgId: string | null; nameOf: (id: string) => string; mine: boolean;
}) {
  const { t } = useI18n();
  const confirm = useConfirm();
  const { vote, close } = usePollActions(orgId);
  const [picked, setPicked] = useState<number[]>([]);
  const [openVoters, setOpenVoters] = useState<number | null>(null);
  /** Muallif ovoz bermasdan to'liq natijani (kim ovoz bergani bilan) ko'rishi mumkin */
  const [peek, setPeek] = useState(false);
  const quiz = poll.kind === 'quiz';
  const results = pollResultsVisible(poll);
  const voted = poll.myVotes.length > 0;
  const canVote = !poll.closed && !voted;
  const showVote = canVote && !(peek && results);
  const busy = vote.isPending || close.isPending;
  const isAuthor = !!myId && message.senderId === myId;
  const pct = results ? pollPercents(poll.options.map((o) => o.votes ?? 0), poll.totalVoters ?? 0, poll.multiple) : [];

  const submit = (options: number[]) => { if (!busy && options.length) vote.mutate({ message, options }, { onSuccess: () => setPicked([]) }); };
  const typeLabel = quiz ? (poll.anonymous ? t('ch.poll.anonQuiz') : t('ch.poll.quiz')) : poll.anonymous ? t('ch.poll.anonPoll') : t('ch.poll.poll');

  return (
    <div className="w-[min(20rem,66vw)] space-y-2" data-testid="chat-poll" data-kind={poll.kind}>
      <div className={cn('flex items-center gap-2 text-[11px] uppercase tracking-wide', mine ? 'text-white/75' : 'text-white/55')}>
        <span>{typeLabel}{poll.multiple && !quiz ? ` · ${t('ch.poll.multipleShort')}` : ''}</span>
        {poll.closed && <span className="inline-flex items-center gap-1 rounded-full bg-white/10 px-1.5 py-0.5 normal-case tracking-normal" data-testid="chat-poll-closed"><Lock className="size-3" aria-hidden />{t('ch.poll.closed')}</span>}
      </div>
      <p className="font-semibold whitespace-pre-wrap break-words" id={`poll-q-${message.id}`}>{message.body}</p>

      {showVote ? (
        <fieldset aria-labelledby={`poll-q-${message.id}`} className="space-y-1.5" disabled={busy}>
          {poll.options.map((o, i) => poll.multiple ? (
            <label key={i} className="flex items-center gap-2.5 min-h-10 rounded-lg bg-white/10 hover:bg-white/15 px-3 py-2 cursor-pointer">
              <input type="checkbox" className="size-4 accent-sky-500" checked={picked.includes(i)}
                onChange={(e) => setPicked((p) => (e.target.checked ? [...p, i] : p.filter((x) => x !== i)))} />
              <span className="flex-1 min-w-0 break-words">{o.text}</span>
              {results && <AuthorCount p={pct[i]} n={o.votes ?? 0} />}
            </label>
          ) : (
            <button key={i} type="button" onClick={() => submit([i])} data-testid="chat-poll-option"
              className="w-full min-h-10 text-left rounded-lg bg-white/10 hover:bg-white/15 px-3 py-2 break-words disabled:opacity-60 flex items-center gap-2">
              <span className="flex-1 min-w-0">{o.text}</span>
              {results && <AuthorCount p={pct[i]} n={o.votes ?? 0} />}
            </button>
          ))}
          {poll.multiple && (
            <button type="button" onClick={() => submit(picked)} disabled={picked.length === 0 || busy} data-testid="chat-poll-submit"
              className="w-full h-10 rounded-lg bg-sky-500 text-white font-medium disabled:opacity-40 inline-flex items-center justify-center gap-2">
              {vote.isPending && <Loader2 className="size-4 animate-spin" aria-hidden />}{t('ch.poll.vote')}
            </button>
          )}
        </fieldset>
      ) : (
        <ul className="space-y-1.5" aria-labelledby={`poll-q-${message.id}`}>
          {poll.options.map((o, i) => {
            const chosen = poll.myVotes.includes(i);
            const correct = quiz && poll.correctOption === i;
            const wrong = quiz && chosen && poll.correctOption !== null && poll.correctOption !== i;
            const p = pct[i] ?? 0;
            const share = results && poll.totalVoters ? Math.min(1, (o.votes ?? 0) / poll.totalVoters) : 0;
            const voters = o.voters ?? [];
            return (
              <li key={i} data-testid="chat-poll-result" data-chosen={chosen || undefined} data-correct={correct || undefined} data-wrong={wrong || undefined}>
                <div className={cn('relative overflow-hidden rounded-lg px-3 py-2 min-h-10 bg-white/5', correct && 'ring-1 ring-emerald-400/70', wrong && 'ring-1 ring-red-400/70')}>
                  {results && <span aria-hidden className={cn('absolute inset-y-0 left-0 transition-[width] duration-500', correct ? 'bg-emerald-500/30' : wrong ? 'bg-red-500/25' : chosen ? 'bg-sky-400/35' : 'bg-white/15')} style={{ width: `${share * 100}%` }} />}
                  <span className="relative flex items-start gap-2">
                    <span className="w-9 shrink-0 tabular-nums text-xs font-semibold pt-0.5">{results ? `${p}%` : ''}</span>
                    <span className="flex-1 min-w-0 break-words">
                      {o.text}
                      {chosen && <span className="sr-only"> — {t('ch.poll.myChoice')}</span>}
                      {correct && <span className="sr-only"> — {t('ch.poll.correct')}</span>}
                    </span>
                    {correct && <Check className="size-4 shrink-0 text-emerald-300" aria-hidden />}
                    {wrong && <X className="size-4 shrink-0 text-red-300" aria-hidden />}
                    {chosen && !quiz && <Check className="size-4 shrink-0" aria-hidden />}
                  </span>
                  {results && (
                    <span className="relative mt-1 flex items-center gap-2 text-[11px] opacity-80">
                      <span className="tabular-nums">{t('ch.poll.votes', { n: o.votes ?? 0 })}</span>
                      {!poll.anonymous && voters.length > 0 && (
                        <button type="button" onClick={() => setOpenVoters((v) => (v === i ? null : i))} aria-expanded={openVoters === i}
                          aria-label={t('ch.poll.voters', { n: voters.length })} className="ml-auto inline-flex items-center -space-x-1.5 min-h-8 px-1 rounded-full hover:bg-white/10">
                          {voters.slice(0, 3).map((u) => <VoterAvatar key={u} id={u} name={nameOf(u)} />)}
                          {voters.length > 3 && <span className="pl-2.5 text-[11px]">+{voters.length - 3}</span>}
                        </button>
                      )}
                    </span>
                  )}
                </div>
                {openVoters === i && voters.length > 0 && (
                  <ul className="mt-1 ml-2 space-y-0.5 text-xs" data-testid="chat-poll-voters">
                    {voters.map((u) => <li key={u} className="flex items-center gap-1.5"><VoterAvatar id={u} name={nameOf(u)} /><span className="truncate">{nameOf(u)}</span></li>)}
                  </ul>
                )}
              </li>
            );
          })}
        </ul>
      )}

      {quiz && results && poll.explanation && (
        <p className="rounded-lg bg-white/5 border border-white/10 px-3 py-2 text-xs whitespace-pre-wrap break-words" data-testid="chat-poll-explanation">
          <span className="font-semibold">{t('ch.poll.explanation')}: </span>{poll.explanation}
        </p>
      )}

      <div className={cn('flex flex-wrap items-center gap-x-3 gap-y-1 text-xs', mine ? 'text-white/75' : 'text-white/55')}>
        <span data-testid="chat-poll-total">{poll.totalVoters !== null ? t('ch.poll.total', { n: poll.totalVoters }) : t('ch.poll.voteToSee')}</span>
        {!poll.closed && poll.closesAt && <span>{t('ch.poll.closesAt', { at: fmtDateTime(poll.closesAt) })}</span>}
        <span className="ml-auto flex gap-1">
          {canVote && results && (
            <button type="button" onClick={() => setPeek((v) => !v)} aria-pressed={peek} data-testid="chat-poll-peek"
              className="min-h-8 px-2 rounded-md hover:bg-white/10 underline-offset-2 hover:underline">{peek ? t('ch.poll.backToVote') : t('ch.poll.showResults')}</button>
          )}
          {!quiz && voted && !poll.closed && (
            <button type="button" disabled={busy} onClick={() => vote.mutate({ message, options: [] })} data-testid="chat-poll-retract"
              className="min-h-8 px-2 rounded-md hover:bg-white/10 underline-offset-2 hover:underline disabled:opacity-50">{t('ch.poll.retract')}</button>
          )}
          {isAuthor && !poll.closed && (
            <button type="button" disabled={busy} data-testid="chat-poll-close"
              onClick={async () => { if (await confirm({ message: t('ch.poll.closeConfirm'), confirmLabel: t('ch.poll.close') })) close.mutate({ message }); }}
              className="min-h-8 px-2 rounded-md hover:bg-white/10 underline-offset-2 hover:underline disabled:opacity-50">{t('ch.poll.close')}</button>
          )}
        </span>
      </div>
    </div>
  );
}

/** Muallif ovoz bermasdan ham natijani ko'radi: tugma ichida qisqa son. */
function AuthorCount({ p, n }: { p: number; n: number }) {
  const { t } = useI18n();
  return <span className="shrink-0 text-[11px] tabular-nums opacity-75" aria-label={t('ch.poll.votes', { n })}>{p}% · {n}</span>;
}

function VoterAvatar({ id, name }: { id: string; name: string }) {
  const people = usePeople();
  return <Avatar userId={id} name={name} avatarV={people(id)?.avatarV} size={20} className="ring-2 ring-black/30 text-[9px]" />;
}
