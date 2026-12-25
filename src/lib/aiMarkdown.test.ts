import { describe, expect, it } from 'vitest';
import { isInternalPath, parseAiInline, parseAiMarkdown } from './aiMarkdown';

describe('parseAiInline', () => {
  it('bold va ichki havola', () => {
    expect(parseAiInline('Salom **Ali** va [bitim](/deals/1).')).toEqual([
      { type: 'text', text: 'Salom ' },
      { type: 'bold', children: [{ type: 'text', text: 'Ali' }] },
      { type: 'text', text: ' va ' },
      { type: 'link', text: 'bitim', href: '/deals/1' },
      { type: 'text', text: '.' },
    ]);
  });

  it('tashqi URL oddiy matn bo\'ladi', () => {
    expect(parseAiInline('[bos](https://evil.example)')).toEqual([{ type: 'text', text: 'bos (https://evil.example)' }]);
    expect(parseAiInline('[x](//evil.example)')).toEqual([{ type: 'text', text: 'x (//evil.example)' }]);
    expect(parseAiInline('[x](javascript:alert(1))')[0].type).toBe('text');
  });

  it('HTML matn sifatida qoladi', () => {
    expect(parseAiInline('<img src=x onerror=alert(1)>')).toEqual([{ type: 'text', text: '<img src=x onerror=alert(1)>' }]);
  });

  it('yopilmagan ** o\'zgarmaydi', () => {
    expect(parseAiInline('2 ** 3')).toEqual([{ type: 'text', text: '2 ** 3' }]);
  });

  it('bold ichidagi havola', () => {
    expect(parseAiInline('**[Lid](/leads/5)**')).toEqual([{ type: 'bold', children: [{ type: 'link', text: 'Lid', href: '/leads/5' }] }]);
  });
});

describe('isInternalPath', () => {
  it.each([
    ['/tasks', true], ['/customers/abc?x=1', true], ['//x.com', false], ['/\\x.com', false], ['https://x.com', false], ['tasks', false],
  ])('%s → %s', (href, ok) => expect(isInternalPath(href)).toBe(ok));
});

describe('parseAiMarkdown', () => {
  it('paragraf, ro\'yxatlar va bo\'sh qatorlar', () => {
    const blocks = parseAiMarkdown('Bugun:\nikki ish\n\n- birinchi\n* ikkinchi\n\n1. bir\n2. ikki\n### Sarlavha');
    expect(blocks.map((b) => b.type)).toEqual(['p', 'ul', 'ol', 'h']);
    expect(blocks[0]).toEqual({ type: 'p', lines: [[{ type: 'text', text: 'Bugun:' }], [{ type: 'text', text: 'ikki ish' }]] });
    expect(blocks[1]).toEqual({ type: 'ul', items: [[{ type: 'text', text: 'birinchi' }], [{ type: 'text', text: 'ikkinchi' }]] });
    expect(blocks[2]).toMatchObject({ type: 'ol', start: 1 });
  });

  it('raqamli ro\'yxat boshlanish raqamini saqlaydi; CRLF', () => {
    const [b] = parseAiMarkdown('3. uch\r\n4. to\'rt');
    expect(b).toMatchObject({ type: 'ol', start: 3 });
  });

  it('bo\'sh matn', () => {
    expect(parseAiMarkdown('')).toEqual([]);
  });
});
