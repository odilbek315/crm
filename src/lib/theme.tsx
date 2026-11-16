import React, { createContext, useContext, useEffect, useMemo, useState } from 'react';

export type Mode = 'light' | 'dark' | 'system';
export type UiStyle = 'solid' | 'liquid';

export interface UiPrefs { mode: Mode; preset: string; style: UiStyle; radius: 'sm' | 'md' | 'lg'; scale: 'sm' | 'md' | 'lg' }

/** Yangi rang qo'shish: shu ro'yxatga qator + themes.css'ga `data-preset` qoidasi. */
export const PRESETS = [
  { id: 'sky', label: 'Osmon', color: '#0ea5e9' },
  { id: 'emerald', label: 'Zumrad', color: '#10b981' },
  { id: 'teal', label: 'Firuza', color: '#14b8a6' },
  { id: 'indigo', label: 'Indigo', color: '#6366f1' },
  { id: 'violet', label: 'Binafsha', color: '#8b5cf6' },
  { id: 'rose', label: 'Atirgul', color: '#f43f5e' },
  { id: 'amber', label: 'Amber', color: '#f59e0b' },
];

export const DEFAULT_PREFS: UiPrefs = { mode: 'dark', preset: 'sky', style: 'liquid', radius: 'md', scale: 'md' };
const KEY = 'crm-ui-prefs';

export function loadPrefs(): UiPrefs {
  try {
    const raw = localStorage.getItem(KEY);
    if (!raw) return DEFAULT_PREFS;
    const p = JSON.parse(raw) as Partial<UiPrefs>;
    return {
      mode: ['light', 'dark', 'system'].includes(p.mode as string) ? (p.mode as Mode) : DEFAULT_PREFS.mode,
      preset: PRESETS.some((x) => x.id === p.preset) ? (p.preset as string) : DEFAULT_PREFS.preset,
      style: p.style === 'solid' ? 'solid' : 'liquid',
      radius: ['sm', 'md', 'lg'].includes(p.radius as string) ? (p.radius as UiPrefs['radius']) : 'md',
      scale: ['sm', 'md', 'lg'].includes(p.scale as string) ? (p.scale as UiPrefs['scale']) : 'md',
    };
  } catch { return DEFAULT_PREFS; }
}

export const resolveMode = (mode: Mode, systemDark: boolean): 'light' | 'dark' => (mode === 'system' ? (systemDark ? 'dark' : 'light') : mode);

/** Sozlamalarni <html> ga data-atributlar sifatida qo'llaydi (sahifa miltillamasligi uchun main.tsx'da ham chaqiriladi). */
export function applyPrefs(p: UiPrefs, systemDark = window.matchMedia?.('(prefers-color-scheme: dark)').matches ?? true) {
  const r = document.documentElement;
  r.dataset.theme = resolveMode(p.mode, systemDark);
  r.dataset.preset = p.preset; r.dataset.style = p.style; r.dataset.radius = p.radius; r.dataset.scale = p.scale;
}

interface Ctx { prefs: UiPrefs; setPrefs: (patch: Partial<UiPrefs>) => void; resolved: 'light' | 'dark' }
const ThemeContext = createContext<Ctx | undefined>(undefined);

export function ThemeProvider({ children }: { children: React.ReactNode }) {
  const [prefs, setState] = useState<UiPrefs>(loadPrefs);
  const [systemDark, setSystemDark] = useState(() => window.matchMedia?.('(prefers-color-scheme: dark)').matches ?? true);

  useEffect(() => {
    const mq = window.matchMedia?.('(prefers-color-scheme: dark)');
    if (!mq) return;
    const on = (e: MediaQueryListEvent) => setSystemDark(e.matches);
    mq.addEventListener('change', on);
    return () => mq.removeEventListener('change', on);
  }, []);

  useEffect(() => {
    applyPrefs(prefs, systemDark);
    try { localStorage.setItem(KEY, JSON.stringify(prefs)); } catch { /* maxfiy rejim */ }
  }, [prefs, systemDark]);

  const value = useMemo<Ctx>(() => ({
    prefs, resolved: resolveMode(prefs.mode, systemDark),
    setPrefs: (patch) => setState((s) => ({ ...s, ...patch })),
  }), [prefs, systemDark]);
  return <ThemeContext.Provider value={value}>{children}</ThemeContext.Provider>;
}

export function useTheme() {
  const c = useContext(ThemeContext);
  if (!c) throw new Error('useTheme must be used within ThemeProvider');
  return c;
}
