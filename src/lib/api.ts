import axios, { AxiosError, InternalAxiosRequestConfig } from 'axios';

/**
 * API klienti. Tokenlar JavaScript'ga ko'rinmaydi: access/refresh HttpOnly cookie'larda.
 * Xavfli so'rovlarda X-CSRF-Token (double-submit) yuboriladi; Origin'ni brauzer o'zi qo'yadi.
 * 401 kelsa bir marta /auth/refresh bilan sessiya yangilanadi va so'rov takrorlanadi.
 */
export const api = axios.create({
  baseURL: '/api/v1',
  withCredentials: true,
});

let csrfToken: string | null = null;
let csrfPromise: Promise<string> | null = null;

async function ensureCsrf(): Promise<string> {
  if (csrfToken) return csrfToken;
  csrfPromise ??= axios
    .get('/api/v1/auth/csrf', { withCredentials: true })
    .then((r) => (csrfToken = r.data.token as string))
    .finally(() => (csrfPromise = null));
  return csrfPromise;
}

const SAFE = new Set(['get', 'head', 'options']);

api.interceptors.request.use(async (config: InternalAxiosRequestConfig) => {
  if (!SAFE.has((config.method ?? 'get').toLowerCase())) {
    config.headers.set('X-CSRF-Token', await ensureCsrf());
  }
  return config;
});

let refreshing: Promise<boolean> | null = null;

async function refreshSession(): Promise<boolean> {
  refreshing ??= (async () => {
    try {
      await axios.post('/api/v1/auth/refresh', null, {
        withCredentials: true,
        headers: { 'X-CSRF-Token': await ensureCsrf() },
      });
      return true;
    } catch {
      return false;
    } finally {
      setTimeout(() => (refreshing = null), 0);
    }
  })();
  return refreshing;
}

const AUTH_PATHS = ['/auth/login', '/auth/register', '/auth/refresh', '/auth/logout', '/auth/csrf'];

api.interceptors.response.use(
  (r) => r,
  async (error: AxiosError) => {
    const original = error.config as (InternalAxiosRequestConfig & { _retried?: boolean }) | undefined;
    const status = error.response?.status;
    const isAuthCall = AUTH_PATHS.some((p) => original?.url?.startsWith(p));

    // CSRF cookie eskirgan yoki almashgan bo'lsa: yangisini olib bir marta qayta urinamiz
    if (status === 403 && original && !original._retried && (error.response?.data as any)?.title?.includes('CSRF')) {
      original._retried = true;
      csrfToken = null;
      return api(original);
    }

    if (status === 401 && original && !original._retried && !isAuthCall) {
      original._retried = true;
      if (await refreshSession()) return api(original);
      window.dispatchEvent(new Event('auth:expired'));
    }
    return Promise.reject(error);
  },
);

/** Ro'yxat javobi: {items, nextCursor, meta?}. Eski sahifa kodi uchun massivga aylantiradi (kursor bo'yicha, ko'pi bilan 1000 ta). */
export async function listAll<T = any>(path: string, params: Record<string, unknown> = {}): Promise<T[]> {
  const out: T[] = [];
  let cursor: string | null = null;
  for (let i = 0; i < 5; i++) {
    const res: any = await api.get(path, { params: { limit: 200, ...params, ...(cursor ? { cursor } : {}) } });
    out.push(...res.data.items);
    cursor = res.data.nextCursor;
    if (!cursor) break;
  }
  return out;
}

export function apiErrorMessage(err: unknown, fallback = 'Xatolik yuz berdi'): string {
  const data = (err as AxiosError<any>)?.response?.data;
  return data?.title ?? fallback;
}

/**
 * So'rov tanasini faqat ruxsat etilgan maydonlar bilan qaytaradi (server noma'lum maydonni rad etadi),
 * bo'sh qatorlarni null qiladi (sana/ixtiyoriy maydonlar uchun).
 */
export function pick<T extends Record<string, any>>(obj: T, keys: string[]): Record<string, any> {
  const out: Record<string, any> = {};
  for (const k of keys) {
    if (!(k in obj) || obj[k] === undefined) continue;
    out[k] = obj[k] === '' ? null : obj[k];
  }
  return out;
}
