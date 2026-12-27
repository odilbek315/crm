/**
 * Profil rasmini brauzerda tayyorlash: faylni ochish (EXIF burilishi hisobga olinadi), kvadrat qilib kesish va 512×512 ga
 * kichraytirish. Natija — WebP (brauzer qo'llamasa JPEG). Qayta kodlash fayldagi metama'lumotlarni (GPS, kamera) ham olib tashlaydi.
 */
export const AVATAR_OUT = 512;
export const AVATAR_MAX_INPUT = 15 * 1024 * 1024;

export type Decoded = { source: CanvasImageSource; width: number; height: number; url: string; dispose: () => void };

/** Faylni rasm sifatida ochadi; rasm bo'lmasa yoki ochilmasa xato. `url` — ko'rinish uchun (dispose bilan bo'shatiladi). */
export async function decodeImage(file: Blob): Promise<Decoded> {
  const url = URL.createObjectURL(file);
  try {
    const img = new Image();
    img.decoding = 'async';
    img.src = url;
    await img.decode();
    if (!img.naturalWidth || !img.naturalHeight) throw new Error('empty');
    // <img> EXIF burilishini o'zi qo'llaydi (image-orientation: from-image — standart)
    return { source: img, width: img.naturalWidth, height: img.naturalHeight, url, dispose: () => URL.revokeObjectURL(url) };
  } catch (e) {
    URL.revokeObjectURL(url);
    throw e;
  }
}

/** Kesish holati: ko'rinish oynasi (S×S px) markaziga nisbatan rasm siljishi va kattalashtirish (1 — qisqa tomon oynani to'ldiradi). */
export interface CropState { zoom: number; dx: number; dy: number }

/** Ko'rinishdagi rasm o'lchami va siljish chegaralari. */
export function layout(w: number, h: number, view: number, zoom: number) {
  const s = (view * zoom) / Math.min(w, h);
  const dw = w * s, dh = h * s;
  return { scale: s, dw, dh, maxDx: Math.max(0, (dw - view) / 2), maxDy: Math.max(0, (dh - view) / 2) };
}

export const clamp = (v: number, lim: number) => Math.min(lim, Math.max(-lim, v));

/** Oynadagi kvadrat → rasm koordinatalaridagi manba to'rtburchagi. */
export function sourceRect(w: number, h: number, view: number, c: CropState) {
  const { scale, dw, dh, maxDx, maxDy } = layout(w, h, view, c.zoom);
  const dx = clamp(c.dx, maxDx), dy = clamp(c.dy, maxDy);
  const size = view / scale;
  const sx = (dw / 2 - view / 2 - dx) / scale;
  const sy = (dh / 2 - view / 2 - dy) / scale;
  return { sx: Math.max(0, Math.min(w - size, sx)), sy: Math.max(0, Math.min(h - size, sy)), size: Math.min(size, w, h) };
}

function toBlob(canvas: HTMLCanvasElement, type: string, quality: number) {
  return new Promise<Blob | null>((resolve) => canvas.toBlob(resolve, type, quality));
}

/** Kesilgan rasmni 512×512 WebP (yoki JPEG) ga aylantiradi. Shaffof joylar oq fonda. */
export async function renderAvatar(img: Decoded, view: number, c: CropState): Promise<Blob> {
  const { sx, sy, size } = sourceRect(img.width, img.height, view, c);
  const canvas = document.createElement('canvas');
  canvas.width = AVATAR_OUT; canvas.height = AVATAR_OUT;
  const ctx = canvas.getContext('2d');
  if (!ctx) throw new Error('canvas');
  ctx.fillStyle = '#ffffff';
  ctx.fillRect(0, 0, AVATAR_OUT, AVATAR_OUT);
  ctx.imageSmoothingEnabled = true;
  ctx.imageSmoothingQuality = 'high';
  ctx.drawImage(img.source, sx, sy, size, size, 0, 0, AVATAR_OUT, AVATAR_OUT);
  const webp = await toBlob(canvas, 'image/webp', 0.9);
  if (webp && webp.type === 'image/webp') return webp;
  const jpeg = await toBlob(canvas, 'image/jpeg', 0.9); // Safari WebP yozmaydi
  if (!jpeg) throw new Error('encode');
  return jpeg;
}
