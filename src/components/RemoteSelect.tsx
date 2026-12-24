import React, { useEffect, useId, useRef, useState } from 'react';
import { useQuery } from '@tanstack/react-query';
import { Loader2, X } from 'lucide-react';
import { api } from '../lib/api';
import { useI18n } from '../lib/i18n';
import { cn } from '../lib/utils';

interface Item { id: string; [k: string]: unknown }

/**
 * Serverda qidiriladigan tanlash maydoni (ro'yxat 100 ta bilan cheklanmaydi): yozilgan matn `?q=` bilan
 * yuboriladi, natijalar ko'lam/RLS bo'yicha serverdan keladi. Tanlangan qiymat nomi kerak bo'lsa `/{path}/{id}` dan olinadi.
 */
export function RemoteSelect({ path, value, onChange, label = (x) => String(x.name ?? x.title ?? x.id), sublabel, placeholder, ariaLabel, id, className, required, disabled, initialLabel, testId }: {
  path: string;
  value: string;
  onChange: (id: string, item: Item | null) => void;
  label?: (x: Item) => string;
  sublabel?: (x: Item) => string | null | undefined;
  placeholder?: string;
  ariaLabel?: string;
  id?: string;
  className?: string;
  required?: boolean;
  disabled?: boolean;
  /** Tanlangan qiymat nomi oldindan ma'lum bo'lsa (qo'shimcha so'rov bo'lmaydi). */
  initialLabel?: string;
  testId?: string;
}) {
  const { t } = useI18n();
  const listId = useId();
  const [text, setText] = useState('');
  const [open, setOpen] = useState(false);
  const [active, setActive] = useState(0);
  const [picked, setPicked] = useState<{ id: string; label: string } | null>(initialLabel && value ? { id: value, label: initialLabel } : null);
  const [q, setQ] = useState('');
  const box = useRef<HTMLDivElement>(null);

  useEffect(() => { const h = setTimeout(() => setQ(text.trim()), 250); return () => clearTimeout(h); }, [text]);
  useEffect(() => {
    const onDown = (e: MouseEvent) => { if (box.current && !box.current.contains(e.target as Node)) setOpen(false); };
    document.addEventListener('mousedown', onDown);
    return () => document.removeEventListener('mousedown', onDown);
  }, []);

  const results = useQuery({
    queryKey: ['remote-select', path, q],
    enabled: open,
    staleTime: 15000,
    queryFn: async () => (await api.get(path, { params: { q: q || undefined, limit: 20 } })).data.items as Item[],
  });
  // Tanlangan qiymat nomi (masalan, tahrirlash oynasi ochilganda)
  const current = useQuery({
    queryKey: ['remote-select-one', path, value],
    enabled: !!value && picked?.id !== value,
    staleTime: 60000,
    queryFn: async () => (await api.get(`${path}/${value}`)).data as Item,
  });
  const shown = !value ? '' : picked?.id === value ? picked.label : current.data ? label(current.data) : '';
  const items = results.data ?? [];

  const choose = (x: Item | null) => {
    onChange(x?.id ?? '', x);
    setPicked(x ? { id: x.id, label: label(x) } : null);
    setText(''); setOpen(false);
  };
  const onKey = (e: React.KeyboardEvent) => {
    if (e.key === 'ArrowDown') { e.preventDefault(); setOpen(true); setActive((i) => Math.min(i + 1, Math.max(items.length - 1, 0))); }
    else if (e.key === 'ArrowUp') { e.preventDefault(); setActive((i) => Math.max(i - 1, 0)); }
    else if (e.key === 'Enter' && open) { e.preventDefault(); if (items[active]) choose(items[active]); }
    else if (e.key === 'Escape' && open) { e.preventDefault(); e.stopPropagation(); setOpen(false); }
  };

  return (
    <div ref={box} className="relative" data-testid={testId}>
      <input id={id} type="text" role="combobox" aria-expanded={open} aria-controls={listId} aria-autocomplete="list" aria-label={ariaLabel}
        aria-activedescendant={open && items[active] ? `${listId}-${active}` : undefined}
        required={required && !value} disabled={disabled} autoComplete="off"
        value={open ? text : shown} placeholder={shown || placeholder || t('rs.search')}
        onFocus={() => { setOpen(true); setActive(0); }} onChange={(e) => { setText(e.target.value); setOpen(true); setActive(0); }} onKeyDown={onKey}
        className={cn(className, value && 'pr-8')} />
      {value && !disabled && (
        <button type="button" onClick={() => choose(null)} aria-label={t('rs.clear')} className="absolute right-2 top-1/2 -translate-y-1/2 text-white/40 hover:text-white"><X className="size-4" /></button>
      )}
      {open && (
        <ul id={listId} role="listbox" className="absolute z-[65] mt-1 w-full max-h-64 overflow-y-auto custom-scrollbar rounded-md border border-white/10 bg-[#0a0a0a] shadow-2xl py-1">
          {results.isLoading ? (
            <li className="px-3 py-2 text-sm text-white/50 flex items-center gap-2"><Loader2 className="size-4 animate-spin" />{t('rs.loading')}</li>
          ) : results.error ? (
            <li className="px-3 py-2 text-sm text-red-300" role="alert">{t('rs.error')}</li>
          ) : items.length === 0 ? (
            <li className="px-3 py-2 text-sm text-white/50">{t('search.noResults')}</li>
          ) : items.map((x, i) => (
            <li key={x.id} id={`${listId}-${i}`} role="option" aria-selected={x.id === value}
              onMouseDown={(e) => { e.preventDefault(); choose(x); }} onMouseEnter={() => setActive(i)}
              className={cn('px-3 py-2 text-sm cursor-pointer', i === active ? 'bg-white/10 text-white' : 'text-white/80', x.id === value && 'text-sky-300')}>
              <span className="block truncate">{label(x)}</span>
              {sublabel?.(x) && <span className="block truncate text-xs text-white/40">{sublabel(x)}</span>}
            </li>
          ))}
        </ul>
      )}
    </div>
  );
}

/** Mijoz tanlash (hisob-faktura, bitim, hujjat). */
export function CustomerSelect(props: Omit<React.ComponentProps<typeof RemoteSelect>, 'path' | 'label' | 'sublabel'>) {
  return <RemoteSelect {...props} path="/customers" label={(x) => String(x.name ?? '')} sublabel={(x) => [x.company, x.phone ?? x.email].filter(Boolean).join(' · ')} />;
}
