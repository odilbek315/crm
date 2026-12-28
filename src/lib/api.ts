import axios, { AxiosError, InternalAxiosRequestConfig } from 'axios';
import { latinToCyrillicUz } from './translit';
import { identityHeaders, reloadForSessionChange } from './sessionIdentity';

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

/** Kirish/chiqish va joriy hisobni o'qish — varaq kutgan hisob bilan tekshirilmaydi (aynan shular orqali yangilanadi). */
const IDENTITY_FREE = ['/auth/login', '/auth/register', '/auth/refresh', '/auth/logout', '/auth/csrf', '/auth/me'];

api.interceptors.request.use(async (config: InternalAxiosRequestConfig) => {
  if (!SAFE.has((config.method ?? 'get').toLowerCase())) {
    config.headers.set('X-CSRF-Token', await ensureCsrf());
  }
  if (!IDENTITY_FREE.some((p) => config.url?.startsWith(p))) {
    for (const [k, v] of Object.entries(identityHeaders())) config.headers.set(k, v);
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

    // Boshqa varaqda boshqa hisobga kirilgan: bu varaq eski hisob nomidan ishlamasin — to'liq yangilanadi
    if (status === 409 && (error.response?.data as { code?: unknown } | undefined)?.code === 'session_changed') {
      reloadForSessionChange();
      return Promise.reject(error);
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
  const status = e?.response?.status;
  const code = e?.response?.data?.code;
  // Ma'lum kodlar va 429 — har doim joriy tilda (server matni faqat o'zbekcha; 429 da ASP.NET inglizcha "Too Many Requests" qaytaradi)
  if (typeof code === 'string' && code in CODE) return errorText(code);
  if (status === 429) return errorText('login_throttled');
  const title = e?.response?.data?.title;
  if (typeof title === 'string' && title && status !== undefined && status < 500) return title;
  if (fallback) return fallback;
  return e?.response ? errorText('server') : e?.request ? errorText('network') : errorText('generic');
}

/** Faqat ma'lum kod bo'lsa tarjima qilingan matn (sahifa o'z xabarini tanlashi uchun), aks holda undefined. */
export function apiErrorCode(err: unknown): string | undefined {
  const code = (err as AxiosError<any>)?.response?.data?.code;
  return typeof code === 'string' ? code : undefined;
}

// Server xato kodlari → [uz, ru, en]. Kirill uz dan avtomatik.
const CODE: Record<string, [string, string, string]> = {
  rate_limited: ["Juda tez-tez so'rov yuborilyapti. Biroz kuting.", 'Слишком частые запросы. Немного подождите.', 'Too many requests. Please wait a moment.'],
  login_throttled: ["Juda ko'p urinish. Birozdan so'ng qayta urinib ko'ring.", 'Слишком много попыток. Повторите позже.', 'Too many attempts. Please try again later.'],
  invalid_input: ["Ma'lumotlar noto'g'ri. Maydonlarni tekshiring.", 'Неверные данные. Проверьте поля.', 'Invalid data. Please check the fields.'],
  invalid_link: ["Havola yaroqsiz yoki muddati tugagan", 'Ссылка недействительна или устарела', 'The link is invalid or has expired'],
  weak_password: ["Parol kamida 10 belgidan iborat bo'lishi kerak", 'Пароль должен содержать не менее 10 символов', 'Password must be at least 10 characters'],
  same_password: ['Yangi parol joriy paroldan farq qilishi kerak', 'Новый пароль должен отличаться от текущего', 'The new password must differ from the current one'],
  // Qulf haqida aniq aytilmaydi (hisob borligini oshkor qilmaslik uchun), lekin foydalanuvchi sababni taxmin qila oladi
  invalid_credentials: ["Email yoki parol noto'g'ri. Bir necha marta xato kiritilsa, hisob vaqtincha qulflanadi.", 'Неверный email или пароль. После нескольких неудачных попыток вход временно блокируется.', 'Incorrect email or password. After several failed attempts the account is temporarily locked.'],
  org_limit: ["Korxonalar soni chegarasi to'lgan", 'Лимит числа компаний исчерпан', 'The company limit has been reached'],
  registration_closed: ["Yangi korxona yaratish hozir yopiq", 'Создание новых компаний сейчас закрыто', 'Creating new companies is closed right now'],
  mfa_required: ['Ikki bosqichli kod kerak', 'Нужен код двухэтапной проверки', 'A two-step code is required'],
  mfa_invalid: ["Kod noto'g'ri", 'Неверный код', 'Incorrect code'],
  reauth_failed: ["Parol yoki kod noto'g'ri", 'Неверный пароль или код', 'Incorrect password or code'],
  invalid_email: ["Email manzili noto'g'ri", 'Неверный адрес email', 'Invalid email address'],
  invite_invalid: ["Taklif havolasi yaroqsiz yoki muddati tugagan. Administratordan yangi taklif so'rang.", 'Ссылка-приглашение недействительна или устарела. Попросите новое приглашение у администратора.', 'The invitation link is invalid or has expired. Ask the administrator for a new one.'],
  invite_email_mismatch: ["Taklif boshqa email uchun yuborilgan. Taklif kelgan email bilan tizimga kiring.", 'Приглашение отправлено на другой email. Войдите с адресом, на который пришло приглашение.', 'The invitation was sent to a different email. Sign in with the invited address.'],
  already_member: ["Siz bu korxonaga allaqachon a'zosiz", 'Вы уже состоите в этой организации', 'You are already a member of this organisation'],
  login_required: ["Bu email bilan hisob mavjud: avval tizimga kiring", 'Аккаунт с этим email уже существует: сначала войдите', 'An account with this email exists: please sign in first'],
  plan_limit: ["Korxona tarifida foydalanuvchilar soni to'lgan — administratorga murojaat qiling", 'Лимит пользователей тарифа исчерпан — обратитесь к администратору', "The plan's user limit is reached — contact the administrator"],
};

// i18n kontekstidan tashqarida (api qatlami): joriy til localStorage'dan
const ERR: Record<string, [string, string, string]> = {
  generic: ['Xatolik yuz berdi', 'Произошла ошибка', 'Something went wrong'],
  network: ["Server bilan aloqa yo'q. Internetni tekshiring.", 'Нет связи с сервером. Проверьте интернет.', 'Cannot reach the server. Check your connection.'],
  server: ['Serverda xatolik yuz berdi', 'Ошибка на сервере', 'Server error'],
};
function errorText(kind: string): string {
  const lang = typeof localStorage !== 'undefined' ? localStorage.getItem('crm-language') : null;
  const [uz, ru, en] = ERR[kind] ?? CODE[kind] ?? ERR.generic;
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
