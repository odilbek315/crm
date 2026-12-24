import { useEffect, useRef } from 'react';
import { useSearchParams } from 'react-router-dom';

/** `?new=1` (masalan, global qidiruvdagi "Yangi mijoz") — yaratish oynasini darhol ochadi va parametrni olib tashlaydi. */
export function useNewParam(open: () => void, enabled = true) {
  const [params, setParams] = useSearchParams();
  const openRef = useRef(open);
  useEffect(() => { openRef.current = open; });
  const want = params.get('new') === '1';
  useEffect(() => {
    if (!want || !enabled) return;
    openRef.current();
    setParams((p) => { const n = new URLSearchParams(p); n.delete('new'); return n; }, { replace: true });
  }, [want, enabled, setParams]);
}
