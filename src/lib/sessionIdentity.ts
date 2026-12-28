/**
 * Varaq qaysi hisob (foydalanuvchi + faol korxona) nomidan ishlayotgani.
 *
 * Cookie butun brauzer uchun bitta: boshqa varaqda chiqib boshqa hisobga (yoki boshqa korxonaga) kirilsa, eski varaq
 * eski ism bilan, lekin yangi foydalanuvchi nomidan ishlab ketardi (UAT). Himoya uch qavat:
 * 1) har bir API so'rovida varaq kutgan foydalanuvchi/korxona yuboriladi — server mos kelmasa 409 `session_changed` qaytaradi;
 * 2) kirish/chiqish/korxona almashtirishda boshqa varaqlarga BroadcastChannel orqali xabar beriladi;
 * 3) varaqqa qaytilganda (`visibilitychange`) /auth/me qayta tekshiriladi.
 * Uchala holatda ham varaq to'liq yangilanadi: keshdagi eski foydalanuvchi ma'lumoti qolmaydi.
 */
export interface SessionIdentity { userId: string; orgId: string | null }

let current: SessionIdentity | null = null;

export const sessionIdentity = {
  get: () => current,
  set: (v: SessionIdentity | null) => { current = v; },
};

export const sameIdentity = (a: SessionIdentity | null, b: SessionIdentity | null) =>
  a === b || (!!a && !!b && a.userId === b.userId && a.orgId === b.orgId);

/** API so'roviga qo'shiladigan sarlavhalar (server: IdentityServiceExtensions.SessionUserHeader/SessionOrgHeader). */
export function identityHeaders(): Record<string, string> {
  if (!current) return {};
  return current.orgId ? { 'X-Session-User': current.userId, 'X-Session-Org': current.orgId } : { 'X-Session-User': current.userId };
}

/** WebSocket'ga sarlavha qo'yib bo'lmaydi — so'rov parametri sifatida. */
export function identityQuery(): string {
  if (!current) return '';
  const p = new URLSearchParams({ su: current.userId });
  if (current.orgId) p.set('so', current.orgId);
  return `?${p.toString()}`;
}

let reloading = false;
/** Hisob almashgan: varaqni bir marta to'liq yangilaymiz (takroriy chaqiriqlar e'tiborsiz). */
export function reloadForSessionChange() {
  if (reloading) return;
  reloading = true;
  window.location.reload();
}

const CHANNEL = 'crm-session';
type Announce = { identity: SessionIdentity | null };

/** Boshqa varaqlarga: bu varaqda hisob o'zgardi (null — chiqildi). */
export function announceSession(identity: SessionIdentity | null) {
  if (typeof BroadcastChannel === 'undefined') return;
  const bc = new BroadcastChannel(CHANNEL);
  bc.postMessage({ identity } satisfies Announce);
  bc.close();
}

/** Boshqa varaqdagi o'zgarishni tinglash. */
export function onSessionAnnounce(fn: (identity: SessionIdentity | null) => void): () => void {
  if (typeof BroadcastChannel === 'undefined') return () => {};
  const bc = new BroadcastChannel(CHANNEL);
  bc.onmessage = (e: MessageEvent<Announce>) => fn(e.data?.identity ?? null);
  return () => bc.close();
}
