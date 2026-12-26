import React, { useEffect, useRef, useState } from 'react';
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

/**
 * Yozish paytida nuqtalarni o'zi qo'yadi: "27122026" → "27.12.2026". Foydalanuvchi o'zi qo'ygan nuqta ham hisobga olinadi:
 * "1.5.2026" → "01.05.2026" (bir xonali kun/oy oldiga 0 qo'shiladi).
 */
export function maskDmy(raw: string): string {
  const seg = ['', '', ''];
  const max = [2, 2, 4];
  let i = 0;
  for (const c of raw) {
    if (c >= '0' && c <= '9') {
      if (seg[i].length === max[i] && i < 2) i++;
      if (seg[i].length < max[i]) seg[i] += c;
    } else if (c === '.' && i < 2 && seg[i].length > 0) {
      seg[i] = seg[i].padStart(2, '0');
      i++;
    }
  }
  return seg[0] + (i >= 1 ? '.' + seg[1] : '') + (i >= 2 ? '.' + seg[2] : '');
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

  const validity = (str: string): string => {
    if (!str) return '';
    const iso = dmyToIso(str);
    if (!iso) return t('date.invalid');
    if (min && iso < min) return t('date.min', { d: isoToDmy(min) });
    if (max && iso > max) return t('date.max', { d: isoToDmy(max) });
    return '';
  };
  const msg = validity(text);

  // Tashqaridan qiymat o'zgarsa (forma tiklandi, kalendar tanlandi) — matnni moslash
  useEffect(() => { if (dmyToIso(text) !== (value || null)) setText(isoToDmy(value)); }, [value]); // eslint-disable-line react-hooks/exhaustive-deps
  // Brauzer tekshiruvi har doim ko'rinayotgan matnga mos (min/max yoki qiymat tashqaridan o'zgarganda ham)
  useEffect(() => { textRef.current?.setCustomValidity(msg); }, [msg]);
  // Avval chegaradan tashqarida bo'lgan sana chegara o'zgargach to'g'ri bo'lib qolsa — qabul qilinadi
  useEffect(() => {
    const iso = dmyToIso(text);
    if (iso && !msg && iso !== value) onChange(iso);
  }, [min, max]); // eslint-disable-line react-hooks/exhaustive-deps

  const apply = (str: string) => {
    setText(str);
    const m = validity(str);
    textRef.current?.setCustomValidity(m);
    if (!str) onChange('');
    else if (!m) onChange(dmyToIso(str)!);
  };
  const onType = (e: React.ChangeEvent<HTMLInputElement>) => {
    const el = e.target;
    // Oxiriga yozilayotganda — avtomatik nuqtalar; o'rtadan tahrirlanganda — faqat ruxsat etilgan belgilar (kursor joyida qoladi)
    const atEnd = el.selectionStart === null || el.selectionStart >= el.value.length;
    if (/^\s*\d{4}-\d{2}-\d{2}\s*$/.test(el.value)) { apply(isoToDmy(el.value.trim())); return; } // joylashtirilgan ISO sana
    apply(atEnd ? maskDmy(el.value) : el.value.replace(/[^\d.]/g, '').slice(0, 10));
  };
  const onBlur = () => {
    const norm = maskDmy(text);
    if (norm !== text && dmyToIso(norm)) apply(norm);                 // "1.5.2026" → "01.05.2026"
    else if (!text && value) setText(isoToDmy(value));                // ota komponent bo'sh qiymatni qabul qilmagan (majburiy filtr)
  };
  const openPicker = () => {
    const p = pickerRef.current;
    if (!p) return;
    try { p.showPicker(); } catch { p.focus(); p.click(); }
  };

  return (
    <div className={cn('relative flex items-center', className?.includes('w-full') && 'w-full')}>
      <input ref={textRef} id={id} name={name} type="text" inputMode="numeric" autoComplete="off" placeholder={t('date.ph')}
        value={text} required={required} disabled={disabled} aria-label={rest['aria-label']} data-testid={rest['data-testid']}
        onChange={onType} onBlur={onBlur}
        aria-invalid={msg ? true : undefined} title={msg || undefined}
        className={cn(className, 'pr-9 tabular-nums aria-[invalid=true]:border-red-500/60')} />
      <button type="button" onClick={openPicker} disabled={disabled} aria-label={t('date.pick')} title={t('date.pick')}
        className="absolute right-1.5 p-1 rounded text-white/50 hover:text-white disabled:opacity-40 focus:outline-none focus-visible:ring-2 focus-visible:ring-sky-400/60">
        <CalendarDays className="size-4" />
      </button>
      {/* Brauzer kalendari uchun yashirin maydon (ekran o'quvchidan yashirilgan, matn maydoni asosiy) */}
      <input ref={pickerRef} type="date" tabIndex={-1} aria-hidden="true" value={value || ''} min={min} max={max} disabled={disabled}
        onChange={(e) => apply(isoToDmy(e.target.value))}
        className="absolute right-0 bottom-0 size-px opacity-0 pointer-events-none" />
    </div>
  );
}

