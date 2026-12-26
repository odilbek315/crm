import { describe, expect, it } from 'vitest';
import { dmyToIso, isoToDmy, maskDmy } from './DateInput';

describe('DateInput helpers', () => {
  it('converts ISO to dd.mm.yyyy and back', () => {
    expect(isoToDmy('2026-12-27')).toBe('27.12.2026');
    expect(isoToDmy('2026-12-27T10:00:00Z')).toBe('27.12.2026');
    expect(dmyToIso('27.12.2026')).toBe('2026-12-27');
  });
  it('rejects impossible or partial dates', () => {
    expect(dmyToIso('31.02.2026')).toBeNull();
    expect(dmyToIso('29.02.2027')).toBeNull();
    expect(dmyToIso('29.02.2028')).toBe('2028-02-29');
    expect(dmyToIso('27.12.26')).toBeNull();
    expect(dmyToIso('00.01.2026')).toBeNull();
    expect(isoToDmy('')).toBe('');
    expect(isoToDmy(null)).toBe('');
  });
  it('masks typed digits', () => {
    expect(maskDmy('2712')).toBe('27.12');
    expect(maskDmy('27122026')).toBe('27.12.2026');
    expect(maskDmy('27.12.2026999')).toBe('27.12.2026');
    expect(maskDmy('ab2')).toBe('2');
  });
  it('keeps user-typed dots and pads single digits', () => {
    expect(maskDmy('1.5.2026')).toBe('01.05.2026');
    expect(maskDmy('27.')).toBe('27.');
    expect(maskDmy('27.1')).toBe('27.1');
    expect(maskDmy('27.122')).toBe('27.12.2');
    expect(maskDmy('2.12.2026')).toBe('02.12.2026');
    expect(maskDmy('27.12.')).toBe('27.12.');
  });
});
