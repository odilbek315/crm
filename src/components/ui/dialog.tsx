import React, { createContext, useCallback, useContext, useEffect, useId, useMemo, useRef, useState } from 'react';
import { X } from 'lucide-react';
import { useI18n } from '../../lib/i18n';
import { cn } from '../../lib/utils';

const FOCUSABLE = 'a[href], button:not([disabled]), input:not([disabled]):not([type="hidden"]), select:not([disabled]), textarea:not([disabled]), [tabindex]:not([tabindex="-1"])';

/**
 * Modal oynaning klaviatura xatti-harakati: Esc yopadi, Tab fokusni oyna ichida aylantiradi,
 * ochilganda birinchi maydonga fokus, yopilganda fokus avvalgi elementga qaytadi.
 * Qaytgan ref'ni oyna konteyneriga (role="dialog") ulang. Ichma-ich oynalarda faqat eng ustidagisi Esc'ni oladi.
 */
const stack: HTMLElement[] = [];
export function useDialog<T extends HTMLElement = HTMLDivElement>(onClose: () => void) {
  const ref = useRef<T>(null);
  const close = useRef(onClose);
  useEffect(() => { close.current = onClose; });

  useEffect(() => {
    const el = ref.current;
    if (!el) return;
    const previous = document.activeElement as HTMLElement | null;
    stack.push(el);
    const first = el.querySelector<HTMLElement>('[autofocus], [data-autofocus]') ?? el.querySelector<HTMLElement>(FOCUSABLE);
    (first ?? el).focus({ preventScroll: true });

    const onKey = (e: KeyboardEvent) => {
      if (stack[stack.length - 1] !== el) return;
      if (e.key === 'Escape') { e.stopPropagation(); close.current(); return; }
      if (e.key !== 'Tab') return;
      const items = Array.from(el.querySelectorAll<HTMLElement>(FOCUSABLE)).filter((n) => n.offsetParent !== null || n === document.activeElement);
      if (items.length === 0) { e.preventDefault(); el.focus(); return; }
      const [a, b] = [items[0], items[items.length - 1]];
      if (e.shiftKey && (document.activeElement === a || !el.contains(document.activeElement))) { e.preventDefault(); b.focus(); }
      else if (!e.shiftKey && (document.activeElement === b || !el.contains(document.activeElement))) { e.preventDefault(); a.focus(); }
    };
    document.addEventListener('keydown', onKey, true);
    return () => {
      document.removeEventListener('keydown', onKey, true);
      const i = stack.lastIndexOf(el); if (i >= 0) stack.splice(i, 1);
      if (previous && document.contains(previous)) previous.focus({ preventScroll: true });
    };
  }, []);
  return ref;
}

/** Umumiy modal: fon (bosilsa yopiladi), sarlavha, yopish tugmasi. */
export function Modal({ title, onClose, children, className, closeOnBackdrop = true, labelledBy }: {
  title?: React.ReactNode;
  onClose: () => void;
  children: React.ReactNode;
  className?: string;
  closeOnBackdrop?: boolean;
  /** Sarlavha tashqarida chizilsa — uning id'si. */
  labelledBy?: string;
}) {
  const { t } = useI18n();
  const ref = useDialog(onClose);
  const titleId = useId();
  return (
    <div className="fixed inset-0 z-[60] flex items-center justify-center p-4 bg-black/60 backdrop-blur-sm print:static print:bg-transparent print:p-0 print:backdrop-blur-none"
      onMouseDown={(e) => { if (closeOnBackdrop && e.target === e.currentTarget) onClose(); }}>
      <div ref={ref} role="dialog" aria-modal="true" aria-labelledby={labelledBy ?? (title ? titleId : undefined)} tabIndex={-1}
        className={cn('w-full max-w-md max-h-[90vh] overflow-y-auto custom-scrollbar rounded-xl bg-surface border border-white/10 shadow-2xl outline-none', className)}>
        {title !== undefined && (
          <div className="p-5 border-b border-white/10 flex justify-between items-center gap-3 print:hidden">
            <h2 id={titleId} className="text-lg font-bold text-white min-w-0 truncate">{title}</h2>
            <button type="button" onClick={onClose} aria-label={t('sl.close')} className="size-8 shrink-0 inline-flex items-center justify-center text-white/50 hover:text-white hover:bg-white/10 rounded-full">
              <X className="size-4" />
            </button>
          </div>
        )}
        {children}
      </div>
    </div>
  );
}

// ---------- Tasdiq oynasi (window.confirm o'rniga) ----------
export interface ConfirmOptions {
  message: React.ReactNode;
  title?: string;
  confirmLabel?: string;
  cancelLabel?: string;
  /** Qizil tugma (o'chirish, bekor qilish kabi qaytarib bo'lmaydigan amallar). */
  danger?: boolean;
}
type ConfirmFn = (o: ConfirmOptions | string) => Promise<boolean>;
const ConfirmContext = createContext<ConfirmFn | null>(null);
let globalConfirm: ConfirmFn | null = null;
/** Hook'siz joylar uchun (masalan, ro'yxat qatoridagi tugma): `askConfirm({...}).then((ok) => ok && ...)`. */
export const askConfirm: ConfirmFn = (o) => (globalConfirm ? globalConfirm(o) : Promise.resolve(window.confirm(typeof o === 'string' ? o : String(o.message))));

