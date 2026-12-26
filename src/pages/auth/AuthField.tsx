import React, { useCallback, useState } from 'react';
import { Eye, EyeOff } from 'lucide-react';
import { Input } from '../../components/ui/input';
import { useI18n } from '../../lib/i18n';

/** Auth sahifalari uchun umumiy maydon va tugma uslublari. */
export const authInputClass =
  'pl-10 bg-black/50 border-white/10 text-white placeholder:text-white/30 focus:border-sky-500/50 focus:ring-2 focus:ring-sky-500/10 focus:bg-black/80 transition-all duration-300 aria-[invalid=true]:border-red-500/60';

export const authButtonClass =
  'w-full bg-sky-500/20 text-sky-300 border border-sky-500/30 hover:bg-sky-500/35 shadow-[0_0_20px_rgba(14,165,233,0.15)] flex justify-between items-center px-4 py-2.5 cursor-pointer rounded-xl transition-all duration-300 hover:scale-[1.01]';

type FieldProps = { label: string; icon: React.ReactNode; error?: string; trailing?: React.ReactNode }
  & React.InputHTMLAttributes<HTMLInputElement>;

/**
 * Yorliq + ikonka + xato matni. Xato bo'lsa maydon aria-invalid, xato matni aria-describedby orqali o'qiladi
 * (ekran o'quvchi ham ko'radi). Brauzerning inglizcha qalqib chiquvchi xabarlari o'rniga shu ishlatiladi (forma noValidate).
 */
export function AuthField({ label, icon, error, trailing, className, ...props }: FieldProps) {
  const autoId = React.useId();
  const id = props.id ?? autoId;
  const errId = `${id}-err`;
  return (
    <div className="space-y-2">
      <label htmlFor={id} className="text-xs font-semibold text-white/70 uppercase tracking-wider">{label}</label>
      <div className="relative">
        <Input {...props} id={id} className={`${authInputClass} ${trailing ? 'pr-10' : ''} ${className ?? ''}`}
          aria-invalid={error ? true : undefined} aria-describedby={error ? errId : undefined} />
        <span className="absolute left-3 top-1/2 -translate-y-1/2 text-white/40 [&>svg]:size-4 pointer-events-none">{icon}</span>
        {trailing && <span className="absolute right-1 top-1/2 -translate-y-1/2">{trailing}</span>}
      </div>
      {error && <p id={errId} className="text-xs text-red-300">{error}</p>}
    </div>
  );
}

/** Parol maydoni: "ko'rsatish/yashirish" tugmasi bilan. */
export function PasswordField(props: Omit<FieldProps, 'type' | 'trailing'>) {
  const { t } = useI18n();
  const [shown, setShown] = useState(false);
  return (
    <AuthField {...props} type={shown ? 'text' : 'password'} spellCheck={false} autoCapitalize="off"
      trailing={
        <button type="button" onClick={() => setShown((v) => !v)} aria-pressed={shown}
          aria-label={shown ? t('au.pw.hide') : t('au.pw.show')} title={shown ? t('au.pw.hide') : t('au.pw.show')}
          className="p-2 rounded-md text-white/50 hover:text-white hover:bg-white/10 cursor-pointer transition-colors [&>svg]:size-4">
          {shown ? <EyeOff /> : <Eye />}
        </button>
      } />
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

// ---------- tekshiruv ----------
const EMAIL_RE = /^[^\s@]+@[^\s@]+\.[^\s@]{2,}$/;
export const PW_MIN = 10;
export const PW_MAX = 128;

type T = (k: string, p?: Record<string, string | number>) => string;
export const rules = {
  required: (t: T, v: string) => (v.trim() ? undefined : t('au.v.required')),
  email: (t: T, v: string) => (!v.trim() ? t('au.v.required') : EMAIL_RE.test(v.trim()) ? undefined : t('au.v.email')),
  password: (t: T, v: string) => (!v ? t('au.v.required') : v.length < PW_MIN ? t('au.v.pwMin') : v.length > PW_MAX ? t('au.v.pwMax') : undefined),
  confirm: (t: T, v: string, pw: string) => (!v ? t('au.v.required') : v !== pw ? t('au.v.pwMatch') : undefined),
};

/**
 * Xatolar foydalanuvchi maydonni tark etgandan (va nimadir yozgandan) yoki yuborishga urinishdan keyingina ko'rinadi;
 * ko'ringach, yozish davomida jonli yangilanadi. `checks` har renderda joriy qiymatlardan hisoblanadi.
 */
export function useFieldErrors<K extends string>(checks: Record<K, () => string | undefined>) {
  const [shown, setShown] = useState<Partial<Record<K, boolean>>>({});
  const keys = Object.keys(checks) as K[];
  const errors = {} as Record<K, string | undefined>;
  for (const k of keys) errors[k] = shown[k] ? checks[k]() : undefined;

  const onBlur = useCallback((k: K) => (e: React.FocusEvent<HTMLInputElement>) => {
    if (e.currentTarget.value !== '') setShown((s) => (s[k] ? s : { ...s, [k]: true }));
  }, []);

  /** Yuborishdan oldin: hammasini ko'rsatadi, birinchi xato maydonga fokus beradi. To'g'ri bo'lsa true. */
  const validate = (form?: HTMLFormElement | null) => {
    setShown(Object.fromEntries(keys.map((k) => [k, true])) as Record<K, boolean>);
    const ok = keys.every((k) => !checks[k]());
    if (!ok && form) requestAnimationFrame(() => form.querySelector<HTMLElement>('[aria-invalid="true"]')?.focus());
    return ok;
  };
  /** Muvaffaqiyatli yuborishdan keyin (maydonlar tozalanganda) xatolarni yashiradi. */
  const reset = useCallback(() => setShown({}), []);
  return { errors, onBlur, validate, reset };
}
