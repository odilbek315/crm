import { expect, test } from '@playwright/test';
import { STATE } from './helpers';

test.use({ storageState: STATE });

test('Chat: umumiy real vaqt ulanishi ochiladi, bitta WebSocket', async ({ page }) => {
  const sockets: string[] = [];
  page.on('websocket', (ws) => sockets.push(ws.url()));
  await page.goto('/chat');
  await expect.poll(() => sockets.filter((u) => u.includes('/api/v1/chat/ws')).length).toBe(1);
  await expect(page.locator('[title="Ulanmoqda…"]')).toHaveCount(0, { timeout: 10_000 });
});
