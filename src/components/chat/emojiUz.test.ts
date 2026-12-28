import { describe, expect, it } from 'vitest';
import fs from 'node:fs';
import path from 'node:path';
import type { EmojiData } from 'frimousse';
import { uzbekEmojiData, UZ_EMOJI_KEYS } from './emojiUz';

type Raw = { emoji: string; label: string; tags?: string[]; group?: number; skins?: { emoji: string }[] };
const raw = (loc: string): Raw[] =>
  JSON.parse(fs.readFileSync(path.resolve(__dirname, `../../../node_modules/emojibase-data/${loc}/data.json`), 'utf8'));
const toData = (loc: string): EmojiData => ({
  locale: loc,
  emojis: raw(loc).filter((e) => e.group !== undefined).map((e) => ({ emoji: e.emoji, label: e.label, tags: e.tags ?? [], category: e.group!, version: 1 })),
  categories: [0, 1, 3, 4, 5, 6, 7, 8, 9].map((i) => ({ index: i, label: `g${i}` })),
  skinTones: { light: 'l', 'medium-light': 'ml', medium: 'm', 'medium-dark': 'md', dark: 'd' },
});
const strip = (s: string) => s.replace(/\uFE0F/g, '');

// Kutubxona qidiruvining o'zi (frimousse): nom yoki kalit so'z ichida bo'lsa topiladi
const search = (d: EmojiData, q: string) => {
  const s = q.toLowerCase().trim();
  return d.emojis.filter((e) => e.label.toLowerCase().includes(s) || e.tags.some((t) => t.toLowerCase().includes(s))).map((e) => strip(e.emoji));
};

describe("emoji tanlagich: o'zbekcha ma'lumot", () => {
  const en = toData('en');
  const ru = toData('ru');
  const uz = uzbekEmojiData(en, ru, false);
  const cyr = uzbekEmojiData(en, ru, true);

  it("lug'atdagi har bir emoji Emojibase'da bor (xato yozilgan emoji yo'q)", () => {
    const known = new Set(raw('en').map((e) => strip(e.emoji)));
    const missing = UZ_EMOJI_KEYS.filter((k) => !known.has(k));
    expect(missing).toEqual([]);
    expect(UZ_EMOJI_KEYS.length).toBeGreaterThan(300);
  });

  it("o'zbekcha so'z bilan topiladi (UAT AA14: \"kul\")", () => {
    expect(search(uz, 'kul')).toEqual(expect.arrayContaining(['😀', '😂', '🤣']));
    expect(search(uz, 'rahmat')).toContain('🙏');
    expect(search(uz, 'yurak')).toContain(strip('❤️'));
    expect(search(uz, 'tabrik')).toContain('🎉');
  });

  it('tutuq belgisining har xil yozilishi bilan topiladi', () => {
    for (const q of ["ko'z", 'koʻz', 'ko‘z', 'ko’z', 'koz']) expect(search(uz, q)).toContain('👀');
  });

  it('kirill yozuvida ham topiladi, ЎЗ interfeysida nomlar kirillcha', () => {
    expect(search(uz, 'кул')).toContain('😀');
    expect(search(cyr, 'кулгичлар'.slice(0, 3))).toContain('😀');
    expect(cyr.emojis.find((e) => e.emoji === '😀')?.label).toBe('кулаётган юз');
    expect(cyr.categories.find((c) => c.index === 0)?.label).toBe('Кулгичлар ва ҳис-туйғулар');
  });

  it('inglizcha va ruscha so\'zlar ham ishlaydi; bo\'lim nomlari o\'zbekcha', () => {
    expect(search(uz, 'smile')).toContain('😀');
    expect(search(uz, 'улыб')).toContain('😀');
    expect(uz.categories.find((c) => c.index === 0)?.label).toBe("Kulgichlar va his-tuyg'ular");
    expect(uz.emojis.find((e) => e.emoji === '😀')?.label).toBe('kulayotgan yuz');
    expect(uz.locale).toBe('uz');
  });

  it("ruscha ma'lumot yuklanmasa ham ishlaydi", () => {
    const only = uzbekEmojiData(en, null, false);
    expect(search(only, 'kul')).toContain('😀');
    expect(only.emojis.length).toBe(en.emojis.length);
  });
});
