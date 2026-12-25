import React, { useEffect, useId, useRef, useState } from 'react';
import { Link, useLocation } from 'react-router-dom';
import { Loader2, Lock, Plus, Send, Sparkles, SlidersHorizontal, X } from 'lucide-react';
import { cn } from '../../lib/utils';
import { useI18n } from '../../lib/i18n';
import { useAuth } from '../../lib/core/auth/AuthContext';
import { aiChat, useAiChat } from '../../lib/aiChatStore';
import { aiErrorText, useAiAssistantStatus, useAiConversation, useAiSend, type AiAssistantStatus, type AiMessage } from '../../frontend/hooks/useAiAssistant';
import { AiMarkdown } from './AiMarkdown';
import { AiActionCard } from './AiActionCard';

export const AI_MAX_MESSAGE = 4000;

function useIsNarrow(query = '(max-width: 639px)') {
  const [m, setM] = useState(() => typeof window !== 'undefined' && !!window.matchMedia?.(query).matches);
  useEffect(() => {
    const mq = window.matchMedia(query);
    const on = () => setM(mq.matches);
    on(); mq.addEventListener('change', on);
    return () => mq.removeEventListener('change', on);
  }, [query]);
  return m;
}

/** AI o'chiq bo'lsa sababi va (sozlay oladiganlarga) qayerda yoqilishi. */
export function aiReasonLink(reason: AiAssistantStatus['reason']): string | null {
  switch (reason) {
    case 'plan': return '/settings?tab=billing';
    case 'org_disabled': return '/settings?tab=org';
    case 'mode_off': return '/ai';
    case 'no_key': return '/integrations';
    default: return null;
  }
}

export function useAiReasonText() {
  const { t, language } = useI18n();
  // Server matni o'zbekcha va aniqroq (masalan, kalit xatosi); boshqa tillarda tarjima
  return (s: AiAssistantStatus) => (language === 'uz' && s.reasonText) || (s.reason ? t(`aic.reason.${s.reason}`) : s.reasonText ?? '');
}

function Bubble({ m, conversationId, onNavigate }: { m: AiMessage; conversationId: string | null; onNavigate?: () => void }) {
  const mine = m.role === 'user';
  return (
    <div className={cn('flex flex-col gap-2', mine ? 'items-end' : 'items-start')} data-testid={`ai-msg-${m.role}`}>
      <div title={new Date(m.createdAt).toLocaleString()}
        className={cn('max-w-[88%] rounded-2xl px-3.5 py-2.5 text-sm leading-relaxed',
          mine ? 'bg-sky-500/20 border border-sky-400/20 text-white rounded-br-md whitespace-pre-wrap break-words' : 'bg-white/5 border border-white/10 text-white/85 rounded-bl-md')}>
        {mine ? m.text : <AiMarkdown text={m.text} onNavigate={onNavigate} />}
      </div>
      {m.actions.length > 0 && (
        <div className="w-full max-w-[88%] space-y-2">
          {m.actions.map((a) => <AiActionCard key={a.id} action={a} conversationId={conversationId} onNavigate={onNavigate} />)}
        </div>
      )}
    </div>
  );
}

