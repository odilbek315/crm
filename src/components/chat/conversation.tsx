import type { ChatConversation } from '../../frontend/hooks/useChat';
import { usePeople } from '../../frontend/hooks/usePersonName';
import { Avatar } from '../Avatar';

type T = (k: string, p?: Record<string, string | number>) => string;

/** Suhbat rasmi: shaxsiy suhbatda — suhbatdoshning profil rasmi, guruhda — nomining bosh harflari. */
export function ConvAvatar({ c, myId, title, size = 40 }: { c: ChatConversation; myId: string | null; title: string; size?: number }) {
  const people = usePeople();
  const other = c.kind === 'direct' ? c.members.find((m) => m.userId !== myId)?.userId : undefined;
  return <Avatar userId={other ?? c.id} name={c.formerPeer ?? title} avatarV={other ? people(other)?.avatarV : null} size={size} />;
}

export function titleOf(c: ChatConversation, myId: string | null, tr: T) {
  if (c.kind === 'group') return c.title ?? tr('ch.group');
  const peer = c.members.find((m) => m.userId !== myId)?.name;
  if (peer) return peer;
  if (!isFormerDirect(c, myId)) return tr('ch.chat');
  return c.formerPeer ? tr('ch.formerNamed', { name: c.formerPeer }) : tr('ch.former');
}

/** Shaxsiy suhbatning ikkinchi tomoni korxonadan chiqqan: suhbat faqat tarix (yozib bo'lmaydi; qaytsa yangi suhbat ochiladi). */
export function isFormerDirect(c: ChatConversation, myId: string | null) {
  return c.kind === 'direct' && !c.members.some((m) => m.userId !== myId);
}
