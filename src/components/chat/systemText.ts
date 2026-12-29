/** Tizim xabari matni ("Ali guruhga qo'shdi: Vali, Sami"). Sof funksiya (birlik testlari: systemText.test.ts). */
import type { ChatMessage, SystemEvent } from '../../frontend/hooks/useChat';

type T = (k: string, p?: Record<string, string | number>) => string;
export interface NameCtx { nameOf: (id: string) => string; myId: string | null }

/** Ism (o'zim bo'lsam — "Siz"). */
const who = (id: string, ctx: NameCtx, tr: T) => (id === ctx.myId ? tr('ch.sys.you') : ctx.nameOf(id));

/** Ro'yxat: 3 tagacha ism, qolgani "+N". */
export function namesList(ids: string[], ctx: NameCtx, tr: T): string {
  const names = ids.slice(0, 3).map((id) => who(id, ctx, tr));
  return ids.length > 3 ? `${names.join(', ')} ${tr('ch.sys.more', { n: ids.length - 3 })}` : names.join(', ');
}

export function systemText(e: SystemEvent, senderId: string, ctx: NameCtx, tr: T): string {
  // Harakat qiluvchi doim ism bilan (o'zim bo'lsam ham): "Siz ... yaratdi" o'zbek/rus tilida noto'g'ri qo'shimcha bo'lardi
  const actor = ctx.nameOf(senderId);
  const users = namesList(e.users, ctx, tr);
  switch (e.type) {
    case 'created': return tr('ch.sys.created', { actor });
    case 'added': return tr('ch.sys.added', { actor, users });
    case 'removed': return tr('ch.sys.removed', { actor, users });
    case 'left': return e.users.length > 0 ? `${tr('ch.sys.left', { actor })} ${tr('ch.sys.nowAdmin', { users })}` : tr('ch.sys.left', { actor });
    case 'joined': return tr('ch.sys.joined', { actor });
    case 'admin': return tr('ch.sys.admin', { actor, users });
    case 'unadmin': return tr('ch.sys.unadmin', { actor, users });
    case 'promoted': return tr('ch.sys.nowAdmin', { users });
    case 'title': return tr('ch.sys.title', { actor, text: e.text ?? '' });
    case 'description': return tr('ch.sys.description', { actor });
    case 'photo': return tr('ch.sys.photo', { actor });
    case 'photo_removed': return tr('ch.sys.photoRemoved', { actor });
    case 'settings': return tr('ch.sys.settings', { actor });
    case 'archived': return tr('ch.sys.archived', { actor });
    case 'unarchived': return tr('ch.sys.unarchived', { actor });
    case 'pinned': return tr('ch.sys.pinned', { actor });
    default: return tr('ch.sys.unknown');
  }
}

/** Xabar tizim xabari bo'lsa — uning matni, aks holda null. */
export function systemSnippet(m: Pick<ChatMessage, 'kind' | 'system' | 'senderId'>, ctx: NameCtx, tr: T): string | null {
  if (m.kind !== 'system') return null;
  return m.system ? systemText(m.system, m.senderId, ctx, tr) : tr('ch.sys.unknown');
}
