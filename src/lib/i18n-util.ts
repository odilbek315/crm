import { formatDate, formatDateTime } from './locale';

/** Server qiymatini (masalan, status) tarjima qiladi; kalit topilmasa — qiymatning o'zi. */
export function tv(t: (k: string, p?: Record<string, string | number>) => string, prefix: string, value: string | null | undefined): string {
  if (!value) return '';
  const r = t(prefix + value);
  return r === prefix + value ? value : r;
}

/** Audit amali kodi ("customer.owner_changed") → "Mijoz: mas'ul o'zgardi". Noma'lum qism o'zicha qoladi. */
export function actionLabel(t: (k: string, p?: Record<string, string | number>) => string, action: string): string {
  const [entity, verb] = action.split('.');
  if (!verb) return action.replace(/_/g, ' ');
  return `${tv(t, 'act.e.', entity)}: ${tv(t, 'act.v.', verb)}`;
}

/** Amal turi — rang va belgi tanlash uchun. */
export function actionTone(action: string): 'create' | 'update' | 'delete' | 'other' {
  if (/(created|joined|invited)$/.test(action)) return 'create';
  if (/(updated|changed|paid|decided|reordered|set|converted)$/.test(action)) return 'update';
  if (/(deleted|archived|removed|left)$/.test(action)) return 'delete';
  return 'other';
}

type T = (k: string, p?: Record<string, string | number>) => string;
const UUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;
const SYSTEM_ROLE = /^0{8}-0{4}-0{4}-0{4}-0{10}(a[1-6])$/i;

const snakeOf = (key: string) => key.replace(/([a-z0-9])([A-Z])/g, '$1_$2').toLowerCase();
/** Ruxsat kodi: "customers.read" → "mijozlar — ko'rish". */
const PERM = /^([a-z_]+)\.(read|write|delete|decide|manage|invite|use|transfer|settings|billing)$/;
export function permLabel(t: T, code: string): string {
  const m = PERM.exec(code);
  return m ? `${tv(t, 'chg.v.', m[1])} — ${tv(t, 'perm.v.', m[2])}` : code;
}
/** Foydalanuvchiga ma'nosiz texnik identifikatorlar (tafsilotda ko'rsatilmaydi). */
const HIDDEN_KEYS = new Set(['key_id', 'invite_id', 'entity_id', 'external_id', 'secrets_changed']);
const ISO_DT = /^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}/;

/** "dueDate" / "due_date" → "Muddat" (f.* lug'ati); noma'lum bo'lsa "due date". Ruxsat kodi — ruxsat nomi. */
export function fieldLabel(t: T, key: string): string {
  if (PERM.test(key)) return permLabel(t, key);
  const snake = snakeOf(key);
  const r = tv(t, 'f.', snake);
  return r === snake ? snake.replace(/_id$/, '').replace(/_/g, ' ') : r;
}

/**
 * Audit yozuvi tafsiloti (JSON) → odam o'qiydigan qisqa matn. Ichki ID'lar ko'rsatilmaydi (odam nomi yoki tizim roli
 * ma'lum bo'lsa — nomi). Misol: {"fields":["title","priority"]} → "Maydonlar: Sarlavha, Muhimlik";
 * {"from":"Muzokara","to":"Yutildi"} → "Muzokara → Yutildi".
 */
/** Qiymati tizim kodi bo'lgan kalitlar (tarjima qilinadi); `from`/`to` — bosqich yoki holat o'tishi. */
const ENUM_KEYS = new Set(['from', 'to', 'status', 'statuses', 'kind', 'type', 'outcome', 'priority', 'direction', 'mode', 'ai_chat_mode', 'aiChatMode',
  'stage', 'source', 'plan', 'scopes', 'permissions', 'channel', 'entity', 'resource', 'scope', 'action', 'trigger', 'event', 'events', 'currency', 'role', 'state', 'reason', 'config']);

const PRODUCT_STATUS: Record<string, string> = { 'In Stock': 'wh.in', 'Low Stock': 'wh.low', 'Out of Stock': 'wh.out' };
/** Holat qiymati joriy tilda: har bo'limning o'z tarjimasi (mijoz, lid, vazifa, faktura, mahsulot) ishlatiladi. */
export function statusLabel(t: T, v: string): string {
  if (PRODUCT_STATUS[v]) return t(PRODUCT_STATUS[v]);
  for (const prefix of ['chg.v.', 'cs.', 'ls.', 'tk.st.', 'fn.st.']) {
    const r = tv(t, prefix, v);
    if (r !== v) return r;
  }
  return v;
}

