import { afterEach, describe, expect, it } from 'vitest';
import { apiErrorMessage } from './api';

const err = (status: number, data?: unknown) => ({ response: { status, data } });
const setLang = (l: string | null) => {
  (globalThis as any).localStorage = { getItem: () => l };
};

describe('apiErrorMessage', () => {
  afterEach(() => { delete (globalThis as any).localStorage; });

  it('translates known codes into the current language', () => {
    setLang('ru');
    expect(apiErrorMessage(err(401, { title: "Email yoki parol noto'g'ri", code: 'invalid_credentials' }))).toBe('Неверный email или пароль. После нескольких неудачных попыток вход временно блокируется.');
    setLang('en');
    expect(apiErrorMessage(err(400, { title: 'x', code: 'invite_invalid' }))).toMatch(/invitation link is invalid/);
  });

  it('never shows the raw English 429 text', () => {
    setLang('uz');
    expect(apiErrorMessage(err(429, { title: 'Too Many Requests', status: 429 }), 'fallback')).toBe("Juda ko'p urinish. Birozdan so'ng qayta urinib ko'ring.");
  });

  it('uses Cyrillic for uz-Cyrl', () => {
    setLang('uz-Cyrl');
    expect(apiErrorMessage(err(409, { code: 'already_member' }))).toMatch(/^[\u0400-\u04FF]/);
  });

  it('keeps server title for unknown 4xx codes, falls back for 5xx', () => {
    setLang('uz');
    expect(apiErrorMessage(err(400, { title: 'Maxsus xabar', code: 'something_else' }))).toBe('Maxsus xabar');
    expect(apiErrorMessage(err(500, { title: 'An error occurred while processing your request.' }), 'Saqlab bo\'lmadi')).toBe("Saqlab bo'lmadi");
    expect(apiErrorMessage(err(502))).toBe('Serverda xatolik yuz berdi');
  });

  it('reports network errors', () => {
    expect(apiErrorMessage({ request: {} })).toMatch(/Server bilan aloqa/);
  });
});
