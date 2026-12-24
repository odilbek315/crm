import { describe, expect, it } from 'vitest';
import { formatMoney } from './money';

describe('formatMoney compact', () => {
  it("o'zbekcha qisqartma, ruscha emas", () => {
    expect(formatMoney(200000, 'USD', 'uz', true)).toBe('200 ming $');
    expect(formatMoney(1500000, 'UZS', 'uz', true)).toBe("1,5 mln so'm");
    expect(formatMoney(2500000000, 'UZS', 'uz-Cyrl', true)).toBe('2,5 млрд сўм');
    expect(formatMoney(0, 'USD', 'uz', true)).toBe('0 $');
  });
  it('ru va en brauzer formati', () => {
    expect(formatMoney(200000, 'USD', 'en', true)).toBe('$200K');
    expect(formatMoney(200000, 'USD', 'ru', true)).toMatch(/тыс/);
  });
});
