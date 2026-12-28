import { describe, expect, it } from 'vitest';
import { fileKind, formatBytes, messageSnippet, pollPercents, replySnippet, truncateMiddle } from './format';
import type { ChatAttachment, ChatMessage } from '../../frontend/hooks/useChat';
import { normalizeMessage } from '../../frontend/hooks/chatCache';

const tr = (k: string, p?: Record<string, string | number>) => (p ? `${k}:${JSON.stringify(p)}` : k);
const att = (o: Partial<ChatAttachment>): ChatAttachment => ({ id: 'a', kind: 'file', name: 'f.pdf', contentType: 'application/pdf', size: 1, width: null, height: null, hasThumb: false, ...o });
const msg = (o: Partial<ChatMessage>): ChatMessage => normalizeMessage({ id: 1, conversationId: 'c', senderId: 'u', ...o });

describe('formatBytes', () => {
  it('formats with 1024 base', () => {
    expect(formatBytes(0)).toBe('0 B');
    expect(formatBytes(1023)).toBe('1023 B');
    expect(formatBytes(1024)).toBe('1 KB');
    expect(formatBytes(1536)).toBe('1.5 KB');
    expect(formatBytes(25 * 1024 * 1024)).toBe('25 MB');
    expect(formatBytes(3.25 * 1024 ** 3)).toBe('3.3 GB');
    expect(formatBytes(-5)).toBe('0 B');
    expect(formatBytes(NaN)).toBe('0 B');
  });
  it('uses translated units', () => {
    expect(formatBytes(2048, ['Б', 'КБ', 'МБ', 'ГБ'])).toBe('2 КБ');
  });
});

describe('truncateMiddle', () => {
  it('keeps short names', () => expect(truncateMiddle('a.pdf')).toBe('a.pdf'));
  it('keeps the extension and fits the limit', () => {
    const out = truncateMiddle('juda-uzun-hisobot-nomi-2026-yil-dekabr.xlsx', 24);
    expect([...out].length).toBe(24);
    expect(out.endsWith('.xlsx')).toBe(true);
    expect(out).toContain('…');
    expect(out.startsWith('juda')).toBe(true);
  });
  it('does not split surrogate pairs', () => {
    const out = truncateMiddle('😀'.repeat(40), 10);
    expect([...out].length).toBe(10);
    expect(out).not.toMatch(/[\uD800-\uDBFF](?![\uDC00-\uDFFF])/);
  });
});

describe('fileKind', () => {
  it('detects by mime and extension', () => {
    expect(fileKind('x.pdf')).toBe('pdf');
    expect(fileKind('x.bin', 'application/pdf')).toBe('pdf');
    expect(fileKind('x.XLSX')).toBe('sheet');
    expect(fileKind('x.docx')).toBe('doc');
    expect(fileKind('x.zip')).toBe('archive');
    expect(fileKind('x', 'image/png')).toBe('image');
    expect(fileKind('noext')).toBe('other');
  });
});

describe('pollPercents', () => {
  it('single choice sums to exactly 100', () => {
    const p = pollPercents([1, 1, 1], 3, false);
    expect(p.reduce((a, b) => a + b, 0)).toBe(100);
    expect(p).toEqual([34, 33, 33]);
    expect(pollPercents([2, 1, 0], 3, false)).toEqual([67, 33, 0]);
  });
  it('zero voters gives zeros', () => {
    expect(pollPercents([0, 0], 0, false)).toEqual([0, 0]);
    expect(pollPercents([0, 0], 0, true)).toEqual([0, 0]);
  });
  it('multiple choice is relative to voters', () => {
    expect(pollPercents([2, 2, 1], 2, true)).toEqual([100, 100, 50]);
  });
  it('largest remainder tie goes to the earlier option', () => {
    expect(pollPercents([1, 1], 2, false)).toEqual([50, 50]);
    expect(pollPercents([1, 1, 1, 1, 1, 1, 1], 7, false).reduce((a, b) => a + b, 0)).toBe(100);
  });
});

describe('snippets', () => {
  it('message previews for the conversation list', () => {
    expect(messageSnippet(msg({ body: 'salom' }), tr)).toBe('salom');
    expect(messageSnippet(msg({ deleted: true }), tr)).toBe('ch.deleted');
    expect(messageSnippet(msg({ kind: 'poll', body: 'Qachon?' }), tr)).toBe('📊 Qachon?');
    expect(messageSnippet(msg({ attachments: [att({ kind: 'image' })] }), tr)).toBe('ch.preview.image');
    expect(messageSnippet(msg({ attachments: [att({ kind: 'image' }), att({ kind: 'image' })] }), tr)).toBe('ch.preview.images:{"n":2}');
    expect(messageSnippet(msg({ attachments: [att({ name: 'shartnoma.pdf' })] }), tr)).toBe('📎 shartnoma.pdf');
    expect(messageSnippet(msg({ body: 'izoh', attachments: [att({ kind: 'image' })] }), tr)).toBe('📷 izoh');
  });
  it('reply quote falls back by kind', () => {
    const r = { id: 5, senderId: 'u', snippet: '', deleted: false, kind: 'text' as const, attachments: 1 };
    expect(replySnippet({ ...r, deleted: true }, undefined, tr)).toBe('ch.reply.deleted');
    expect(replySnippet(r, undefined, tr)).toBe('ch.reply.attachment');
    expect(replySnippet({ ...r, images: 1 }, undefined, tr)).toBe('ch.preview.image');
    expect(replySnippet({ ...r, images: 1, snippet: 'izoh' }, undefined, tr)).toBe('📷 izoh');
    expect(replySnippet({ ...r, attachments: 2, images: 1, snippet: 'izoh' }, undefined, tr)).toBe('📎 izoh');
    expect(replySnippet(r, msg({ id: 5, attachments: [att({ kind: 'image' })] }), tr)).toBe('ch.preview.image');
    expect(replySnippet({ ...r, kind: 'poll', snippet: 'Savol', attachments: 0 }, undefined, tr)).toBe('📊 Savol');
    expect(replySnippet({ ...r, snippet: 'matn', attachments: 0 }, undefined, tr)).toBe('matn');
  });
});