export function ConfirmProvider({ children }: { children: React.ReactNode }) {
  const [state, setState] = useState<(ConfirmOptions & { resolve: (v: boolean) => void }) | null>(null);
  const confirm = useCallback<ConfirmFn>((o) => new Promise<boolean>((resolve) => {
    setState({ ...(typeof o === 'string' ? { message: o } : o), resolve });
  }), []);
  useEffect(() => { globalConfirm = confirm; return () => { if (globalConfirm === confirm) globalConfirm = null; }; }, [confirm]);
  const done = (v: boolean) => { state?.resolve(v); setState(null); };
  return (
    <ConfirmContext.Provider value={confirm}>
      {children}
      {state && <ConfirmDialog {...state} onDone={done} />}
    </ConfirmContext.Provider>
  );
}

function ConfirmDialog({ message, title, confirmLabel, cancelLabel, danger, onDone }: ConfirmOptions & { onDone: (v: boolean) => void }) {
  const { t } = useI18n();
  const ref = useDialog(() => onDone(false));
  // Ikkala tugma bir xil yozuvda bo'lmasin (masalan, "Bekor qilish" amali tasdiqlanganda): rad etish — "Ortga"
  const dismiss = cancelLabel ?? (confirmLabel === t('c.cancel') ? t('cf.back') : t('c.cancel'));
  return (
    <div className="fixed inset-0 z-[70] flex items-center justify-center p-4 bg-black/60 backdrop-blur-sm" onMouseDown={(e) => { if (e.target === e.currentTarget) onDone(false); }}>
      <div ref={ref} role="alertdialog" aria-modal="true" aria-labelledby="confirm-title" aria-describedby="confirm-msg" tabIndex={-1} data-testid="confirm-dialog"
        className="w-full max-w-sm rounded-xl bg-surface border border-white/10 shadow-2xl p-5 outline-none">
        <h2 id="confirm-title" className="text-base font-semibold text-white">{title ?? t('cf.title')}</h2>
        <div id="confirm-msg" className="mt-2 text-sm text-white/70 whitespace-pre-line">{message}</div>
        <div className="mt-5 flex justify-end gap-2">
          <button type="button" onClick={() => onDone(false)} data-testid="confirm-cancel"
            className="h-9 px-4 rounded-md text-sm text-white hover:bg-white/5">{dismiss}</button>
          <button type="button" onClick={() => onDone(true)} data-autofocus data-testid="confirm-ok"
            className={cn('h-9 px-4 rounded-md text-sm font-medium text-white', danger ? 'bg-red-600 hover:bg-red-500' : 'bg-sky-500 hover:bg-sky-600')}>
            {confirmLabel ?? t('cf.ok')}
          </button>
        </div>
      </div>
    </div>
  );
}

/** `if (await confirm({ message, danger: true })) ...` — provayder bo'lmasa (masalan, testda) brauzer oynasiga qaytadi. */
export function useConfirm(): ConfirmFn {
  const ctx = useContext(ConfirmContext);
  return ctx ?? (async (o) => window.confirm(typeof o === 'string' ? o : String(o.message)));
}

// ---------- Qisqa xabarlar (toast) ----------
type ToastKind = 'error' | 'success' | 'info';
interface ToastItem { id: number; kind: ToastKind; text: string }
interface ToastApi { error: (text: string) => void; success: (text: string) => void; info: (text: string) => void }
const ToastContext = createContext<ToastApi | null>(null);

export function ToastProvider({ children }: { children: React.ReactNode }) {
  const { t } = useI18n();
  const [items, setItems] = useState<ToastItem[]>([]);
  const seq = useRef(0);
  const dismiss = useCallback((id: number) => setItems((s) => s.filter((x) => x.id !== id)), []);
  const push = useCallback((kind: ToastKind, text: string) => {
    const id = ++seq.current;
    setItems((s) => [...s.slice(-3), { id, kind, text }]);
    setTimeout(() => dismiss(id), kind === 'error' ? 8000 : 4000);
  }, [dismiss]);
  const api = useMemo<ToastApi>(() => ({ error: (x) => push('error', x), success: (x) => push('success', x), info: (x) => push('info', x) }), [push]);
  useEffect(() => { globalToast = api; return () => { if (globalToast === api) globalToast = null; }; }, [api]);
  return (
    <ToastContext.Provider value={api}>
      {children}
      <div className="fixed bottom-4 right-4 left-4 sm:left-auto z-[80] flex flex-col gap-2 items-stretch sm:items-end pointer-events-none print:hidden" aria-live="polite">
        {items.map((x) => (
          <div key={x.id} role={x.kind === 'error' ? 'alert' : 'status'} data-testid={`toast-${x.kind}`}
            className={cn('on-dark pointer-events-auto max-w-sm rounded-lg border px-4 py-3 text-sm shadow-2xl backdrop-blur-xl flex items-start gap-3',
              x.kind === 'error' ? 'bg-red-950/90 border-red-500/30 text-red-100' : x.kind === 'success' ? 'bg-emerald-950/90 border-emerald-500/30 text-emerald-100' : 'bg-black/90 border-white/10 text-white')}>
            <span className="flex-1 min-w-0 break-words">{x.text}</span>
            <button type="button" onClick={() => dismiss(x.id)} aria-label={t('sl.close')} className="shrink-0 text-white/50 hover:text-white"><X className="size-4" /></button>
          </div>
        ))}
      </div>
    </ToastContext.Provider>
  );
}

let globalToast: ToastApi | null = null;
/** Hook'siz joylar uchun xato xabari (provayder bo'lmasa — brauzer oynasi). */
export const toastError = (text: string) => (globalToast ? globalToast.error(text) : window.alert(text));
export const toastInfo = (text: string) => (globalToast ? globalToast.info(text) : window.alert(text));

const fallbackToast: ToastApi = { error: (x) => window.alert(x), success: () => {}, info: () => {} };
export function useToast(): ToastApi {
  return useContext(ToastContext) ?? fallbackToast;
}
