/** O'zbek lotin → kirill. Lug'atdagi lotin matnlardan kirill varianti avtomatik hosil qilinadi;
 *  noto'g'ri chiqqan joylar `uzCyrlOverrides` orqali qo'lda tuzatiladi. */
const APOS = "['‘’ʻʼ`]";
const KEEP = new Set(['CRM', 'AI', 'API', 'SKU', 'MFA', 'URL', 'ID', 'HR', 'PDF', 'KPI', 'BI', 'SDK', 'Gemini', 'Email', 'Telegram', 'Google', 'Authenticator', 'Authy', '1Password', 'Owner', 'Admin', 'Liquid', 'TOTP', 'otpauth', 'QR', 'SKU', 'OS', 'B2B', 'WebP', 'JPEG', 'PNG']);

const PAIRS: Array<[RegExp, string]> = [
  [new RegExp(`O${APOS}`, 'g'), 'Ў'], [new RegExp(`o${APOS}`, 'g'), 'ў'],
  [new RegExp(`G${APOS}`, 'g'), 'Ғ'], [new RegExp(`g${APOS}`, 'g'), 'ғ'],
  [/SH|Sh/g, 'Ш'], [/sh/g, 'ш'], [/CH|Ch/g, 'Ч'], [/ch/g, 'ч'],
  [/NG/g, 'НГ'], [/Ng/g, 'Нг'], [/ng/g, 'нг'],
  [/YO|Yo/g, 'Ё'], [/yo/g, 'ё'], [/YU|Yu/g, 'Ю'], [/yu/g, 'ю'], [/YA|Ya/g, 'Я'], [/ya/g, 'я'],
  [/YE|Ye/g, 'Е'], [/ye/g, 'е'],
];
const SINGLE: Record<string, string> = {
  a: 'а', b: 'б', d: 'д', e: 'е', f: 'ф', g: 'г', h: 'ҳ', i: 'и', j: 'ж', k: 'к', l: 'л', m: 'м', n: 'н', o: 'о',
  p: 'п', q: 'қ', r: 'р', s: 'с', t: 'т', u: 'у', v: 'в', x: 'х', y: 'й', z: 'з', c: 'к', w: 'в',
};

function word(w: string): string {
  if (KEEP.has(w) || (w.length > 1 && w === w.toUpperCase() && /^[A-Z]+$/.test(w))) return w;
  let s = w;
  for (const [re, to] of PAIRS) s = s.replace(re, to);
  let out = '';
  for (let i = 0; i < s.length; i++) {
    const ch = s[i];
    if (new RegExp(`^${APOS}$`).test(ch)) { out += 'ъ'; continue; } // tutuq belgisi: a'zo → азъо… (ъ)
    const lower = ch.toLowerCase();
    const m = SINGLE[lower];
    if (!m) { out += ch; continue; }
    let r = m;
    if (lower === 'e' && (i === 0 || !/[A-Za-z'‘’ʻʼ`А-Яа-яЎўҒғҚқҲҳ]/.test(s[i - 1]))) r = 'э'; // so'z boshida e → э
    out += ch === lower ? r : r.toUpperCase();
  }
  return out;
}

export function latinToCyrillicUz(text: string): string {
  // So'zlar: harf va tutuq belgilari; boshqa belgilar (raqam, tinish, {placeholder}) o'zgarmaydi
  return text.replace(/\{[^}]*\}|[A-Za-z‘’ʻʼ'`]+/g, (m) => (m.startsWith('{') ? m : word(m)));
}
