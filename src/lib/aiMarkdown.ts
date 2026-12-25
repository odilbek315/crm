/**
 * AI javoblaridagi minimal markdown: **qalin**, ro'yxatlar (`- `, `* `, `1. `), qator uzilishi va `[matn](/ichki/yo'l)` havolalar.
 * HTML ishlatilmaydi: matn tugunlar daraxtiga ajratiladi, React komponenti ularni xavfsiz chizadi.
 * Faqat `/` bilan boshlanadigan ichki yo'llar havola bo'ladi; boshqa URL oddiy matn bo'lib qoladi.
 */
export type AiInline =
  | { type: 'text'; text: string }
  | { type: 'bold'; children: AiInline[] }
  | { type: 'link'; text: string; href: string };

export type AiBlock =
  | { type: 'p'; lines: AiInline[][] }
  | { type: 'h'; inline: AiInline[] }
  | { type: 'ul'; items: AiInline[][] }
  | { type: 'ol'; start: number; items: AiInline[][] };

/** Ichki yo'l: `/` bilan boshlanadi, `//` yoki `/\` emas (boshqa saytga olib ketmasin), bo'sh joysiz. */
export function isInternalPath(href: string): boolean {
  return /^\/(?![/\\])[^\s\\]*$/.test(href);
}

const INLINE_SRC = /\*\*(.+?)\*\*|\[([^\]\n]+)\]\(([^)\s]+)\)/.source;

export function parseAiInline(text: string, allowBold = true): AiInline[] {
  const out: AiInline[] = [];
  const push = (t: string) => {
    if (!t) return;
    const last = out[out.length - 1];
    if (last?.type === 'text') last.text += t; else out.push({ type: 'text', text: t });
  };
  let pos = 0;
  // Har chaqiruvda yangi RegExp: rekursiya (qalin ichidagi havola) tashqi tsiklning lastIndex'ini buzmasin
  const re = new RegExp(INLINE_SRC, 'g');
  for (let m = re.exec(text); m; m = re.exec(text)) {
    push(text.slice(pos, m.index));
    if (m[1] !== undefined) {
      if (allowBold) out.push({ type: 'bold', children: parseAiInline(m[1], false) });
      else push(m[1]);
    } else {
      const [label, href] = [m[2], m[3]];
      if (isInternalPath(href)) out.push({ type: 'link', text: label, href });
      else push(label === href ? label : `${label} (${href})`);
    }
    pos = m.index + m[0].length;
  }
  push(text.slice(pos));
  return out;
}

const UL = /^\s*[-*•]\s+(.*)$/;
const OL = /^\s*(\d{1,4})[.)]\s+(.*)$/;
const H = /^\s*#{1,6}\s+(.*)$/;

export function parseAiMarkdown(text: string): AiBlock[] {
  const blocks: AiBlock[] = [];
  let cur: AiBlock | null = null;
  const flush = () => { if (cur) blocks.push(cur); cur = null; };
  for (const raw of (text ?? '').replace(/\r\n?/g, '\n').split('\n')) {
    const line = raw.trimEnd();
    if (!line.trim()) { flush(); continue; }
    let m: RegExpMatchArray | null;
    if ((m = line.match(UL))) {
      if (cur?.type !== 'ul') { flush(); cur = { type: 'ul', items: [] }; }
      cur.items.push(parseAiInline(m[1]));
    } else if ((m = line.match(OL))) {
      if (cur?.type !== 'ol') { flush(); cur = { type: 'ol', start: Number(m[1]) || 1, items: [] }; }
      cur.items.push(parseAiInline(m[2]));
    } else if ((m = line.match(H))) {
      flush();
      blocks.push({ type: 'h', inline: parseAiInline(m[1]) });
    } else {
      if (cur?.type !== 'p') { flush(); cur = { type: 'p', lines: [] }; }
      cur.lines.push(parseAiInline(line.trim()));
    }
  }
  flush();
  return blocks;
}
