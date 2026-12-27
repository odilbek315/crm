import { describe, expect, it } from 'vitest';
import { dotted, formatDate, formatDateTime, setAppLocale } from './locale';

describe('date formatting', () => {
  it('uses dd.mm.yyyy in every language', () => {
    for (const lang of ['uz', 'ru', 'en']) {
      setAppLocale(lang);
      expect(formatDate('2027-01-15')).toBe('15.01.2027');
      expect(formatDateTime(new Date(2027, 0, 15, 14, 5).toISOString())).toBe('15.01.2027, 14:05');
      expect(new Date(2027, 0, 15).toLocaleDateString()).toBe('15.01.2027');
    }
    setAppLocale('uz');
  });
  it('keeps explicit locales and textual months untouched', () => {
    expect(new Date(2027, 0, 15).toLocaleDateString('en-US')).toBe('1/15/2027');
    expect(dotted('15 yanvar 2027')).toBe('15 yanvar 2027');
    expect(dotted('2027-01-15 14:05')).toBe('15.01.2027 14:05');
    expect(formatDate(null)).toBe('—');
    expect(formatDate('garbage')).toBe('—');
  });
});

describe('number formatting', () => {
  it('groups with spaces in Uzbek and Russian, commas in English', () => {
    setAppLocale('uz');
    expect((1500000).toLocaleString().replace(/\s/g, ' ')).toBe('1 500 000');
    expect((1500000.5).toLocaleString().replace(/\s/g, ' ')).toBe('1 500 000,5');
    setAppLocale('en');
    expect((1500000).toLocaleString()).toBe('1,500,000');
    setAppLocale('uz');
    expect((1500000).toLocaleString('en-US')).toBe('1,500,000');
  });
});
