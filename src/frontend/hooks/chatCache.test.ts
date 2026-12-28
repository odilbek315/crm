import { describe, expect, it } from 'vitest';
import { addOwnMessage, appendMessage, applyEdited, hasReacted, markDeleted, normalizeMessage, patchMessage, setPoll, setReactions, toggleReaction } from './chatCache';
import type { ChatMessage, ChatPoll } from './useChat';

const m = (id: number, o: Partial<ChatMessage> = {}): ChatMessage => normalizeMessage({ id, conversationId: 'c', senderId: 'u1', body: `m${id}`, createdAt: '2026-12-28T10:00:00Z', ...o });
const poll = (o: Partial<ChatPoll> = {}): ChatPoll => ({ kind: 'poll', anonymous: false, multiple: false, options: [{ text: 'A', votes: null, voters: null }, { text: 'B', votes: null, voters: null }], totalVoters: null, myVotes: [], correctOption: null, explanation: null, closesAt: null, closed: false, ...o });

describe('normalizeMessage', () => {
  it('fills defaults for old server responses', () => {
    const x = normalizeMessage({ id: 1, conversationId: 'c', senderId: 'u', body: 'hi' } as never);
    expect(x).toMatchObject({ kind: 'text', attachments: [], reactions: [], poll: null, reply: null, deleted: false, editedAt: null });
  });
});

describe('cache patches are immutable', () => {
  it('patchMessage returns same array when nothing changes', () => {
    const list = [m(1), m(2)];
    expect(patchMessage(list, 9, (x) => ({ ...x, body: 'z' }))).toBe(list);
    expect(patchMessage(list, 1, (x) => x)).toBe(list);
    const out = patchMessage(list, 2, (x) => ({ ...x, body: 'z' }))!;
    expect(out).not.toBe(list);
    expect(out[0]).toBe(list[0]);
    expect(list[1].body).toBe('m2');
    expect(patchMessage(undefined, 1, (x) => x)).toBeUndefined();
  });
  it('appendMessage dedupes and does not create a list', () => {
    const list = [m(1)];
    expect(appendMessage(list, m(1))).toBe(list);
    expect(appendMessage(list, m(2))!.map((x) => x.id)).toEqual([1, 2]);
    expect(appendMessage(undefined, m(2))).toBeUndefined();
  });
  it('addOwnMessage replaces a neutral WS poll view with the author view', () => {
    const neutral = m(3, { kind: 'poll', poll: poll() });
    const mine = m(3, { kind: 'poll', poll: poll({ totalVoters: 0, options: [{ text: 'A', votes: 0, voters: [] }, { text: 'B', votes: 0, voters: [] }] }) });
    const out = addOwnMessage([neutral], mine);
    expect(out[0].poll!.totalVoters).toBe(0);
    expect(neutral.poll!.totalVoters).toBeNull();
    expect(addOwnMessage(undefined, m(4)).map((x) => x.id)).toEqual([4]);
  });
  it('applyEdited keeps the viewer poll view and updates body', () => {
    const mine = poll({ myVotes: [1] });
    const list = [m(1, { kind: 'poll', poll: mine })];
    const out = applyEdited(list, m(1, { kind: 'poll', body: 'new', editedAt: '2026-12-28T11:00:00Z', poll: poll() }))!;
    expect(out[0].poll).toBe(mine);
    expect(out[0].body).toBe('new');
  });
  it('markDeleted clears content and marks reply quotes', () => {
    const list = [m(1, { reactions: [{ emoji: '👍', userIds: ['u2'] }] }), m(2, { replyTo: 1, reply: { id: 1, senderId: 'u1', snippet: 'm1', deleted: false, kind: 'text', attachments: 0 } }), m(3)];
    const out = markDeleted(list, 1)!;
    expect(out[0]).toMatchObject({ deleted: true, body: '', reactions: [], attachments: [], poll: null });
    expect(out[1].reply).toMatchObject({ deleted: true, snippet: '' });
    expect(out[2]).toBe(list[2]);
    expect(list[0].deleted).toBe(false);
    expect(markDeleted(list, 99)).toBe(list);
  });
  it('setReactions / setPoll', () => {
    const list = [m(1), m(2, { kind: 'poll', poll: poll() })];
    expect(setReactions(list, 1, [{ emoji: '❤️', userIds: ['u1'] }])![0].reactions).toHaveLength(1);
    const p = poll({ closed: true });
    expect(setPoll(list, 2, p)![1].poll).toBe(p);
    expect(setPoll(list, 1, p)).toBe(list); // matnli xabarga so'rovnoma yozilmaydi
  });
});

describe('toggleReaction', () => {
  it('adds a new emoji at the end', () => {
    expect(toggleReaction([{ emoji: '👍', userIds: ['a'] }], '❤️', 'me', true)).toEqual([{ emoji: '👍', userIds: ['a'] }, { emoji: '❤️', userIds: ['me'] }]);
  });
  it('adds me to an existing emoji, idempotent', () => {
    const r = [{ emoji: '👍', userIds: ['a'] }];
    const out = toggleReaction(r, '👍', 'me', true);
    expect(out[0].userIds).toEqual(['a', 'me']);
    expect(toggleReaction(out, '👍', 'me', true)).toBe(out);
    expect(r[0].userIds).toEqual(['a']);
  });
  it('removes me and drops empty emojis', () => {
    const r = [{ emoji: '👍', userIds: ['a', 'me'] }, { emoji: '😂', userIds: ['me'] }];
    expect(toggleReaction(r, '👍', 'me', false)).toEqual([{ emoji: '👍', userIds: ['a'] }, { emoji: '😂', userIds: ['me'] }]);
    expect(toggleReaction(r, '😂', 'me', false)).toEqual([{ emoji: '👍', userIds: ['a', 'me'] }]);
    expect(toggleReaction(r, '🙏', 'me', false)).toBe(r);
    expect(hasReacted(r, '😂', 'me')).toBe(true);
    expect(hasReacted(r, '😂', null)).toBe(false);
  });
});
