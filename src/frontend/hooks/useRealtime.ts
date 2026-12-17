import { useEffect, useRef, useState } from 'react';
import { realtime, type RealtimeEvent } from '../../lib/realtime';

/** Real vaqt hodisalariga obuna (umumiy ulanish). Handler har renderda yangilansa ham qayta ulanmaydi. */
export function useRealtime(orgId: string | null, handler: (e: RealtimeEvent) => void, enabled = true): boolean {
  const ref = useRef(handler);
  ref.current = handler;
  const [connected, setConnected] = useState(realtime.connected);
  useEffect(() => realtime.onState(setConnected), []);
  useEffect(() => {
    if (!orgId || !enabled) return;
    return realtime.subscribe(orgId, (e) => ref.current(e));
  }, [orgId, enabled]);
  return enabled && !!orgId && connected;
}
