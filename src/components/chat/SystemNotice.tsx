import { memo } from 'react';
import type { ChatMessage } from '../../frontend/hooks/useChat';
import { useI18n } from '../../lib/i18n';
import { systemSnippet, type NameCtx } from './systemText';

const timeOf = (iso: string) => new Date(iso).toLocaleTimeString(undefined, { hour: '2-digit', minute: '2-digit' });

/** Tizim xabari ("Ali Valini qo'shdi") — markazda, kichik. "Qadadi" xabari bosilsa — qadalgan xabarga o'tadi. */
export const SystemNotice = memo(function SystemNotice({ m, ctx, onJump }: { m: ChatMessage; ctx: NameCtx; onJump: (id: number) => void }) {
  const { t } = useI18n();
  const text = systemSnippet(m, ctx, t) ?? '';
  const ref = m.system?.type === 'pinned' ? m.system.ref : null;
  const cls = 'inline-block max-w-[90%] text-xs text-white/60 bg-white/5 rounded-full px-3 py-1 break-words';
  return (
    <div id={`msg-${m.id}`} data-mid={m.id} data-testid="chat-system" className="text-center my-1">
      {ref ? (
        <button type="button" className={`${cls} hover:bg-white/10 hover:text-white/80`} onClick={() => onJump(ref)} title={timeOf(m.createdAt)}>{text}</button>
      ) : (
        <span className={cls} title={timeOf(m.createdAt)}>{text}</span>
      )}
    </div>
  );
});
