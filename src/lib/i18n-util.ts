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
