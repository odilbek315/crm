import { describe, expect, it } from 'vitest';
import { gridSpans } from './MessageAttachments';

describe("rasm to'ri (UAT AA1: bo'sh katak qolmasin)", () => {
  it.each([2, 3, 4, 5, 6, 7, 8, 9, 10])('%i ta rasm — har bir qator to\'la', (n) => {
    const spans = gridSpans(n);
    expect(spans).toHaveLength(n);
    let row = 0;
    for (const s of spans) { row += s; expect(row).toBeLessThanOrEqual(6); if (row === 6) row = 0; }
    expect(row).toBe(0);
  });
});
