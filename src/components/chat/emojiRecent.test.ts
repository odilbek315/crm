import { describe, expect, it } from 'vitest';
import { parseRecent, pushRecent } from './emojiRecent';

describe('recent emojis', () => {
  it('moves to front without duplicates and caps', () => {
    expect(pushRecent(['😀', '👍'], '👍')).toEqual(['👍', '😀']);
    expect(pushRecent(['a', 'b', 'c'], 'd', 3)).toEqual(['d', 'a', 'b']);
  });
  it('parses defensively', () => {
    expect(parseRecent(null)).toEqual([]);
    expect(parseRecent('not json')).toEqual([]);
    expect(parseRecent('{"a":1}')).toEqual([]);
    expect(parseRecent(JSON.stringify(['😀', 5, '', 'x'.repeat(100), '👍']))).toEqual(['😀', '👍']);
  });
});
