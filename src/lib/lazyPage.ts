import { type ComponentType, type LazyExoticComponent, lazy } from 'react';

const KEY = 'crm.chunkReload';
const WINDOW_MS = 30_000;

/** Yangi versiya chiqqach eski varaq o'chirilgan bo'lak (chunk) faylini so'raganda brauzer beradigan xatolar. */
export function isChunkLoadError(e: unknown): boolean {
  const m = e instanceof Error ? `${e.name} ${e.message}` : String(e);
  return /Failed to fetch dynamically imported module|Importing a module script failed|error loading dynamically imported module|ChunkLoadError|Loading chunk \S+ failed/i.test(m);
}

/**
 * `React.lazy` + yangi versiyadan keyin himoya: eski varaqda bo'lak topilmasa sahifa bir marta o'zi qayta yuklanadi
 * (yangi index.html va bo'laklar olinadi). 30 soniya ichida yana xato bo'lsa — qayta yuklamaydi, xato ErrorBoundary'ga
 * chiqadi (cheksiz aylanish yo'q). UAT kuzatuvi: "Failed to fetch dynamically imported module" — bo'sh fon.
 */
export function lazyPage<P extends object>(factory: () => Promise<{ default: ComponentType<P> }>): LazyExoticComponent<ComponentType<P>> {
  return lazy(async () => {
    try {
      return await factory();
    } catch (e) {
      if (isChunkLoadError(e)) {
        let last = 0;
        try { last = Number(sessionStorage.getItem(KEY) ?? 0); } catch { /* sessionStorage yopiq */ }
        if (Date.now() - last > WINDOW_MS) {
          try { sessionStorage.setItem(KEY, String(Date.now())); } catch { /* sessionStorage yopiq */ }
          window.location.reload();
          return new Promise<never>(() => { /* sahifa qayta yuklanmoqda */ });
        }
      }
      throw e;
    }
  });
}
