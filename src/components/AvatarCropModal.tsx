import { useEffect, useMemo, useRef, useState } from 'react';
import { createPortal } from 'react-dom';
import { ZoomIn, ZoomOut } from 'lucide-react';
import { Modal } from './ui/dialog';
import { useI18n } from '../lib/i18n';
import { clamp, CropState, Decoded, layout, renderAvatar } from '../lib/avatarImage';

const btn = 'px-3 py-1.5 rounded-md text-sm border transition-colors disabled:opacity-40';
const MIN_ZOOM = 1, MAX_ZOOM = 4;

/**
 * Rasmni kvadrat qilib kesish: sichqoncha/barmoq bilan surish, slayder (yoki +/−, g'ildirak, strelkalar) bilan kattalashtirish.
 * Doira — rasm qanday ko'rinishini ko'rsatadi (saqlanadigan rasm kvadrat). Yuklash xatosi shu oynaning o'zida ko'rinadi.
 */
export function AvatarCropModal({ image, busy, error, onCancel, onDone }: {
  image: Decoded;
  busy?: boolean;
  /** Yuklash xatosi matni (server rad etdi, tarmoq) */
  error?: string | null;
  onCancel: () => void;
  onDone: (blob: Blob) => void;
}) {
  const { t } = useI18n();
  const view = useMemo(() => Math.min(280, Math.max(180, (typeof window !== 'undefined' ? window.innerWidth : 400) - 96)), []);
  const [c, setC] = useState<CropState>({ zoom: 1, dx: 0, dy: 0 });
  const [renderError, setRenderError] = useState(false);
  const [rendering, setRendering] = useState(false);
  const drag = useRef<{ id: number; x: number; y: number; dx: number; dy: number } | null>(null);
  const area = useRef<HTMLDivElement>(null);
  const alive = useRef(true);
  useEffect(() => { alive.current = true; return () => { alive.current = false; }; }, []);
  const { dw, dh, maxDx, maxDy } = layout(image.width, image.height, view, c.zoom);

  /** Kattalashtirish oyna markaziga nisbatan: siljish ham shu nisbatda o'zgaradi (yuz joyidan qochmaydi). */
  const setZoom = (next: (z: number) => number) => setC((p) => {
    const z = Math.min(MAX_ZOOM, Math.max(MIN_ZOOM, Math.round(next(p.zoom) * 100) / 100));
    const k = z / p.zoom;
    const l = layout(image.width, image.height, view, z);
    return { zoom: z, dx: clamp(p.dx * k, l.maxDx), dy: clamp(p.dy * k, l.maxDy) };
  });
  const move = (ddx: number, ddy: number) => setC((p) => ({ ...p, dx: clamp(p.dx + ddx, maxDx), dy: clamp(p.dy + ddy, maxDy) }));

  // G'ildirak: React tinglovchisi passiv — sahifa ham aylanmasligi uchun o'zimiz (passive: false) ulaymiz
  const zoomRef = useRef(setZoom);
  useEffect(() => { zoomRef.current = setZoom; });
  useEffect(() => {
    const el = area.current;
    if (!el) return;
    const onWheel = (e: WheelEvent) => { e.preventDefault(); zoomRef.current((z) => z * (e.deltaY < 0 ? 1.08 : 1 / 1.08)); };
    el.addEventListener('wheel', onWheel, { passive: false });
    return () => el.removeEventListener('wheel', onWheel);
  }, []);

  const working = !!busy || rendering;
  const save = async () => {
    if (working) return; // ikki marta bosilsa ikki marta yuklanmasin
    setRenderError(false);
    setRendering(true);
    try {
      const blob = await renderAvatar(image, view, c);
      if (alive.current) onDone(blob); // tayyorlanayotganda "Bekor qilish" bosilgan bo'lsa — yuklanmaydi
    } catch {
      if (alive.current) setRenderError(true);
    } finally {
      if (alive.current) setRendering(false);
    }
  };

  // Portal: profil kartasidagi backdrop-filter "fixed" oynani karta ichiga qamab qo'yardi (fon butun ekranni yopmas, AI tugmasi ustida qolardi — UAT 3-raund)
  return createPortal(
    <Modal title={t('pf.crop.title')} onClose={onCancel} closeOnBackdrop={false} className="max-w-sm">
      <div className="p-5 space-y-4">
        <p id="crop-hint" className="text-xs text-white/60">{t('pf.crop.hint')}</p>
        <div
          ref={area}
          role="group" aria-label={t('pf.crop.area')} aria-describedby="crop-hint" tabIndex={0} data-testid="crop-area"
          className="relative mx-auto overflow-hidden rounded-lg bg-black/60 touch-none select-none cursor-grab active:cursor-grabbing outline-none focus-visible:ring-2 focus-visible:ring-sky-500/60"
          style={{ width: view, height: view }}
          onPointerDown={(e) => {
            if (drag.current) return; // ikkinchi barmoq boshlang'ich nuqtani buzmasin
            e.currentTarget.setPointerCapture(e.pointerId);
            drag.current = { id: e.pointerId, x: e.clientX, y: e.clientY, dx: c.dx, dy: c.dy };
          }}
          onPointerMove={(e) => {
            const d = drag.current; if (!d || d.id !== e.pointerId) return;
            setC((p) => ({ ...p, dx: clamp(d.dx + e.clientX - d.x, maxDx), dy: clamp(d.dy + e.clientY - d.y, maxDy) }));
          }}
          onPointerUp={(e) => { if (drag.current?.id === e.pointerId) drag.current = null; }}
          onPointerCancel={(e) => { if (drag.current?.id === e.pointerId) drag.current = null; }}
          onKeyDown={(e) => {
            const step = e.shiftKey ? 30 : 10;
            if (e.key === 'ArrowLeft') { e.preventDefault(); move(step, 0); }
            else if (e.key === 'ArrowRight') { e.preventDefault(); move(-step, 0); }
            else if (e.key === 'ArrowUp') { e.preventDefault(); move(0, step); }
            else if (e.key === 'ArrowDown') { e.preventDefault(); move(0, -step); }
            else if (e.key === '+' || e.key === '=') { e.preventDefault(); setZoom((z) => z + 0.1); }
            else if (e.key === '-') { e.preventDefault(); setZoom((z) => z - 0.1); }
          }}>
          <img src={image.url} alt="" draggable={false} className="absolute max-w-none pointer-events-none"
            style={{ width: dw, height: dh, left: view / 2 - dw / 2 + clamp(c.dx, maxDx), top: view / 2 - dh / 2 + clamp(c.dy, maxDy) }} />
          {/* Doira tashqarisi xiralashtiriladi: profil rasmi doira bo'lib ko'rinadi */}
          <div aria-hidden className="absolute inset-0 rounded-full pointer-events-none" style={{ boxShadow: '0 0 0 9999px rgba(0,0,0,0.55)' }} />
          <div aria-hidden className="absolute inset-0 rounded-full pointer-events-none border border-white/40" />
        </div>
        <div className="flex items-center gap-3">
          <button type="button" className="text-white/60 hover:text-white p-1" aria-label={`${t('pf.crop.zoom')} −`} onClick={() => setZoom((z) => z - 0.1)}><ZoomOut className="size-4" /></button>
          <input type="range" min={MIN_ZOOM} max={MAX_ZOOM} step={0.01} value={c.zoom} onChange={(e) => { const v = Number(e.target.value); setZoom(() => v); }}
            aria-label={t('pf.crop.zoom')} className="flex-1 accent-sky-500" />
          <button type="button" className="text-white/60 hover:text-white p-1" aria-label={`${t('pf.crop.zoom')} +`} onClick={() => setZoom((z) => z + 0.1)}><ZoomIn className="size-4" /></button>
        </div>
        {(renderError || error) && <p role="alert" className="text-sm text-red-300" data-testid="crop-error">{renderError ? t('pf.err.notImage') : error}</p>}
        <div className="flex justify-end gap-2">
          <button type="button" className={`${btn} bg-white/5 text-white/80 border-white/10 hover:bg-white/10`} onClick={onCancel}>{t('c.cancel')}</button>
          <button type="button" data-testid="crop-save" className={`${btn} bg-sky-500/20 text-sky-300 border-sky-500/30 hover:bg-sky-500/30`} disabled={working} onClick={save}>
            {working ? t('pf.saving') : t('pf.save')}
          </button>
        </div>
      </div>
    </Modal>,
    document.body,
  );
}