/** Bitta o'zgarish qiymati odam o'qiydigan ko'rinishda (holatlar tarjimada, vaqt formatda, UUID → ism yoki yashirin). */
export function changeValue(t: T, v: unknown, key?: string, person?: (id: string) => string | undefined): string | null {
  // Massiv elementlari ota kalit bilan baholanadi (masalan, statuses: ["won","lost"])
  if (v === null || v === undefined || v === '') return null;
  if (v === true) return '';
  if (v === false) return t('chg.v.false');
  if (typeof v === 'string') {
    const role = SYSTEM_ROLE.exec(v);
    if (role) return t(`chg.role.${role[1].toLowerCase()}`);
    if (UUID.test(v)) return person?.(v) ?? null;
    if (key === 'tool') return tv(t, 'ai.tool.', v);
    // Faqat holat/tur kabi tizim qiymatlari tarjima qilinadi; foydalanuvchi kiritgan matn (nom, izoh) o'zgarishsiz
    if (ISO_DT.test(v)) return formatDateTime(v);
    if (key === 'status') return statusLabel(t, v);
    if (key === 'priority') { const r = tv(t, 'tk.pr.', v); if (r !== v) return r; }
    if (key && (ENUM_KEYS.has(key) || key.includes('.'))) {
      const tr = tv(t, 'chg.v.', v);
      return tr === v && PERM.test(v) ? permLabel(t, v) : dataLabel(t, tr);
    }
    return v;
  }
  if (typeof v === 'number') return v.toLocaleString();
  if (Array.isArray(v)) return v.map((x) => changeValue(t, x, key, person)).filter((x): x is string => !!x).join(', ') || null;
  if (typeof v === 'object') return describeChanges(t, v, person) || null;
  return String(v);
}

export function describeChanges(t: T, data: unknown, person?: (id: string) => string | undefined): string {
  if (data === null || data === undefined) return '';
  if (typeof data !== 'object') return String(data);
  if (Array.isArray(data)) return data.map((x) => describeChanges(t, x, person)).filter(Boolean).join(', ');
  const value = (v: unknown, key?: string) => changeValue(t, v, key, person);
  const o = data as Record<string, unknown>;
  const parts: string[] = [];
  if (Array.isArray(o.fields) && o.fields.length) parts.push(t('chg.fields', { list: o.fields.map((f) => fieldLabel(t, String(f))).join(', ') }));
  if ('from' in o || 'to' in o) {
    const [from, to] = [value(o.from, 'from'), value(o.to, 'to')];
    if (from || to) parts.push(`${from || '—'} → ${to || '—'}`);
  }
  for (const [k, v] of Object.entries(o)) {
    if (k === 'fields' || k === 'from' || k === 'to' || HIDDEN_KEYS.has(snakeOf(k))) continue;
    const s = value(v, k);
    if (s === null) continue;
    parts.push(s === '' ? fieldLabel(t, k) : `${fieldLabel(t, k)}: ${s}`);
  }
  return parts.join(' · ');
}

/**
 * Korxonaga avtomatik yaratiladigan standart nomlar (voronka, bosqichlar, yo'qotish sabablari) — joriy tilda.
 * Foydalanuvchi nomni o'zgartirsa, u o'zgarishsiz ko'rsatiladi (faqat aynan standart nom tarjima qilinadi).
 */
export function dataLabel(t: T, name: string | null | undefined): string {
  return name ? tv(t, 'dflt.', name) : '';
}

const ROLE_KEY: Record<string, string> = { owner: 'a1', admin: 'a2', manager: 'a3', sales: 'a4', accountant: 'a5', viewer: 'a6' };
/** Tizim roli kaliti ("manager") bo'yicha joriy tilda; maxsus rol (kalitsiz) — o'z nomi bilan. */
export function roleKeyLabel(t: T, key: string | null | undefined, name: string): string {
  const s = key ? ROLE_KEY[key] : undefined;
  return s ? t(`chg.role.${s}`) : name;
}

/** Tizim rollari (ID bo'yicha) joriy tilda; maxsus rollar — o'z nomi bilan. */
export function roleLabel(t: T, id: string | null | undefined, name: string): string {
  const m = id ? SYSTEM_ROLE.exec(id) : null;
  return m ? t(`chg.role.${m[1].toLowerCase()}`) : name;
}

/**
 * CSV eksport qiymati odam o'qiydigan ko'rinishda: holatlar joriy tilda, sana kk.oo.yyyy, vaqt kk.oo.yyyy, ss:dd.
 * (Hisob-faktura holati: muddati o'tmagan to'lanmagan — "To'lanmagan".)
 */
export function csvValue(t: T, route: string) {
  return (column: string, v: unknown): unknown => {
    if (typeof v !== 'string' || v === '') return v;
    if (/^\d{4}-\d{2}-\d{2}$/.test(v)) return formatDate(v);
    if (ISO_DT.test(v)) return formatDateTime(v);
    if (column === 'status') {
      if (route === 'invoices') return tv(t, 'fn.st.', ['Paid', 'Overdue', 'Cancelled'].includes(v) ? v : 'Unpaid');
      return statusLabel(t, v);
    }
    if (column === 'outcome' || column === 'vatMode') return tv(t, 'chg.v.', v);
    if (column === 'stage') return dataLabel(t, v);
    return v;
  };
}
