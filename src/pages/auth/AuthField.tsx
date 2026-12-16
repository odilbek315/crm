import React from 'react';
import { Input } from '../../components/ui/input';

/** Auth sahifalari uchun umumiy maydon va tugma uslublari. */
export const authInputClass =
  'pl-10 bg-black/50 border-white/10 text-white placeholder:text-white/20 focus:border-sky-500/50 focus:ring-2 focus:ring-sky-500/10 focus:bg-black/80 transition-all duration-300';

export const authButtonClass =
  'w-full bg-sky-500/20 text-sky-300 border border-sky-500/30 hover:bg-sky-500/35 shadow-[0_0_20px_rgba(14,165,233,0.15)] flex justify-between items-center px-4 py-2.5 cursor-pointer rounded-xl transition-all duration-300 hover:scale-[1.01]';

export function AuthField({
  label, icon, ...props
}: { label: string; icon: React.ReactNode } & React.InputHTMLAttributes<HTMLInputElement>) {
  const autoId = React.useId();
  const id = props.id ?? autoId;
  return (
    <div className="space-y-2">
      <label htmlFor={id} className="text-xs font-semibold text-white/70 uppercase tracking-wider">{label}</label>
      <div className="relative">
        <Input {...props} id={id} className={authInputClass} />
        <span className="absolute left-3 top-1/2 -translate-y-1/2 text-white/40 [&>svg]:size-4">{icon}</span>
      </div>
    </div>
  );
}

export function AuthMessage({ kind, children }: { kind: 'error' | 'ok'; children: React.ReactNode }) {
  return (
    <div role={kind === 'error' ? 'alert' : 'status'}
      className={`rounded-lg px-3 py-2 text-sm border ${kind === 'error' ? 'text-red-300 bg-red-500/10 border-red-500/20' : 'text-emerald-300 bg-emerald-500/10 border-emerald-500/20'}`}>
      {children}
    </div>
  );
}
