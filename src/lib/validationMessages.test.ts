import { describe, expect, it } from 'vitest';
import { validationMessage, type FieldState } from './validationMessages';

const t = (k: string, p?: Record<string, string | number>) => `${k}${p ? JSON.stringify(p) : ''}`;
const ok = { valueMissing: false, typeMismatch: false, tooShort: false, tooLong: false, rangeUnderflow: false, rangeOverflow: false, patternMismatch: false, stepMismatch: false, badInput: false };
const f = (s: Partial<FieldState> & { bad: Partial<typeof ok> }): FieldState => ({ tag: 'input', value: '', ...s, validity: { ...ok, ...s.bad } });

describe('validationMessage (UAT: no English browser messages)', () => {
  it('required: select / checkbox / text', () => {
    expect(validationMessage(t, f({ tag: 'select', bad: { valueMissing: true } }))).toBe('v.select');
    expect(validationMessage(t, f({ type: 'checkbox', bad: { valueMissing: true } }))).toBe('v.check');
    expect(validationMessage(t, f({ type: 'text', bad: { valueMissing: true } }))).toBe('v.required');
  });
  it('type, length, range, pattern', () => {
    expect(validationMessage(t, f({ type: 'email', bad: { typeMismatch: true } }))).toBe('v.email');
    expect(validationMessage(t, f({ value: 'abc', minLength: 10, bad: { tooShort: true } }))).toBe('v.tooShort{"n":10,"c":3}');
    expect(validationMessage(t, f({ min: '0', bad: { rangeUnderflow: true } }))).toBe('v.min{"n":"0"}');
    expect(validationMessage(t, f({ title: 'STIR 9 raqam', bad: { patternMismatch: true } }))).toBe('STIR 9 raqam');
    expect(validationMessage(t, f({ bad: {} }))).toBe('');
  });
});
