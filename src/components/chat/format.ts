/** Chat ko'rinishi uchun sof yordamchilar (birlik testlari: format.test.ts). */
import type { ChatAttachment, ChatMessage, ChatPoll, ChatReplyPreview } from '../../frontend/hooks/useChat';
import { type NameCtx, systemSnippet } from './systemText';

type T = (k: string, p?: Record<string, string | number>) => string;

export const attachmentUrl = (id: string) => `/api/v1/chat/attachments/${encodeURIComponent(id)}`;
export const thumbUrl = (a: ChatAttachment) => (a.hasThumb ? `${attachmentUrl(a.id)}/thumb` : attachmentUrl(a.id));
export const downloadUrl = (id: string) => `${attachmentUrl(id)}?download=1`;

/** 1536 → "1.5 KB" (1024 asosli; birlik matni tarjima qilinadi: B/KB/MB/GB). */
export function formatBytes(n: number, units: readonly string[] = ['B', 'KB', 'MB', 'GB']): string {
  if (!Number.isFinite(n) || n < 0) return `0 ${units[0]}`;
  let i = 0;
  let v = n;
  while (v >= 1024 && i < units.length - 1) { v /= 1024; i++; }
  const s = i === 0 ? String(Math.round(v)) : v < 10 ? v.toFixed(1).replace(/\.0$/, '') : String(Math.round(v));
  return `${s} ${units[i]}`;
}

/** Uzun fayl nomini o'rtasidan qisqartiradi, kengaytma ko'rinib qoladi: "juda-uzun-hisobot-2026.pdf" → "juda-uz…2026.pdf". */
export function truncateMiddle(name: string, max = 32): string {
  const chars = [...name];
  if (chars.length <= max) return name;
  const dot = name.lastIndexOf('.');
  const ext = dot > 0 && name.length - dot <= 8 ? [...name.slice(dot)] : [];
  const keepEnd = Math.min(chars.length - 1, Math.max(ext.length + 4, Math.floor((max - 1) / 3)));
  const keepStart = Math.max(1, max - 1 - keepEnd);
  return chars.slice(0, keepStart).join('') + '…' + chars.slice(chars.length - keepEnd).join('');
}

export type FileKind = 'pdf' | 'doc' | 'sheet' | 'slides' | 'archive' | 'image' | 'audio' | 'video' | 'text' | 'other';

/** Fayl turi (belgi tanlash uchun): MIME bo'yicha, bo'lmasa kengaytma bo'yicha. */
export function fileKind(name: string, contentType = ''): FileKind {
  const ext = name.includes('.') ? name.slice(name.lastIndexOf('.') + 1).toLowerCase() : '';
  const ct = contentType.toLowerCase();
  if (ct === 'application/pdf' || ext === 'pdf') return 'pdf';
  if (ct.startsWith('image/')) return 'image';
  if (ct.startsWith('audio/')) return 'audio';
  if (ct.startsWith('video/')) return 'video';
  if (['xls', 'xlsx', 'xlsm', 'ods', 'csv'].includes(ext) || ct.includes('spreadsheet') || ct.includes('excel') || ct === 'text/csv') return 'sheet';
  if (['ppt', 'pptx', 'odp', 'key'].includes(ext) || ct.includes('presentation') || ct.includes('powerpoint')) return 'slides';
  if (['doc', 'docx', 'odt', 'rtf', 'pages'].includes(ext) || ct.includes('wordprocessing') || ct === 'application/msword') return 'doc';
  if (['zip', 'rar', '7z', 'tar', 'gz', 'tgz', 'bz2', 'xz'].includes(ext) || ct.includes('zip') || ct.includes('compressed') || ct.includes('x-tar')) return 'archive';
  if (['png', 'jpg', 'jpeg', 'gif', 'webp', 'heic', 'heif', 'bmp', 'svg', 'tif', 'tiff', 'avif'].includes(ext)) return 'image';
  if (['mp3', 'wav', 'ogg', 'm4a', 'aac', 'flac', 'opus'].includes(ext)) return 'audio';
  if (['mp4', 'mov', 'avi', 'mkv', 'webm', '3gp'].includes(ext)) return 'video';
  if (['txt', 'md', 'log', 'json', 'xml'].includes(ext) || ct.startsWith('text/')) return 'text';
  return 'other';
}

