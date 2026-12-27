/**
 * Brauzerning o'z tekshiruv xabarlari ("Please fill out this field") brauzer tilida chiqadi.
 * Bu ishlovchi ularni ilova tilida beradi. Komponent o'zi qo'ygan xabarga (DateInput kabi) tegmaydi.
 */
type T = (k: string, p?: Record<string, string | number>) => string;
type Field = HTMLInputElement | HTMLSelectElement | HTMLTextAreaElement;
const AUTO = 'crmAutoMsg';

const isField = (el: EventTarget | null): el is Field =>
  el instanceof HTMLInputElement || el instanceof HTMLSelectElement || el instanceof HTMLTextAreaElement;

/** Maydonning tekshiruv holati → xabar. `tag`: 'select' | 'input' | 'textarea'; `type`: input turi. */
export interface FieldState {
  tag: string; type?: string; value: string; title?: string; minLength?: number; maxLength?: number; min?: string; max?: string;
  validity: Pick<ValidityState, 'valueMissing' | 'typeMismatch' | 'tooShort' | 'tooLong' | 'rangeUnderflow' | 'rangeOverflow' | 'patternMismatch' | 'stepMismatch' | 'badInput'>;
}

export function validationMessage(t: T, el: FieldState): string {
  const v = el.validity;
  if (v.valueMissing) return el.tag === 'select' ? t('v.select') : el.type === 'checkbox' || el.type === 'radio' ? t('v.check') : t('v.required');
  if (v.typeMismatch) return el.type === 'email' ? t('v.email') : el.type === 'url' ? t('v.url') : t('v.bad');
  if (v.tooShort) return t('v.tooShort', { n: el.minLength ?? 0, c: el.value.length });
  if (v.tooLong) return t('v.tooLong', { n: el.maxLength ?? 0 });
  if (v.rangeUnderflow) return t('v.min', { n: el.min ?? '' });
  if (v.rangeOverflow) return t('v.max', { n: el.max ?? '' });
  if (v.patternMismatch) return el.title || t('v.pattern');
  if (v.stepMismatch || v.badInput) return t('v.bad');
  return '';
}

const stateOf = (el: Field): FieldState => ({
  tag: el.tagName.toLowerCase(), type: el instanceof HTMLInputElement ? el.type : undefined, value: el.value, title: el.title,
  minLength: 'minLength' in el ? el.minLength : undefined, maxLength: 'maxLength' in el ? el.maxLength : undefined,
  min: el instanceof HTMLInputElement ? el.min : undefined, max: el instanceof HTMLInputElement ? el.max : undefined, validity: el.validity,
});

const clear = (el: Field) => { if (el.dataset[AUTO]) { el.setCustomValidity(''); delete el.dataset[AUTO]; } };
const clearForm = (form: HTMLFormElement | null | undefined) => {
  if (form) for (const el of Array.from(form.elements)) if (isField(el)) clear(el);
};

export function installValidationMessages(t: T): () => void {
  const onInvalid = (e: Event) => {
    const el = e.target;
    if (!isField(el)) return;
    if (el.validity.customError && !el.dataset[AUTO]) return; // komponentning o'z xabari
    clear(el);
    const msg = validationMessage(t, stateOf(el));
    if (msg) { el.setCustomValidity(msg); el.dataset[AUTO] = '1'; }
  };
  const onEdit = (e: Event) => { if (isField(e.target)) clear(e.target); };
  // Yuborishdan oldin eski xabarlar tozalanadi: qiymat dasturiy o'zgargan bo'lsa ham forma qayta to'g'ri tekshiriladi
  const onClick = (e: Event) => {
    const b = (e.target as Element | null)?.closest?.('button, input[type="submit"]') as HTMLButtonElement | HTMLInputElement | null;
    if (b && b.type === 'submit') clearForm(b.form);
  };
  const onKey = (e: KeyboardEvent) => { if (e.key === 'Enter' && e.target instanceof HTMLInputElement) clearForm(e.target.form); };
  document.addEventListener('invalid', onInvalid, true);
  document.addEventListener('input', onEdit, true);
  document.addEventListener('change', onEdit, true);
  document.addEventListener('click', onClick, true);
  document.addEventListener('keydown', onKey, true);
  return () => {
    document.removeEventListener('invalid', onInvalid, true);
    document.removeEventListener('input', onEdit, true);
    document.removeEventListener('change', onEdit, true);
    document.removeEventListener('click', onClick, true);
    document.removeEventListener('keydown', onKey, true);
  };
}
