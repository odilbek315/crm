import { useSyncExternalStore } from 'react';

/**
 * AI yordamchi oynasi holati (ochiq/yopiq va joriy suhbat). Modul darajasidagi kichik store:
 * istalgan sahifa (masalan, AI markazi) oynani kerakli suhbat bilan ochishi mumkin.
 * Joriy suhbat localStorage'da foydalanuvchi + korxona kesimida saqlanadi — qayta ochilganda davom etadi.
 */
export interface AiChatState { open: boolean; conversationId: string | null }

let state: AiChatState = { open: false, conversationId: null };
let storageKey: string | null = null;
const listeners = new Set<() => void>();

function set(next: Partial<AiChatState>) {
  state = { ...state, ...next };
  if (next.conversationId !== undefined && storageKey) {
    try {
      if (next.conversationId) localStorage.setItem(storageKey, next.conversationId);
      else localStorage.removeItem(storageKey);
    } catch { /* saqlab bo'lmasa ham ishlayveradi */ }
  }
  listeners.forEach((l) => l());
}

export const aiChat = {
  get: (): AiChatState => state,
  subscribe(fn: () => void) { listeners.add(fn); return () => { listeners.delete(fn); }; },
  /** Oynani ochadi; `conversationId` berilsa (null — yangi suhbat) shu suhbatga o'tadi. */
  open(conversationId?: string | null) { set(conversationId === undefined ? { open: true } : { open: true, conversationId }); },
  close() { set({ open: false }); },
  toggle() { set({ open: !state.open }); },
  setConversation(conversationId: string | null) { set({ conversationId }); },
  /** Foydalanuvchi/korxona almashganda: shu kalit bo'yicha saqlangan suhbatni tiklaydi. */
  bind(key: string | null) {
    if (key === storageKey) return;
    storageKey = key;
    let saved: string | null = null;
    try { saved = key ? localStorage.getItem(key) : null; } catch { saved = null; }
    state = { ...state, conversationId: saved };
    listeners.forEach((l) => l());
  },
};

export function useAiChat(): AiChatState {
  return useSyncExternalStore(aiChat.subscribe, aiChat.get, aiChat.get);
}
