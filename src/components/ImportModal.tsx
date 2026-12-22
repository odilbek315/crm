import React, { useState } from 'react';
import { X } from 'lucide-react';
import { useQueryClient } from '@tanstack/react-query';
import { Card } from './ui/card';
import { Button } from './ui/button';
import { api } from '../lib/api';
import { useI18n } from '../lib/i18n';
import { Notice, btnGhost, btnPrimary, selectClass } from '../pages/settings/ui';
import { useDialog } from './ui/dialog';

type Entity = 'customers' | 'leads';
const FIELDS: Record<Entity, string[]> = {
  customers: ['name', 'email', 'phone', 'company', 'status', 'value'],
  leads: ['name', 'email', 'phone', 'company', 'source', 'status', 'score'],
};
interface ImportResult {
  dryRun: boolean; total: number; created: number; updated: number; skipped: number; failed: number;
  errors: { row: number; message: string }[]; headers: string[]; mapping: Record<string, number>; sample: string[][];
}

/** Excel/CSV'dan import: fayl → avtomatik moslash va sinov natijasi → kerak bo'lsa ustunlarni o'zgartirish → import. */
export function ImportModal({ entity, onClose }: { entity: Entity; onClose: () => void }) {
  const { t } = useI18n();
  const dialogRef = useDialog(onClose);
  const qc = useQueryClient();
  const [file, setFile] = useState<File | null>(null);
  const [mapping, setMapping] = useState<Record<string, number> | null>(null);
  const [dup, setDup] = useState<'skip' | 'update' | 'create'>('skip');
  const [result, setResult] = useState<ImportResult | null>(null);
  const [error, setError] = useState<unknown>(null);
  const [busy, setBusy] = useState(false);

  const run = async (f: File, dryRun: boolean, map: Record<string, number> | null, mode = dup) => {
    setBusy(true); setError(null);
    const body = new FormData();
    body.append('file', f); body.append('dryRun', String(dryRun)); body.append('duplicates', mode);
    if (map) body.append('mapping', JSON.stringify(map));
    try {
      const r = (await api.post(`/import/${entity}`, body, { headers: { 'Content-Type': 'multipart/form-data' } })).data as ImportResult;
      setResult(r); setMapping(r.mapping);
      if (!dryRun) { qc.invalidateQueries({ queryKey: [entity] }); qc.invalidateQueries({ queryKey: ['org'] }); }
    } catch (e) { setError(e); } finally { setBusy(false); }
  };

  const setField = (field: string, col: string) => {
    const next = { ...(mapping ?? {}) };
    if (col === '') delete next[field]; else next[field] = Number(col);
    setMapping(next);
    if (file) run(file, true, next);
  };
  const done = result && !result.dryRun;

  return (
    <div ref={dialogRef} tabIndex={-1} className="fixed inset-0 z-50 flex items-center justify-center p-4 bg-black/60 backdrop-blur-sm outline-none" role="dialog" aria-modal="true" aria-label={t('imp.title')}>
      <Card className="w-full max-w-3xl max-h-[90vh] overflow-y-auto custom-scrollbar bg-[#0a0a0a] border-white/10 shadow-2xl">
        <div className="p-5 border-b border-white/10 flex justify-between items-center">
          <h2 className="text-lg font-bold text-white">{t('imp.title')} — {t(`imp.entity.${entity}`)}</h2>
          <Button type="button" variant="ghost" size="icon" onClick={onClose} aria-label={t('sl.close')} className="size-8 text-white/50 hover:text-white rounded-full"><X className="size-4" /></Button>
        </div>
        <div className="p-5 space-y-4">
          <p className="text-xs text-white/60">{t('imp.hint')}</p>
          <label className="block text-xs text-white/70">{t('imp.file')}
            <input type="file" accept=".csv,.xlsx,text/csv,application/vnd.openxmlformats-officedocument.spreadsheetml.sheet" className="block mt-1 text-sm text-white/80"
              onChange={(e) => { const f = e.target.files?.[0] ?? null; setFile(f); setResult(null); setMapping(null); if (f) run(f, true, null); }} />
          </label>
          <Notice error={error} />

          {result && (
            <>
              {!done && (
                <div className="grid sm:grid-cols-2 gap-3" data-testid="import-mapping">
                  {FIELDS[entity].map((f) => (
                    <label key={f} className="text-xs text-white/60 flex items-center justify-between gap-2">
                      <span>{t(`imp.f.${f}`)}</span>
                      <select aria-label={t(`imp.f.${f}`)} className={`${selectClass} w-48`} value={mapping?.[f] ?? ''} disabled={busy} onChange={(e) => setField(f, e.target.value)}>
                        <option value="" className="bg-[#0a0a0a]">—</option>
                        {result.headers.map((h, i) => <option key={i} value={i} className="bg-[#0a0a0a]">{h || `#${i + 1}`}</option>)}
                      </select>
                    </label>
                  ))}
                  <label className="text-xs text-white/60 flex items-center justify-between gap-2 sm:col-span-2">
                    <span>{t('imp.duplicates')}</span>
                    <select aria-label={t('imp.duplicates')} className={`${selectClass} w-64`} value={dup} disabled={busy}
                      onChange={(e) => { const m = e.target.value as typeof dup; setDup(m); if (file) run(file, true, mapping, m); }}>
                      {(['skip', 'update', 'create'] as const).map((m) => <option key={m} value={m} className="bg-[#0a0a0a]">{t(`imp.dup.${m}`)}</option>)}
                    </select>
                  </label>
                </div>
              )}

              <div className="grid grid-cols-2 sm:grid-cols-4 gap-3" data-testid="import-counts">
                {(['created', 'updated', 'skipped', 'failed'] as const).map((k) => (
                  <div key={k} className="rounded-lg border border-white/10 p-3">
                    <p className="text-xs text-white/60">{t(`imp.k.${k}`)}</p>
                    <p className={`text-lg ${k === 'failed' && result[k] > 0 ? 'text-rose-300' : 'text-white'}`} data-testid={`import-${k}`}>{result[k]}</p>
                  </div>
                ))}
              </div>
              <p className="text-xs text-white/50">{done ? t('imp.done', { n: String(result.total) }) : t('imp.preview', { n: String(result.total) })}</p>

              {result.errors.length > 0 && (
                <ul className="text-xs text-rose-200 bg-rose-500/5 border border-rose-500/20 rounded p-2 max-h-40 overflow-y-auto space-y-0.5" data-testid="import-errors">
                  {result.errors.slice(0, 50).map((e, i) => <li key={i}>{t('imp.row', { n: String(e.row) })}: {e.message}</li>)}
                </ul>
              )}

              {!done && result.sample.length > 0 && (
                <div className="overflow-x-auto">
                  <table className="text-xs text-white/70">
                    <thead><tr>{result.headers.map((h, i) => <th key={i} className="px-2 py-1 text-left text-white/50 font-medium">{h}</th>)}</tr></thead>
                    <tbody>{result.sample.map((r, i) => <tr key={i}>{result.headers.map((_, j) => <td key={j} className="px-2 py-1 whitespace-nowrap">{r[j]}</td>)}</tr>)}</tbody>
                  </table>
                </div>
              )}
            </>
          )}

          <div className="flex justify-end gap-2 pt-2 border-t border-white/10">
            <button type="button" className={btnGhost} onClick={onClose}>{done ? t('sl.close') : t('c.cancel')}</button>
            {!done && <button type="button" className={btnPrimary} disabled={!file || !result || busy || result.created + result.updated === 0}
              onClick={() => file && run(file, false, mapping)}>{busy ? t('imp.working') : t('imp.run')}</button>}
          </div>
        </div>
      </Card>
    </div>
  );
}
