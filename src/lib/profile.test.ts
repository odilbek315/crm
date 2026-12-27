import { describe, expect, it } from 'vitest';
import { telHref, validPhone } from './phone';
import { clamp, layout, sourceRect } from './avatarImage';
import { avatarColor, avatarUrl, initials } from '../components/Avatar';

describe('validPhone (server bilan bir xil)', () => {
  it.each(['+998 90 123 45 67', '+998901234567', '(71) 200-00-00', '1234567', '+1 (555) 010-9999'])('to\'g\'ri: %s', (p) => {
    expect(validPhone(p)).toBe(true);
  });
  it.each(['', '123456', 'abc1234567', '+99890123456789012', '++998901234567', '+998 90 123 45 67 ext', '90<script>', ')71( 2000000', '-998901234567', '1'.repeat(16)])('noto\'g\'ri: %s', (p) => {
    expect(validPhone(p)).toBe(false);
  });
  it('ortiqcha bo\'shliqlar bitta deb hisoblanadi', () => expect(validPhone('  +998   90 123 45 67 ')).toBe(true));
});

describe('telHref', () => {
  it('faqat raqam va + qoladi', () => expect(telHref('+998 (90) 123-45-67')).toBe('tel:+998901234567'));
  it('+ bo\'lmasa qo\'shilmaydi', () => expect(telHref('71 200 00 00')).toBe('tel:712000000'));
});

describe('Avatar yordamchilari', () => {
  it('bosh harflar', () => {
    expect(initials('Ali Valiyev')).toBe('AV');
    expect(initials('  ali  ')).toBe('A');
    expect(initials('')).toBe('?');
    expect(initials('Ōzbek tili')).toBe('ŌT');
  });
  it('rang barqaror', () => expect(avatarColor('abc')).toBe(avatarColor('abc')));
  it('URL id ni kodlaydi va versiya qo\'shadi', () => expect(avatarUrl('a/b', 5)).toBe('/api/v1/users/a%2Fb/avatar?v=5'));
});

describe('rasm kesish geometriyasi', () => {
  it('zoom=1 da qisqa tomon oynani to\'ldiradi, markazdan kesiladi', () => {
    const r = sourceRect(1000, 500, 200, { zoom: 1, dx: 0, dy: 0 });
    expect(r.size).toBeCloseTo(500);
    expect(r.sx).toBeCloseTo(250);
    expect(r.sy).toBeCloseTo(0);
  });
  it('zoom=2 da maydon ikki barobar kichik', () => {
    const r = sourceRect(800, 800, 200, { zoom: 2, dx: 0, dy: 0 });
    expect(r.size).toBeCloseTo(400);
    expect(r.sx).toBeCloseTo(200);
  });
  it('siljish chegaradan chiqmaydi (rasm tashqarisi kesilmaydi)', () => {
    const r = sourceRect(1000, 500, 200, { zoom: 1, dx: 10_000, dy: -10_000 });
    expect(r.sx).toBeCloseTo(0);
    const l = sourceRect(1000, 500, 200, { zoom: 1, dx: -10_000, dy: 0 });
    expect(l.sx + l.size).toBeCloseTo(1000);
  });
  it('chegara hisoblari', () => {
    const { maxDx, maxDy } = layout(1000, 500, 200, 1);
    expect(maxDx).toBeCloseTo(100);
    expect(maxDy).toBeCloseTo(0);
    expect(clamp(5, 3)).toBe(3);
    expect(clamp(-5, 3)).toBe(-3);
  });
});
