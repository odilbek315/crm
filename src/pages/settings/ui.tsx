import React from 'react';
import { apiErrorMessage } from '../../lib/api';

export const selectClass = 'bg-black/40 border border-white/10 text-white text-sm rounded-md px-2 py-1.5 outline-none focus:border-sky-500/50';
export const inputClass = 'bg-black/40 border border-white/10 text-white text-sm rounded-md px-3 py-1.5 outline-none focus:border-sky-500/50 placeholder:text-white/30';
export const btn = 'px-3 py-1.5 rounded-md text-sm border transition-colors disabled:opacity-40';
export const btnPrimary = `${btn} bg-sky-500/20 text-sky-300 border-sky-500/30 hover:bg-sky-500/30`;
export const btnGhost = `${btn} bg-white/5 text-white/80 border-white/10 hover:bg-white/10`;
export const btnDanger = `${btn} bg-red-500/10 text-red-300 border-red-500/30 hover:bg-red-500/20`;

export function Notice({ error, ok }: { error?: unknown; ok?: string | null }) {
  if (!error && !ok) return null;
  return (
    <div role={error ? 'alert' : 'status'} className={`rounded-md px-3 py-2 text-sm border ${error ? 'text-red-300 bg-red-500/10 border-red-500/20' : 'text-emerald-300 bg-emerald-500/10 border-emerald-500/20'}`}>
      {error ? (typeof error === 'string' ? error : apiErrorMessage(error)) : ok}
    </div>
  );
}

export function Section({ title, hint, children }: { title: string; hint?: string; children: React.ReactNode }) {
  return (
    <section className="rounded-xl border border-white/10 bg-black/70 backdrop-blur-xl p-5 space-y-4 shadow-lg">
      <div>
        <h3 className="text-white font-semibold">{title}</h3>
        {hint && <p className="text-xs text-white/50 mt-1">{hint}</p>}
      </div>
      {children}
    </section>
  );
}
