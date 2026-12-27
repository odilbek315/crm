import { useEffect, useMemo, useRef, useState } from 'react';
import { ZoomIn, ZoomOut } from 'lucide-react';
import { Modal } from './ui/dialog';
import { useI18n } from '../lib/i18n';
import { clamp, CropState, Decoded, layout, renderAvatar } from '../lib/avatarImage';

const btn = 'px-3 py-1.5 rounded-md text-sm border transition-colors disabled:opacity-40';

/**
 * Rasmni kvadrat qilib kesish: sichqoncha/barmoq bilan surish, slayder (yoki +/−, strelkalar) bilan kattalashtirish.
 * Doira — rasm qayerda qanday ko'rinishini ko'rsatadi (saqlanadigan rasm kvadrat).
 */
export function AvatarCropModal({ image, busy, onCancel, onDone }: {
  image: Decoded;
  busy?: boolean;
  onCancel: () => void;
  onDone: (blob: Blob) => void;
}) {
  const { t } = useI18n();
  const view = useMemo(() => Math.min(280, Math.max(180, (typeof window !== 'undefined' ? window.innerWidth : 400) - 96)), []);
  const [c, setC] = useState<CropState>({ zoom: 1, dx: 0, dy: 0 });
  const [error, setError] = useState(false);
  const drag = useRef<{ x: number; y: number; dx: number; dy: number } | null>(null);
  const { dw, dh, maxDx, maxDy } = layout(image.width, image.height, view, c.zoom);

  // Kattalashtirish o'zgarsa siljish chegarada qoladi
  useEffect(() => { setC((p) => ({ ...p, dx: clamp(p.dx, maxDx), dy: clamp(p.dy, maxDy) })); }, [maxDx, maxDy]);

  const setZoom = (z: number) => setC((p) => ({ ...p, zoom: Math.min(4, Math.max(1, Math.round(z * 100) / 100)) }));
  const move = (ddx: number, ddy: number) => setC((p) => ({ ...p, dx: clamp(p.dx + ddx, maxDx), dy: clamp(p.dy + ddy, maxDy) }));

  const save = async () => {
    setError(false);
    try { onDone(await renderAvatar(image, view, c)); } catch { setError(true); }
  };

  return (
    <Modal title={t('pf.crop.title')} onClose={onCancel} closeOnBackdrop={false} className="max-w-sm">
      <div className="p-5 space-y-4">
        <p className="text-xs text-white/60">{t('pf.crop.hint')}</p>
        <div
          role="group" aria-label={t('pf.crop.area')} tabIndex={0} data-testid="crop-area"
          className="relative mx-auto overflow-hidden rounded-lg bg-black/60 touch-none select-none cursor-grab active:cursor-grabbing outline-none focus-visible:ring-2 focus-visible:ring-sky-500/60"
          style={{ width: view, height: view }}
          onPointerDown={(e) => { e.currentTarget.setPointerCapture(e.pointerId); drag.current = { x: e.clientX, y: e.clientY, dx: c.dx, dy: c.dy }; }}
          onPointerMove={(e) => {
            const d = drag.current; if (!d) return;
            setC((p) => ({ ...p, dx: clamp(d.dx + e.clientX - d.x, maxDx), dy: clamp(d.dy + e.clientY - d.y, maxDy) }));
          }}
          onPointerUp={() => { drag.current = null; }}
          onPointerCancel={() => { drag.current = null; }}
          onWheel={(e) => setZoom(c.zoom * (e.deltaY < 0 ? 1.08 : 1 / 1.08))}
          onKeyDown={(e) => {
            const step = e.shiftKey ? 30 : 10;
            if (e.key === 'ArrowLeft') { e.preventDefault(); move(step, 0); }
            else if (e.key === 'ArrowRight') { e.preventDefault(); move(-step, 0); }
            else if (e.key === 'ArrowUp') { e.preventDefault(); move(0, step); }
            else if (e.key === 'ArrowDown') { e.preventDefault(); move(0, -step); }
            else if (e.key === '+' || e.key === '=') { e.preventDefault(); setZoom(c.zoom + 0.1); }
            else if (e.key === '-') { e.preventDefault(); setZoom(c.zoom - 0.1); }
          }}>
          <img src={image.url} alt="" draggable={false} className="absolute max-w-none pointer-events-none"
            style={{ width: dw, height: dh, left: view / 2 - dw / 2 + clamp(c.dx, maxDx), top: view / 2 - dh / 2 + clamp(c.dy, maxDy) }} />
          {/* Doira tashqarisi xiralashtiriladi: profil rasmi doira bo'lib ko'rinadi */}
          <div aria-hidden className="absolute inset-0 rounded-full pointer-events-none" style={{ boxShadow: '0 0 0 9999px rgba(0,0,0,0.55)' }} />
          <div aria-hidden className="absolute inset-0 rounded-full pointer-events-none border border-white/40" />
        </div>
        <div className="flex items-center gap-3">
          <button type="button" className="text-white/60 hover:text-white p-1" aria-label={`${t('pf.crop.zoom')} −`} onClick={() => setZoom(c.zoom - 0.1)}><ZoomOut className="size-4" /></button>
          <input type="range" min={1} max={4} step={0.01} value={c.zoom} onChange={(e) => setZoom(Number(e.target.value))}
            aria-label={t('pf.crop.zoom')} className="flex-1 accent-sky-500" />
          <button type="button" className="text-white/60 hover:text-white p-1" aria-label={`${t('pf.crop.zoom')} +`} onClick={() => setZoom(c.zoom + 0.1)}><ZoomIn className="size-4" /></button>
        </div>
        {error && <p role="alert" className="text-sm text-red-300">{t('pf.err.notImage')}</p>}
        <div className="flex justify-end gap-2">
          <button type="button" className={`${btn} bg-white/5 text-white/80 border-white/10 hover:bg-white/10`} onClick={onCancel}>{t('c.cancel')}</button>
          <button type="button" data-testid="crop-save" className={`${btn} bg-sky-500/20 text-sky-300 border-sky-500/30 hover:bg-sky-500/30`} disabled={busy} onClick={save}>
            {busy ? t('au.checking') : t('pf.save')}
          </button>
        </div>
      </div>
    </Modal>
  );
}
