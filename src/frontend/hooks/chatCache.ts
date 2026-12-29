/**
 * Chat keshi (TanStack Query, `msgKey`) uchun sof yordamchilar: har biri yangi massiv/obyekt qaytaradi (eski holat o'zgartirilmaydi),
 * o'zgarish bo'lmasa — o'sha massivning o'zini (keraksiz qayta chizishsiz).
 */
import type { ChatMessage, ChatPoll, ChatReaction } from './useChat';

type Raw = Partial<ChatMessage> & Pick<ChatMessage, 'id' | 'conversationId' | 'senderId'>;

/** Server (yoki eski kesh/WS) xabarini to'liq shaklga keltiradi: massivlar doim bor, yo'q maydonlar — standart qiymat. */
export function normalizeMessage(m: Raw): ChatMessage {
  return {
    ...m,
    body: m.body ?? '',
    replyTo: m.replyTo ?? null,
    createdAt: m.createdAt ?? new Date().toISOString(),
    editedAt: m.editedAt ?? null,
    deleted: !!m.deleted,
    kind: m.kind === 'poll' || m.kind === 'system' ? m.kind : 'text',
    system: m.kind === 'system' && m.system ? { type: m.system.type, users: Array.isArray(m.system.users) ? m.system.users : [], text: m.system.text ?? null, ref: m.system.ref ?? null } : null,
    reply: m.reply ?? null,
    attachments: Array.isArray(m.attachments) ? m.attachments : [],
    reactions: Array.isArray(m.reactions) ? m.reactions : [],
    poll: m.poll ?? null,
  };
}

/** Bitta xabarni almashtiradi (topilmasa — o'zgarishsiz). */
export function patchMessage(list: ChatMessage[] | undefined, id: number, fn: (m: ChatMessage) => ChatMessage): ChatMessage[] | undefined {
  if (!list) return list;
  const i = list.findIndex((m) => m.id === id);
  if (i < 0) return list;
  const next = fn(list[i]);
  if (next === list[i]) return list;
  const out = list.slice();
  out[i] = next;
  return out;
}

/** Yangi xabar: oxiriga qo'shiladi (allaqachon bo'lsa — o'zgarishsiz). Ro'yxat hali yuklanmagan bo'lsa ham yaratilmaydi. */
export function appendMessage(list: ChatMessage[] | undefined, m: ChatMessage): ChatMessage[] | undefined {
  if (!list || list.some((x) => x.id === m.id)) return list;
  return [...list, m];
}

/**
 * O'zimiz yuborgan xabar (POST javobi): ro'yxat bo'lmasa ham yaratiladi. WS `message.new` oldinroq kelgan bo'lsa,
 * undagi neytral so'rovnoma ko'rinishi POST javobidagi (muallifning) ko'rinishi bilan almashtiriladi.
 */
export function addOwnMessage(list: ChatMessage[] | undefined, m: ChatMessage): ChatMessage[] {
  const cur = list ?? [];
  const i = cur.findIndex((x) => x.id === m.id);
  if (i < 0) return [...cur, m];
  if (!m.poll) return cur;
  const out = cur.slice();
  out[i] = { ...cur[i], poll: m.poll };
  return out;
}

/**
 * Tahrirlangan xabar (WS `message.edited` yoki PATCH javobi). So'rovnoma ko'rinishi saqlanadi: WS'dagi neytral ko'rinish
 * (myVotes = [], natija yashirin) foydalanuvchining o'z ko'rinishini bosib ketmasin.
 */
export function applyEdited(list: ChatMessage[] | undefined, m: ChatMessage): ChatMessage[] | undefined {
  return patchMessage(list, m.id, (old) => ({ ...old, ...m, poll: old.poll ?? m.poll }));
}

/** O'chirilgan xabar: matni, fayllari, reaksiyalari, so'rovnomasi yo'qoladi; unga javob bergan xabarlardagi iqtibos "o'chirilgan" bo'ladi. */
export function markDeleted(list: ChatMessage[] | undefined, id: number): ChatMessage[] | undefined {
  if (!list) return list;
  let changed = false;
  const out = list.map((m) => {
    if (m.id === id) {
      changed = true;
      return { ...m, body: '', deleted: true, attachments: [], reactions: [], poll: null };
    }
    if (m.reply && m.reply.id === id && !m.reply.deleted) {
      changed = true;
      return { ...m, reply: { ...m.reply, deleted: true, snippet: '', attachments: 0 } };
    }
    return m;
  });
  return changed ? out : list;
}

export function setReactions(list: ChatMessage[] | undefined, id: number, reactions: ChatReaction[]): ChatMessage[] | undefined {
  return patchMessage(list, id, (m) => ({ ...m, reactions }));
}

export function setPoll(list: ChatMessage[] | undefined, id: number, poll: ChatPoll): ChatMessage[] | undefined {
  return patchMessage(list, id, (m) => (m.kind === 'poll' || m.poll ? { ...m, poll } : m));
}

/**
 * Reaksiyani yoqish/o'chirish (optimistik yangilanish uchun). Tartib serverdagidek: yangi emoji — oxirida,
 * oxirgi odam olib tashlasa — emoji ro'yxatdan chiqadi.
 */
export function toggleReaction(reactions: ChatReaction[], emoji: string, userId: string, active: boolean): ChatReaction[] {
  const i = reactions.findIndex((r) => r.emoji === emoji);
  if (active) {
    if (i < 0) return [...reactions, { emoji, userIds: [userId] }];
    if (reactions[i].userIds.includes(userId)) return reactions;
    const out = reactions.slice();
    out[i] = { ...reactions[i], userIds: [...reactions[i].userIds, userId] };
    return out;
  }
  if (i < 0 || !reactions[i].userIds.includes(userId)) return reactions;
  const left = reactions[i].userIds.filter((u) => u !== userId);
  return left.length === 0 ? reactions.filter((_, j) => j !== i) : reactions.map((r, j) => (j === i ? { ...r, userIds: left } : r));
}

/** Foydalanuvchi shu emoji bilan reaksiya qo'yganmi. */
export const hasReacted = (reactions: ChatReaction[], emoji: string, userId: string | null) =>
  !!userId && reactions.some((r) => r.emoji === emoji && r.userIds.includes(userId));