/**
 * So'rovnoma foizlari. Bitta tanlovli so'rovnomada yig'indi aniq 100 bo'ladi (eng katta qoldiq usuli),
 * ko'p tanlovlida har variant — ovoz berganlarning necha foizi tanlagani (yig'indi 100 dan oshishi mumkin).
 */
export function pollPercents(votes: number[], totalVoters: number, multiple: boolean): number[] {
  if (!totalVoters || totalVoters <= 0) return votes.map(() => 0);
  const exact = votes.map((v) => (Math.max(0, v) / totalVoters) * 100);
  if (multiple) return exact.map((x) => Math.min(100, Math.round(x)));
  const sum = votes.reduce((a, v) => a + Math.max(0, v), 0);
  if (sum === 0) return votes.map(() => 0);
  const shares = votes.map((v) => (Math.max(0, v) / sum) * 100);
  const floors = shares.map(Math.floor);
  let left = 100 - floors.reduce((a, b) => a + b, 0);
  const order = shares.map((x, i) => ({ i, r: x - Math.floor(x) })).filter((o) => o.r > 0).sort((a, b) => b.r - a.r || a.i - b.i);
  for (const o of order) { if (left <= 0) break; floors[o.i]++; left--; }
  return floors;
}

/** Natijalar ko'rinadimi (server ovozlar sonini bergan bo'lsa). */
export const pollResultsVisible = (p: ChatPoll) => p.totalVoters !== null && p.options.every((o) => o.votes !== null);

/** Iqtibos/ro'yxat uchun xabarning qisqa matni. */
export function messageSnippet(m: Pick<ChatMessage, 'deleted' | 'kind' | 'body' | 'attachments'> & Partial<Pick<ChatMessage, 'system' | 'senderId'>>, tr: T,
  ctx?: NameCtx): string {
  if (m.deleted) return tr('ch.deleted');
  if (m.kind === 'system') return systemSnippet({ kind: 'system', system: m.system ?? null, senderId: m.senderId ?? '' }, ctx ?? { nameOf: () => tr('ch.someone'), myId: null }, tr) ?? '';
  if (m.kind === 'poll') return `📊 ${m.body || tr('ch.poll.poll')}`;
  const body = m.body.trim();
  if (m.attachments.length === 0) return body;
  const images = m.attachments.filter((a) => a.kind === 'image').length;
  if (body) return `${images === m.attachments.length ? '📷' : '📎'} ${body}`;
  if (images === m.attachments.length) return images > 1 ? tr('ch.preview.images', { n: images }) : tr('ch.preview.image');
  const first = m.attachments.find((a) => a.kind === 'file') ?? m.attachments[0];
  return m.attachments.length > 1 ? tr('ch.preview.files', { name: first.name, n: m.attachments.length - 1 }) : `📎 ${first.name}`;
}

/** Javob iqtibosi matni. Asl xabar keshda bo'lsa (rasm/fayl turini bilish uchun) — o'shandan. */
export function replySnippet(r: ChatReplyPreview, original: ChatMessage | undefined, tr: T): string {
  if (r.deleted) return tr('ch.reply.deleted');
  if (r.kind === 'poll') return `📊 ${r.snippet || tr('ch.poll.poll')}`;
  if (original && !original.deleted) return messageSnippet(original, tr);
  const s = r.snippet.trim();
  if (r.attachments > 0) {
    const allImages = (r.images ?? 0) === r.attachments;
    if (s) return `${allImages ? '📷' : '📎'} ${s}`;
    return allImages ? tr('ch.preview.image') : tr('ch.reply.attachment');
  }
  return s;
}

/** Yuklash javobi → to'liq shakl (yo'q maydonlar — xavfsiz standart). */
export function normalizeAttachment(a: Partial<ChatAttachment> & Pick<ChatAttachment, 'id'>): ChatAttachment {
  return {
    id: a.id,
    kind: a.kind === 'image' ? 'image' : 'file',
    name: a.name ?? '',
    contentType: a.contentType ?? 'application/octet-stream',
    size: a.size ?? 0,
    width: a.width ?? null,
    height: a.height ?? null,
    hasThumb: !!a.hasThumb,
  };
}
