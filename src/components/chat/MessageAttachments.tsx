import { Download, File, FileArchive, FileAudio, FileImage, FileSpreadsheet, FileText, FileVideo, Presentation } from 'lucide-react';
import type { ChatAttachment } from '../../frontend/hooks/useChat';
import { useI18n } from '../../lib/i18n';
import { cn } from '../../lib/utils';
import { downloadUrl, fileKind, formatBytes, thumbUrl, truncateMiddle, type FileKind } from './format';

const ICONS: Record<FileKind, typeof File> = {
  pdf: FileText, doc: FileText, text: FileText, sheet: FileSpreadsheet, slides: Presentation, archive: FileArchive,
  image: FileImage, audio: FileAudio, video: FileVideo, other: File,
};

export function FileIcon({ name, type, className }: { name: string; type: string; className?: string }) {
  const Icon = ICONS[fileKind(name, type)];
  return <Icon className={className} aria-hidden />;
}

export function useByteUnits() {
  const { t } = useI18n();
  return [t('ch.unit.b'), t('ch.unit.kb'), t('ch.unit.mb'), t('ch.unit.gb')] as const;
}

/** Rasmlar to'ri (bosilsa — lightbox) va fayllar qatori. Hammasi API manzillari orqali: `<img src>` / `<a download>`. */
export function MessageAttachments({ attachments, onOpenImage }: { attachments: ChatAttachment[]; onOpenImage: (index: number) => void }) {
  const images = attachments.filter((a) => a.kind === 'image');
  const files = attachments.filter((a) => a.kind !== 'image');
  return (
    <div className="space-y-1.5">
      {images.length > 0 && <ImageGrid images={images} onOpen={onOpenImage} />}
      {files.map((a) => <FileRow key={a.id} a={a} />)}
    </div>
  );
}

function ImageGrid({ images, onOpen }: { images: ChatAttachment[]; onOpen: (i: number) => void }) {
  const { t } = useI18n();
  const n = images.length;
  if (n === 1) {
    const a = images[0];
    const w = a.width && a.height ? a.width : 4;
    const h = a.width && a.height ? a.height : 3;
    // Bo'yi juda uzun/keng rasmlar ham joyni oldindan egallaydi (sakrash yo'q), lekin chegaralangan
    const ratio = Math.min(2.4, Math.max(0.42, w / h));
    return (
      <button type="button" onClick={() => onOpen(0)} aria-label={t('ch.img.open', { name: a.name })} data-testid="chat-image"
        className="block w-[min(20rem,62vw)] overflow-hidden rounded-xl bg-white/5 focus-visible:outline-2 focus-visible:outline-sky-400" style={{ aspectRatio: String(ratio) }}>
        <img src={thumbUrl(a)} alt={a.name} width={w} height={h} loading="lazy" decoding="async" draggable={false} className="size-full object-cover" />
      </button>
    );
  }
  const cols = n === 2 || n === 4 ? 'grid-cols-2' : 'grid-cols-3';
  return (
    <div className={cn('grid gap-1 w-[min(20rem,62vw)]', cols)} data-testid="chat-image-grid">
      {images.map((a, i) => (
        <button key={a.id} type="button" onClick={() => onOpen(i)} aria-label={t('ch.img.open', { name: a.name })} data-testid="chat-image"
          className={cn('block overflow-hidden rounded-lg bg-white/5 aspect-square focus-visible:outline-2 focus-visible:outline-sky-400', n === 3 && i === 0 && 'col-span-3 aspect-[16/9]')}>
          <img src={thumbUrl(a)} alt={a.name} width={a.width ?? 160} height={a.height ?? 160} loading="lazy" decoding="async" draggable={false} className="size-full object-cover" />
        </button>
      ))}
    </div>
  );
}

function FileRow({ a }: { a: ChatAttachment }) {
  const { t } = useI18n();
  const units = useByteUnits();
  return (
    <a href={downloadUrl(a.id)} download={a.name} data-testid="chat-file" title={a.name} aria-label={t('ch.file.download', { name: a.name, size: formatBytes(a.size, units) })}
      className="flex items-center gap-2.5 min-w-0 w-[min(20rem,62vw)] rounded-xl bg-white/10 hover:bg-white/15 px-2.5 py-2 min-h-11 transition-colors">
      <span className="size-9 shrink-0 rounded-lg bg-white/10 inline-flex items-center justify-center"><FileIcon name={a.name} type={a.contentType} className="size-5" /></span>
      <span className="flex-1 min-w-0">
        <span className="block text-sm font-medium truncate">{truncateMiddle(a.name, 34)}</span>
        <span className="block text-xs opacity-70">{formatBytes(a.size, units)}</span>
      </span>
      <Download className="size-4 shrink-0 opacity-70" aria-hidden />
    </a>
  );
}
