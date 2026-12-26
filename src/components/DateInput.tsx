import { useEffect, useRef, useState } from 'react';
import { CalendarDays } from 'lucide-react';
import { useI18n } from '../lib/i18n';
import { cn } from '../lib/utils';

/** "2026-12-27" → "27.12.2026" (bo'sh yoki noto'g'ri qiymat — bo'sh). */
export function isoToDmy(iso: string | null | undefined): string {
  const m = /^(\d{4})-(\d{2})-(\d{2})/.exec(iso ?? '');
  return m ? `${m[3]}.${m[2]}.${m[1]}` : '';
}

/** "27.12.2026" → "2026-12-27"; mavjud bo'lmagan sana (31.02) yoki to'liq bo'lmagan matn — null. */
export function dmyToIso(text: string): string | null {
  const m = /^(\d{2})\.(\d{2})\.(\d{4})$/.exec(text.trim());
  if (!m) return null;
  const [d, mo, y] = [Number(m[1]), Number(m[2]), Number(m[3])];
  const dt = new Date(y, mo - 1, d);
  if (y < 1900 || dt.getFullYear() !== y || dt.getMonth() !== mo - 1 || dt.getDate() !== d) return null;
  return `${m[3]}-${m[2]}-${m[1]}`;
}

/** Yozish paytida nuqtalarni o'zi qo'yadi: "27122026" → "27.12.2026". */
export function maskDmy(raw: string): string {
  const digits = raw.replace(/\D/g, '').slice(0, 8);
  return [digits.slice(0, 2), digits.slice(2, 4), digits.slice(4, 8)].filter(Boolean).join('.');
}

interface Props {
  value: string;                        // ISO: "YYYY-MM-DD" yoki ''
  onChange: (iso: string) => void;      // faqat to'g'ri sana yoki '' (tozalanganda) bilan chaqiriladi
  min?: string; max?: string;           // ISO
  id?: string; name?: string; required?: boolean; disabled?: boolean;
  className?: string; 'aria-label'?: string; 'data-testid'?: string;
}

/**
 * Sana maydoni hamma tilda bir xil ko'rinishda: kk.oo.yyyy. Brauzerning `type="date"` maydoni brauzer tiliga qarab
 * mm/dd/yyyy ko'rsatishi mumkin edi. Qiymat (API uchun) ISO bo'lib qoladi; kalendar tugmasi brauzerning o'z tanlagichini ochadi.
 */
export function DateInput({ value, onChange, min, max, id, name, required, disabled, className, ...rest }: Props) {
  const { t } = useI18n();
  const [text, setText] = useState(() => isoToDmy(value));
  const textRef = useRef<HTMLInputElement>(null);
  const pickerRef = useRef<HTMLInputElement>(null);

  // Tashqaridan qiymat o'zgarsa (forma tiklandi, kalendar tanlandi) — matnni moslash
  useEffect(() => { if (dmyToIso(text) !== (value || null)) setText(isoToDmy(value)); }, [value]); // eslint-disable-line react-hooks/exhaustive-deps

  const validity = (s: string): string => {
    if (!s) return '';
    const iso = dmyToIso(s);
    if (!iso) return t('date.invalid');
    if (min && iso < min) return t('date.min', { d: isoToDmy(min) });
    if (max && iso > max) return t('date.max', { d: isoToDmy(max) });
    return '';
  };
  const apply = (s: string) => {
    setText(s);
    const msg = validity(s);
    textRef.current?.setCustomValidity(msg);
    if (!s) onChange('');
    else if (!msg) onChange(dmyToIso(s)!);
  };
  const openPicker = () => {
    const p = pickerRef.current;
    if (!p) return;
    try { p.showPicker(); } catch { p.focus(); p.click(); }
  };

  return (
    <div className={cn('relative flex items-center', className?.includes('w-full') && 'w-full')}>
      <input ref={textRef} id={id} name={name} type="text" inputMode="numeric" autoComplete="off" placeholder={t('date.ph')}
        value={text} required={required} disabled={disabled} maxLength={10} aria-label={rest['aria-label']} data-testid={rest['data-testid']}
        onChange={(e) => apply(maskDmy(e.target.value))}
        aria-invalid={validity(text) ? true : undefined} title={validity(text) || undefined}
        className={cn(className, 'pr-9 tabular-nums aria-[invalid=true]:border-red-500/60')} />
      <button type="button" onClick={openPicker} disabled={disabled} aria-label={t('date.pick')} title={t('date.pick')} tabIndex={-1}
        className="absolute right-1.5 p-1 rounded text-white/50 hover:text-white disabled:opacity-40">
        <CalendarDays className="size-4" />
      </button>
      {/* Brauzer kalendari uchun yashirin maydon (ekran o'quvchidan yashirilgan, matn maydoni asosiy) */}
      <input ref={pickerRef} type="date" tabIndex={-1} aria-hidden="true" value={value || ''} min={min} max={max} disabled={disabled}
        onChange={(e) => apply(isoToDmy(e.target.value))}
        className="absolute right-0 bottom-0 size-px opacity-0 pointer-events-none" />
    </div>
  );
}

