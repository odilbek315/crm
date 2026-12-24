import React, { useEffect, useRef } from 'react';

// Cloudflare Turnstile: skript faqat sayt kaliti berilganda yuklanadi (aks holda komponent umuman chizilmaydi).
const SCRIPT = 'https://challenges.cloudflare.com/turnstile/v0/api.js?render=explicit';

interface TurnstileApi {
  render: (el: HTMLElement, opts: Record<string, unknown>) => string;
  reset: (id?: string) => void;
  remove: (id?: string) => void;
}
declare global { interface Window { turnstile?: TurnstileApi } }

let loading: Promise<void> | null = null;
function loadScript(): Promise<void> {
  if (window.turnstile) return Promise.resolve();
  loading ??= new Promise<void>((resolve, reject) => {
    const s = document.createElement('script');
    s.src = SCRIPT; s.async = true; s.defer = true;
    s.onload = () => resolve();
    s.onerror = () => { loading = null; reject(new Error('turnstile')); };
    document.head.appendChild(s);
  });
  return loading;
}

/** Vidjet; token o'zgarganda (yoki muddati o'tganda — null) onToken chaqiriladi. resetKey o'zgarsa — qayta so'raladi. */
export function Turnstile({ siteKey, onToken, resetKey, language }: { siteKey: string; onToken: (t: string | null) => void; resetKey?: number; language?: string }) {
  const box = useRef<HTMLDivElement>(null);
  const id = useRef<string | null>(null);
  const cb = useRef(onToken);
  cb.current = onToken;

  useEffect(() => {
    let cancelled = false;
    loadScript().then(() => {
      if (cancelled || !box.current || !window.turnstile) return;
      id.current = window.turnstile.render(box.current, {
        sitekey: siteKey,
        language: language ?? 'auto',
        theme: 'dark',
        callback: (t: string) => cb.current(t),
        'expired-callback': () => cb.current(null),
        'error-callback': () => cb.current(null),
      });
    }).catch(() => cb.current(null));
    return () => {
      cancelled = true;
      if (id.current && window.turnstile) window.turnstile.remove(id.current);
      id.current = null;
    };
  }, [siteKey, language]);

  useEffect(() => {
    if (resetKey && id.current && window.turnstile) { window.turnstile.reset(id.current); cb.current(null); }
  }, [resetKey]);

  return <div ref={box} className="min-h-[65px]" data-testid="turnstile" />;
}
