import { describe, expect, it } from 'vitest';
import { chatGroupsEn } from '../../lib/i18n-chat-groups';
import { namesList, systemSnippet, systemText } from './systemText';
import { messageSnippet } from './format';
import type { SystemEvent } from '../../frontend/hooks/useChat';

const tr = (k: string, p?: Record<string, string | number>) =>
  (chatGroupsEn[k] ?? k).replace(/\{(\w+)\}/g, (_, n: string) => String(p?.[n] ?? `{${n}}`));
const names: Record<string, string> = { a: 'Ali', b: 'Bek', c: 'Sami', d: 'Dono', e: 'Eldor', me: 'Malika' };
const ctx = { myId: 'me', nameOf: (id: string) => names[id] ?? 'Colleague' };
const ev = (type: SystemEvent['type'], users: string[] = [], text: string | null = null): SystemEvent => ({ type, users, text, ref: null });

describe('systemText', () => {
  it('names the actor and the affected members', () => {
    expect(systemText(ev('added', ['b', 'c']), 'a', ctx, tr)).toBe('Ali added Bek, Sami');
    expect(systemText(ev('removed', ['me']), 'a', ctx, tr)).toBe('Ali removed You');
    expect(systemText(ev('title', [], 'Sotuv'), 'me', ctx, tr)).toBe('Malika renamed the group to "Sotuv"'); // harakat qiluvchi — doim ism
  });
  it('mentions the new admin when the last admin leaves', () => {
    expect(systemText(ev('left', ['b']), 'a', ctx, tr)).toBe('Ali left the group. Bek is now an admin');
    expect(systemText(ev('left'), 'a', ctx, tr)).toBe('Ali left the group.');
    expect(systemText(ev('promoted', ['c']), 'a', ctx, tr)).toBe('Sami is now an admin');
  });
  it('shortens long member lists', () => {
    expect(namesList(['a', 'b', 'c', 'd', 'e'], ctx, tr)).toBe('Ali, Bek, Sami and 2 more');
  });
  it('falls back for unknown types and missing payloads', () => {
    expect(systemText({ ...ev('added'), type: 'zzz' as SystemEvent['type'] }, 'a', ctx, tr)).toBe('The group was updated');
    expect(systemSnippet({ kind: 'system', system: null, senderId: 'a' }, ctx, tr)).toBe('The group was updated');
    expect(systemSnippet({ kind: 'text', system: null, senderId: 'a' }, ctx, tr)).toBeNull();
  });
  it('is used for list previews', () => {
    const m = { deleted: false, kind: 'system' as const, body: '', attachments: [], system: ev('joined'), senderId: 'd' };
    expect(messageSnippet(m, tr, ctx)).toBe('Dono joined via the invite link');
  });
});
