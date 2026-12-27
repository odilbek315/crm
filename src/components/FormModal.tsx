import React, { useState } from 'react';
import { DateInput } from './DateInput';
import { X } from 'lucide-react';
import { Card } from './ui/card';
import { Button } from './ui/button';
import { CurrencySelect } from './CurrencySelect';
import { CustomerSelect } from './RemoteSelect';
import { apiErrorMessage } from '../lib/api';
import { useI18n } from '../lib/i18n';
import { useDialog } from './ui/dialog';

export interface FormField {
  name: string;
  label: string;
  type?: 'text' | 'email' | 'number' | 'date' | 'textarea' | 'select' | 'currency' | 'customer';
  required?: boolean;
  options?: { value: string; label: string }[];
  min?: number;
  max?: number;
  maxLength?: number;
  /** Faqat ko'rish uchun (masalan, qoldiq tashqi tizimdan keladi). */
  disabled?: boolean;
  hint?: string;
  /** type 'customer': tanlangan mijoz nomi (qo'shimcha so'rovsiz ko'rsatish uchun). */
  initialLabel?: string;
  /** Maydon faqat shart bajarilganda ko'rinadi (masalan, "Qoldiq" xizmat turida yo'q). */
  showIf?: (values: FormValues) => boolean;
}

export type FormValues = Record<string, string>;

const field = 'w-full p-2.5 rounded-md bg-white/5 border border-white/10 text-white text-sm placeholder:text-white/30 focus:outline-none focus:border-sky-500';

/** Oddiy yaratish/tahrirlash oynasi. Xato (server xabari) forma ichida ko'rsatiladi, oyna yopilmaydi. */
export function FormModal({ title, fields, initial = {}, submitLabel, onSubmit, onClose, extraAction }: {
  title: string;
  fields: FormField[];
  initial?: FormValues;
  submitLabel?: string;
  onSubmit: (values: FormValues) => Promise<unknown>;
  onClose: () => void;
  /** Chap pastdagi xavfli amal (masalan, o'chirish). */
  extraAction?: { label: string; onClick: () => void | Promise<void> };
}) {
  const { t } = useI18n();
  const dialogRef = useDialog(onClose);
  const [values, setValues] = useState<FormValues>(() => Object.fromEntries(fields.map((f) => [f.name, initial[f.name] ?? ''])));
  const [error, setError] = useState<unknown>(null);
  const [busy, setBusy] = useState(false);
  const set = (name: string, v: string) => { setValues((s) => ({ ...s, [name]: v })); setError((e: unknown) => (typeof e === 'string' ? null : e)); };

  const submit = async (e: React.FormEvent) => {
    e.preventDefault();
    // Faqat probeldan iborat majburiy matn — bo'sh deb hisoblanadi (brauzer `required` buni o'tkazib yuboradi)
    const blank = fields.find((f) => f.required && !f.disabled && f.type !== 'select' && (values[f.name] ?? '').trim() === '');
    if (blank) { setError(t('au.v.required')); document.getElementById(`fm-${blank.name}`)?.focus(); return; }
    setBusy(true); setError(null);
    try { await onSubmit(values); onClose(); }
    catch (err) { setError(err); setBusy(false); }
  };

  return (
    <div ref={dialogRef} tabIndex={-1} className="fixed inset-0 z-50 flex items-center justify-center p-4 bg-black/60 backdrop-blur-sm outline-none" role="dialog" aria-modal="true" aria-label={title}>
      <Card className="w-full max-w-md max-h-[90vh] overflow-y-auto custom-scrollbar bg-surface border-white/10 shadow-2xl">
        <div className="p-5 border-b border-white/10 flex justify-between items-center">
          <h2 className="text-lg font-bold text-white">{title}</h2>
          <Button type="button" variant="ghost" size="icon" onClick={onClose} aria-label={t('sl.close')} className="size-8 text-white/50 hover:text-white rounded-full"><X className="size-4" /></Button>
        </div>
        <form onSubmit={submit} className="p-5 space-y-3">
          {fields.filter((f) => !f.showIf || f.showIf(values)).map((f) => {
            const id = `fm-${f.name}`;
            const common = { id, required: f.required, disabled: f.disabled, value: values[f.name], className: `${field} disabled:opacity-50` };
            return (
              <div key={f.name}>
                <label htmlFor={id} className="block text-xs text-white/70 mb-1 font-medium">{f.label.replace(/\s*\*$/, '')}{f.required ? ' *' : ''}</label>
                {f.type === 'textarea' ? (
                  <textarea {...common} maxLength={f.maxLength ?? 5000} onChange={(e) => set(f.name, e.target.value)} className={`${field} h-20`} />
                ) : f.type === 'select' ? (
                  <select {...common} onChange={(e) => set(f.name, e.target.value)}>
                    {f.options?.map((o) => <option key={o.value} value={o.value} className="bg-surface">{o.label}</option>)}
                  </select>
                ) : f.type === 'customer' ? (
                  <CustomerSelect id={id} value={values[f.name]} onChange={(v) => set(f.name, v)} className={field} required={f.required} disabled={f.disabled} initialLabel={f.initialLabel} placeholder={f.hint ? undefined : t('rs.search')} />
                ) : f.type === 'date' ? (
                  <DateInput id={id} required={f.required} disabled={f.disabled} value={values[f.name] ?? ''}
                    onChange={(v) => set(f.name, v)} className={`${field} disabled:opacity-50`} />
                ) : f.type === 'currency' ? (
                  <CurrencySelect id={id} value={values[f.name]} onChange={(v) => set(f.name, v)} className={field} />
                ) : (
                  <input {...common} type={f.type ?? 'text'} maxLength={f.maxLength ?? 200} min={f.min} max={f.max}
                    step={f.type === 'number' ? 'any' : undefined} onChange={(e) => set(f.name, e.target.value)} />
                )}
                {f.hint && <p className="mt-1 text-xs text-white/50">{f.hint}</p>}
              </div>
            );
          })}
          {error ? <p role="alert" className="text-sm text-red-400">{typeof error === 'string' ? error : apiErrorMessage(error)}</p> : null}
          <div className="flex justify-end gap-2 pt-2">
            {extraAction && <Button type="button" variant="ghost" onClick={extraAction.onClick} className="mr-auto text-red-400 hover:bg-red-500/10">{extraAction.label}</Button>}
            <Button type="button" variant="ghost" onClick={onClose} className="text-white hover:bg-white/5">{t('c.cancel')}</Button>
            <Button type="submit" disabled={busy} className="bg-sky-500 hover:bg-sky-600 text-white cursor-pointer">{busy ? t('c.saving') : submitLabel ?? t('c.save')}</Button>
          </div>
        </form>
      </Card>
    </div>
  );
}

/** Bo'sh matnni tashlab, raqamli maydonlarni songa o'giradi. keepEmpty: tahrirlashda bo'shatilgan maydon null yuboriladi. */
export function toBody(values: FormValues, numbers: string[] = [], keepEmpty = false): Record<string, unknown> {
  const body: Record<string, unknown> = {};
  for (const [k, v] of Object.entries(values)) {
    if (v.trim() === '') { if (keepEmpty) body[k] = null; continue; }
    body[k] = numbers.includes(k) ? Number(v) : v.trim();
  }
  return body;
}