/** O'ng pastki burchakdagi AI tugmasi va chat oynasi (barcha ichki sahifalarda). */
export function AiChatWidget() {
  const { t } = useI18n();
  const { user, activeOrgId } = useAuth();
  const { open, conversationId } = useAiChat();
  const narrow = useIsNarrow();
  const onChatPage = useLocation().pathname.startsWith('/chat');
  const titleId = useId();

  useEffect(() => { aiChat.bind(user?.id && activeOrgId ? `crm-ai-conv:${user.id}:${activeOrgId}` : null); }, [user?.id, activeOrgId]);

  const status = useAiAssistantStatus(open);
  const conv = useAiConversation(open ? conversationId : null);
  const send = useAiSend();
  const reasonText = useAiReasonText();

  const [text, setText] = useState('');
  const [pendingText, setPendingText] = useState<string | null>(null);
  const [error, setError] = useState<string | null>(null);

  const fabRef = useRef<HTMLButtonElement>(null);
  const panelRef = useRef<HTMLDivElement>(null);
  const inputRef = useRef<HTMLTextAreaElement>(null);
  const endRef = useRef<HTMLDivElement>(null);

  // Saqlangan suhbat o'chirilgan bo'lsa — yangisidan boshlaymiz
  const convStatus = (conv.error as { response?: { status?: number } } | null)?.response?.status;
  useEffect(() => { if (convStatus === 404) aiChat.setConversation(null); }, [convStatus]);

  // Ochilganda fokus kiritish maydoniga; yopilganda tugmaga qaytadi
  const wasOpen = useRef(false);
  useEffect(() => {
    if (open) {
      const id = setTimeout(() => (inputRef.current ?? panelRef.current)?.focus({ preventScroll: true }), 30);
      wasOpen.current = true;
      return () => clearTimeout(id);
    }
    if (wasOpen.current) {
      wasOpen.current = false;
      if (!document.activeElement || document.activeElement === document.body || panelRef.current?.contains(document.activeElement)) fabRef.current?.focus({ preventScroll: true });
    }
  }, [open]);

  const messages = conversationId ? conv.data?.messages ?? [] : [];
  useEffect(() => { if (open) endRef.current?.scrollIntoView({ block: 'end' }); }, [open, messages.length, pendingText, error]);

  // Kiritish maydoni matnga qarab o'sadi (6 qatorgacha)
  useEffect(() => {
    const el = inputRef.current;
    if (!el) return;
    el.style.height = 'auto';
    el.style.height = `${Math.min(el.scrollHeight, 160)}px`;
  }, [text, open]);

  if (!user || !activeOrgId) return null;

  const disabled = status.data && !status.data.enabled ? status.data : null;
  const sending = send.isPending;
  const close = () => aiChat.close();
  const onNavigate = narrow ? close : undefined;

  const submit = () => {
    const msg = text.trim();
    if (!msg || sending || msg.length > AI_MAX_MESSAGE) return;
    setError(null); setPendingText(msg); setText('');
    send.mutate({ conversationId, message: msg }, {
      onSuccess: (r) => { setPendingText(null); aiChat.setConversation(r.conversationId); },
      onError: (e) => {
        setPendingText(null); setText(msg); setError(aiErrorText(e, t));
        if ((e as { response?: { status?: number } }).response?.status === 404) aiChat.setConversation(null);
        setTimeout(() => inputRef.current?.focus(), 0);
      },
    });
  };

  const newChat = () => { aiChat.setConversation(null); setError(null); setText(''); setTimeout(() => inputRef.current?.focus(), 0); };
  const reasonLink = disabled ? aiReasonLink(disabled.reason) : null;

  return (
    <>
      {!(open && narrow) && (
        <button ref={fabRef} type="button" onClick={() => aiChat.toggle()} data-testid="ai-fab"
          aria-label={open ? t('aic.closePanel') : t('aic.openPanel')} aria-expanded={open} aria-controls="ai-chat-panel" title={t('aic.title')}
          className={cn('fixed right-4 z-[56] size-12 rounded-full flex items-center justify-center print:hidden',
            'bg-black/75 backdrop-blur-xl border border-sky-400/40 text-sky-300 shadow-[0_0_22px_rgba(56,189,248,0.28)]',
            'hover:text-white hover:border-sky-300/70 hover:shadow-[0_0_28px_rgba(56,189,248,0.45)] transition-all focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-sky-400',
            onChatPage ? 'bottom-24' : 'bottom-4')}>
          {open ? <X className="size-5" /> : <Sparkles className="size-5" />}
        </button>
      )}

      {open && (
        <div ref={panelRef} id="ai-chat-panel" role="dialog" aria-modal={narrow} aria-labelledby={titleId} tabIndex={-1} data-testid="ai-panel"
          onKeyDown={(e) => { if (e.key === 'Escape') { e.stopPropagation(); close(); } }}
          className={cn('fixed z-[56] flex flex-col overflow-hidden outline-none print:hidden bg-[#0a0a0f]/95 backdrop-blur-2xl border-white/10 shadow-2xl',
            narrow ? 'inset-x-0 bottom-0 top-16' /* ilova sarlavhasi (h-16) ostida: u main'dan yuqori qatlamda */ : cn('right-4 w-[400px] h-[600px] rounded-2xl border', onChatPage ? 'bottom-40 max-h-[calc(100dvh-15rem)]' : 'bottom-20 max-h-[calc(100dvh-10rem)]'))}>
          {/* Sarlavha */}
          <div className="flex items-center gap-2 px-4 h-14 shrink-0 border-b border-white/10 bg-gradient-to-r from-sky-500/10 to-transparent">
            <Sparkles className="size-4 text-sky-300 shrink-0" aria-hidden="true" />
            <h2 id={titleId} className="flex-1 min-w-0 truncate text-sm font-semibold text-white">{t('aic.title')}</h2>
            <Link to="/ai" onClick={onNavigate} aria-label={t('aic.center')} title={t('aic.center')} data-testid="ai-panel-center"
              className="size-8 inline-flex items-center justify-center rounded-full text-white/60 hover:text-white hover:bg-white/10">
              <SlidersHorizontal className="size-4" />
            </Link>
            <button type="button" onClick={newChat} disabled={sending} aria-label={t('aic.newChat')} title={t('aic.newChat')} data-testid="ai-new-chat"
              className="size-8 inline-flex items-center justify-center rounded-full text-white/60 hover:text-white hover:bg-white/10 disabled:opacity-40">
              <Plus className="size-4" />
            </button>
            <button type="button" onClick={close} aria-label={t('aic.closePanel')} title={t('aic.closePanel')} data-testid="ai-close"
              className="size-8 inline-flex items-center justify-center rounded-full text-white/60 hover:text-white hover:bg-white/10">
              <X className="size-4" />
            </button>
          </div>

          {/* Xabarlar */}
          <div className="flex-1 min-h-0 overflow-y-auto custom-scrollbar px-4 py-4 space-y-4" aria-live="polite" data-testid="ai-messages">
            {conversationId && conv.isLoading && (
              <div className="flex justify-center py-8 text-white/40"><Loader2 className="size-5 animate-spin" aria-label={t('aic.loading')} /></div>
            )}
            {messages.length === 0 && !pendingText && !(conversationId && conv.isLoading) && (
              <div className="text-center pt-6 pb-2">
                <div className="mx-auto size-12 rounded-full border border-sky-400/30 bg-sky-500/10 flex items-center justify-center mb-3">
                  <Sparkles className="size-5 text-sky-300" aria-hidden="true" />
                </div>
                <p className="text-sm text-white font-medium">{t('aic.hello')}</p>
                <p className="mt-1 text-xs text-white/50 px-4">{t('aic.helloHint')}</p>
                {!disabled && (
                  <div className="mt-4 flex flex-col gap-2 items-stretch">
                    {['aic.sug.1', 'aic.sug.2', 'aic.sug.3'].map((k) => (
                      <button key={k} type="button" onClick={() => { setText(t(k)); inputRef.current?.focus(); }}
                        className="text-left text-xs text-white/70 hover:text-white rounded-xl border border-white/10 bg-white/5 hover:bg-white/10 px-3 py-2">
                        {t(k)}
                      </button>
                    ))}
                  </div>
                )}
              </div>
            )}
            {messages.map((m) => <Bubble key={m.id} m={m} conversationId={conversationId} onNavigate={onNavigate} />)}
            {pendingText && (
              <>
                <div className="flex justify-end">
                  <div className="max-w-[88%] rounded-2xl rounded-br-md px-3.5 py-2.5 text-sm bg-sky-500/20 border border-sky-400/20 text-white whitespace-pre-wrap break-words opacity-80">{pendingText}</div>
                </div>
                <div className="flex items-center gap-2 text-xs text-white/50" role="status" data-testid="ai-typing">
                  <span className="flex gap-1" aria-hidden="true">
                    <span className="size-1.5 rounded-full bg-sky-300 animate-bounce [animation-delay:-0.3s]" />
                    <span className="size-1.5 rounded-full bg-sky-300 animate-bounce [animation-delay:-0.15s]" />
                    <span className="size-1.5 rounded-full bg-sky-300 animate-bounce" />
                  </span>
                  {t('aic.typing')}
                </div>
              </>
            )}
            {error && <p role="alert" data-testid="ai-error" className="rounded-xl border border-amber-500/30 bg-amber-500/10 px-3 py-2 text-xs text-amber-200">{error}</p>}
            <div ref={endRef} />
          </div>

          {/* Kiritish yoki o'chiqlik sababi */}
          {disabled ? (
            <div className="shrink-0 border-t border-white/10 p-4 text-sm text-white/70 flex items-start gap-2" data-testid="ai-disabled">
              <Lock className="size-4 mt-0.5 shrink-0 text-white/40" aria-hidden="true" />
              <div className="min-w-0">
                <p>{reasonText(disabled)}</p>
                {disabled.canConfigure && reasonLink && (
                  <Link to={reasonLink} onClick={onNavigate} className="mt-1 inline-block text-xs text-sky-400 hover:underline">{t('aic.reasonLink')}</Link>
                )}
              </div>
            </div>
          ) : (
            <form className="shrink-0 border-t border-white/10 p-3" onSubmit={(e) => { e.preventDefault(); submit(); }}>
              <div className="flex items-end gap-2 rounded-2xl border border-white/10 bg-black/40 px-3 py-2 focus-within:border-sky-500/50">
                <textarea ref={inputRef} value={text} rows={1} maxLength={AI_MAX_MESSAGE} disabled={sending} data-testid="ai-input"
                  aria-label={t('aic.inputLabel')} placeholder={t('aic.placeholder')}
                  onChange={(e) => setText(e.target.value)}
                  onKeyDown={(e) => {
                    if (e.key === 'Enter' && !e.shiftKey && !e.nativeEvent.isComposing) { e.preventDefault(); submit(); }
                  }}
                  className="flex-1 resize-none bg-transparent text-sm text-white placeholder:text-white/30 outline-none max-h-40 py-1 custom-scrollbar disabled:opacity-60" />
                <button type="submit" disabled={sending || !text.trim()} aria-label={t('aic.send')} data-testid="ai-send"
                  className="shrink-0 size-8 rounded-full bg-sky-500 text-white inline-flex items-center justify-center hover:bg-sky-400 disabled:opacity-40">
                  {sending ? <Loader2 className="size-4 animate-spin" /> : <Send className="size-4" />}
                </button>
              </div>
              <div className="mt-1.5 flex justify-between gap-2 px-1 text-[10px] text-white/30">
                <span>{t('aic.hint')}</span>
                {text.length > AI_MAX_MESSAGE - 500 && <span className={text.length >= AI_MAX_MESSAGE ? 'text-amber-300' : ''}>{text.length}/{AI_MAX_MESSAGE}</span>}
              </div>
            </form>
          )}
        </div>
      )}
    </>
  );
}
