import axios, { AxiosError, InternalAxiosRequestConfig } from 'axios';
import { latinToCyrillicUz } from './translit';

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

/** `listAll` chegarasi: shundan ko'p yozuv bo'lsa ro'yxat qisqartiriladi va sahifada ogohlantirish chiqadi. */
export const LIST_ALL_MAX = 1000;
type TruncListener = () => void;
const truncated = new Map<string, boolean>();
const truncListeners = new Set<TruncListener>();
/** Qaysi ro'yxat (yo'l bo'yicha) oxirgi yuklashda chegaraga yetib qisqartirilgani — `TruncatedNotice` uchun. */
export const listTruncation = {
  get: (path: string) => truncated.get(path) ?? false,
  subscribe: (fn: TruncListener) => { truncListeners.add(fn); return () => { truncListeners.delete(fn); }; },
};

/** Ro'yxat javobi: {items, nextCursor, meta?}. Eski sahifa kodi uchun massivga aylantiradi (kursor bo'yicha, ko'pi bilan LIST_ALL_MAX ta). */
export async function listAll<T = any>(path: string, params: Record<string, unknown> = {}): Promise<T[]> {
  const out: T[] = [];
  let cursor: string | null = null;
  const pageSize = 200;
  while (out.length < LIST_ALL_MAX) {
    const res: any = await api.get(path, { params: { limit: pageSize, ...params, ...(cursor ? { cursor } : {}) } });
    out.push(...res.data.items);
    cursor = res.data.nextCursor;
    if (!cursor) break;
  }
  const cut = !!cursor;
  if (truncated.get(path) !== cut) { truncated.set(path, cut); truncListeners.forEach((fn) => fn()); }
  return out;
}

/** Server xabari (title) yoki tarmoq/noma'lum xato uchun joriy tildagi umumiy matn. */
export function apiErrorMessage(err: unknown, fallback?: string): string {
  const e = err as AxiosError<any>;
  const title = e?.response?.data?.title;
  if (typeof title === 'string' && title) return title;
  if (fallback) return fallback;
  return e?.response ? errorText('server') : e?.request ? errorText('network') : errorText('generic');
}

// i18n kontekstidan tashqarida (api qatlami): joriy til localStorage'dan
const ERR: Record<string, [string, string, string]> = {
  generic: ['Xatolik yuz berdi', 'Произошла ошибка', 'Something went wrong'],
  network: ["Server bilan aloqa yo'q. Internetni tekshiring.", 'Нет связи с сервером. Проверьте интернет.', 'Cannot reach the server. Check your connection.'],
  server: ['Serverda xatolik yuz berdi', 'Ошибка на сервере', 'Server error'],
};
function errorText(kind: keyof typeof ERR): string {
  const lang = typeof localStorage !== 'undefined' ? localStorage.getItem('crm-language') : null;
  const [uz, ru, en] = ERR[kind];
  return lang === 'ru' ? ru : lang === 'en' ? en : lang === 'uz-Cyrl' ? latinToCyrillicUz(uz) : uz;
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
