import React, { useCallback, useEffect, useRef, useState } from 'react';
import { useQueryClient } from '@tanstack/react-query';
import { useCan } from '../frontend/hooks/useCan';
import { Search, Plus, FileText, Loader2, HardDrive, UploadCloud, Download, Trash2, X, ExternalLink, Image as ImageIcon, Link2, AlertTriangle } from 'lucide-react';
import { Card } from '../components/ui/card';
import { Button } from '../components/ui/button';
import { Input } from '../components/ui/input';
import {
  useDocuments, useDocumentStorage, useUploadDocument, useDeleteDocument, fetchDocumentBlob, saveBlob, formatBytes, PREVIEWABLE, type DocumentData,
} from '../frontend/hooks/useDocuments';
import { apiErrorMessage } from '../lib/api';
import { useI18n } from '../lib/i18n';
import { formatDateTime } from '../lib/locale';

type Tr = (key: string, params?: Record<string, string | number>) => string;

/** Blob javobidagi xato (responseType: 'blob' bo'lganda server JSON'i Blob ichida keladi). */
async function blobError(err: unknown): Promise<unknown> {
  const data = (err as { response?: { data?: unknown } })?.response?.data;
  if (data instanceof Blob) {
    try { return { response: { data: JSON.parse(await data.text()) } }; } catch { /* JSON emas */ }
  }
  return err;
}

function uploadErrorText(err: unknown, tr: Tr, maxBytes?: number): string {
  const res = (err as { response?: { status?: number; data?: { code?: string } } })?.response;
  if (res?.data?.code === 'file_too_large' || res?.status === 413) return tr('dc.tooBig', { size: formatBytes(maxBytes) });
  if (res?.data?.code === 'storage_quota') return tr('dc.quota');
  return apiErrorMessage(err);
}

function DocIcon({ doc }: { doc: DocumentData }) {
  if (!doc.hasFile) return <Link2 className="size-5" />;
  if (doc.contentType?.startsWith('image/')) return <ImageIcon className="size-5" />;
  return <FileText className="size-5" />;
}

/** Hujjat oynasi: rasm/PDF — blob URL orqali ko'rish; boshqalari — faqat yuklab olish. */
function DocumentModal({ doc, canDelete, onClose, onDelete }: { doc: DocumentData; canDelete: boolean; onClose: () => void; onDelete: () => void }) {
  const { t: tr } = useI18n();
  const [blob, setBlob] = useState<Blob | null>(null);
  const [url, setUrl] = useState<string | null>(null);
  const [error, setError] = useState<unknown>(null);
  const [busy, setBusy] = useState(false);
  const previewable = !!doc.hasFile && !!doc.contentType && PREVIEWABLE.has(doc.contentType);
  const name = doc.fileName || doc.title;

  useEffect(() => {
    if (!previewable || !doc.id) return;
    let cancelled = false; let objectUrl: string | null = null;
    fetchDocumentBlob(doc.id).then((b) => {
      if (cancelled) return;
      // Faqat ruxsat etilgan tur bilan — HTML/SVG hech qachon shu yo'ldan ochilmaydi
      const typed = new Blob([b], { type: doc.contentType! });
      objectUrl = URL.createObjectURL(typed);
      setBlob(typed); setUrl(objectUrl);
    }).catch(async (e) => { if (!cancelled) setError(await blobError(e)); });
    return () => { cancelled = true; if (objectUrl) URL.revokeObjectURL(objectUrl); };
  }, [doc.id, doc.contentType, previewable]);

  useEffect(() => {
    const onKey = (e: KeyboardEvent) => { if (e.key === 'Escape') onClose(); };
    window.addEventListener('keydown', onKey);
    return () => window.removeEventListener('keydown', onKey);
  }, [onClose]);

  const download = async () => {
    if (!doc.id) return;
    setBusy(true); setError(null);
    try { saveBlob(blob ?? await fetchDocumentBlob(doc.id), name); }
    catch (e) { setError(await blobError(e)); }
    finally { setBusy(false); }
  };

  return (
    <div className="fixed inset-0 z-50 flex items-center justify-center p-4 bg-black/60 backdrop-blur-sm" role="dialog" aria-modal="true" aria-label={doc.title} data-testid="document-modal">
      <Card className="w-full max-w-4xl max-h-[92vh] flex flex-col bg-[#0a0a0a] border-white/10 shadow-2xl">
        <div className="p-4 border-b border-white/10 flex justify-between items-center gap-3">
          <div className="min-w-0">
            <h2 className="text-lg font-bold text-white truncate">{doc.title}</h2>
            <p className="text-xs text-white/50 truncate">
              {[doc.fileName, doc.hasFile ? formatBytes(doc.size) : null, doc.uploaderName, formatDateTime(doc.createdAt)].filter(Boolean).join(' · ')}
            </p>
          </div>
          <div className="flex items-center gap-2 shrink-0">
            {doc.hasFile && (
              <Button type="button" onClick={download} disabled={busy} className="bg-white/10 text-white border border-white/20 hover:bg-white/20" data-testid="document-download">
                {busy ? <Loader2 className="size-4 mr-2 animate-spin" /> : <Download className="size-4 mr-2" />}{tr('dc.download')}
              </Button>
            )}
            {canDelete && (
              <Button type="button" onClick={onDelete} className="bg-red-500/10 text-red-300 border border-red-500/30 hover:bg-red-500/20" data-testid="document-delete">
                <Trash2 className="size-4 mr-2" />{tr('dc.delete')}
              </Button>
            )}
            <Button type="button" variant="ghost" size="icon" onClick={onClose} aria-label={tr('dc.close')} className="size-8 text-white/50 hover:text-white rounded-full"><X className="size-4" /></Button>
          </div>
        </div>
        <div className="flex-1 min-h-[300px] overflow-auto custom-scrollbar p-4 flex items-center justify-center">
          {error ? (
            <p role="alert" className="text-red-300 text-sm">{apiErrorMessage(error)}</p>
          ) : !doc.hasFile ? (
            <div className="text-center space-y-3">
              <p className="text-white/60 text-sm">{tr('dc.noFile')}</p>
              {doc.url && /^https?:\/\//i.test(doc.url) && (
                <a href={doc.url} target="_blank" rel="noopener noreferrer" className="inline-flex items-center gap-2 text-sky-300 hover:underline text-sm">
                  <ExternalLink className="size-4" />{tr('dc.openLink')}
                </a>
              )}
            </div>
          ) : !previewable ? (
            <div className="text-center space-y-2">
              <FileText className="size-12 text-white/30 mx-auto" />
              <p className="text-white/60 text-sm">{doc.contentType === 'application/octet-stream' ? tr('dc.forced') : tr('dc.noPreview')}</p>
            </div>
          ) : !url ? (
            <div className="flex items-center gap-2 text-white/50 text-sm"><Loader2 className="size-5 animate-spin" />{tr('dc.previewLoading')}</div>
          ) : doc.contentType === 'application/pdf' ? (
            <div className="w-full h-[70vh] flex flex-col gap-2">
              <iframe src={url} title={doc.title} className="w-full flex-1 rounded-md bg-white" data-testid="document-preview" />
              <a href={url} target="_blank" rel="noopener noreferrer" className="self-end inline-flex items-center gap-1 text-xs text-sky-300 hover:underline">
                <ExternalLink className="size-3" />{tr('dc.newTab')}
              </a>
            </div>
          ) : (
            <img src={url} alt={doc.title} className="max-w-full max-h-[70vh] object-contain rounded-md" data-testid="document-preview" />
          )}
        </div>
      </Card>
    </div>
  );
}

function ConfirmDelete({ doc, onCancel, onDone }: { doc: DocumentData; onCancel: () => void; onDone: () => void }) {
  const { t: tr } = useI18n();
  const del = useDeleteDocument();
  const qc = useQueryClient();
  return (
    <div className="fixed inset-0 z-[60] flex items-center justify-center p-4 bg-black/60 backdrop-blur-sm" role="alertdialog" aria-modal="true" aria-label={tr('dc.deleteTitle')} data-testid="document-delete-confirm">
      <Card className="w-full max-w-md bg-[#0a0a0a] border-white/10 shadow-2xl p-5 space-y-4">
        <div className="flex items-start gap-3">
          <div className="p-2 rounded-lg bg-red-500/10 text-red-300"><AlertTriangle className="size-5" /></div>
          <div className="min-w-0">
            <h2 className="text-lg font-bold text-white">{tr('dc.deleteTitle')}</h2>
            <p className="text-sm text-white/60 mt-1 break-words">{tr('dc.deleteConfirm', { name: doc.title })}</p>
          </div>
        </div>
        {del.error && <p role="alert" className="text-sm text-red-300">{apiErrorMessage(del.error)}</p>}
        <div className="flex justify-end gap-2">
          <Button type="button" variant="ghost" onClick={onCancel} className="text-white/70">{tr('dc.cancel')}</Button>
          <Button type="button" disabled={del.isPending} data-testid="document-delete-yes"
            onClick={() => doc.id && del.mutate(doc.id, { onSuccess: () => { qc.invalidateQueries({ queryKey: ['documents', 'storage'] }); onDone(); } })}
            className="bg-red-500/20 text-red-200 border border-red-500/40 hover:bg-red-500/30">
            {del.isPending && <Loader2 className="size-4 mr-2 animate-spin" />}{tr('dc.delete')}
          </Button>
        </div>
      </Card>
    </div>
  );
}

export function DocumentsPage() {
  const can = useCan();
  const { t: tr } = useI18n();
  const qc = useQueryClient();
  const [searchQuery, setSearchQuery] = useState('');
  const [open, setOpen] = useState<DocumentData | null>(null);
  const [confirm, setConfirm] = useState<DocumentData | null>(null);
  const [drag, setDrag] = useState(false);
  const [progress, setProgress] = useState<{ name: string; pct: number } | null>(null);
  const [notice, setNotice] = useState<{ ok?: string; error?: string } | null>(null);
  const inputRef = useRef<HTMLInputElement>(null);
  const dragDepth = useRef(0);

  const { data: documents = [], isLoading, error, refetch } = useDocuments();
  const { data: storage } = useDocumentStorage();
  const upload = useUploadDocument();
  const canWrite = can('documents.write');
  const canDelete = can('documents.delete');

  const q = searchQuery.toLowerCase();
  const filteredDocs = documents.filter(d => d.title.toLowerCase().includes(q) || (d.fileName ?? '').toLowerCase().includes(q));

  const usedBytes = storage?.usedBytes ?? documents.reduce((sum, d) => sum + (d.hasFile ? d.size || 0 : 0), 0);
  const limitBytes = storage?.limitBytes ?? null;
  const usedPct = limitBytes ? Math.min(100, Math.round((usedBytes / limitBytes) * 100)) : 0;

  const uploadFiles = useCallback(async (files: FileList | File[]) => {
    setNotice(null);
    for (const file of Array.from(files)) {
      const ext = file.name.includes('.') ? `.${file.name.split('.').pop()!.toLowerCase()}` : '';
      if (ext && storage?.blockedExtensions.includes(ext)) { setNotice({ error: tr('dc.blocked', { ext }) }); continue; }
      if (storage && file.size > storage.maxUploadBytes) { setNotice({ error: tr('dc.tooBig', { size: formatBytes(storage.maxUploadBytes) }) }); continue; }
      setProgress({ name: file.name, pct: 0 });
      try {
        await upload.mutateAsync({ file, onProgress: (pct) => setProgress({ name: file.name, pct }) });
        setNotice({ ok: tr('dc.uploaded', { name: file.name }) });
      } catch (e) {
        setNotice({ error: uploadErrorText(e, tr, storage?.maxUploadBytes) });
      }
    }
    setProgress(null);
    qc.invalidateQueries({ queryKey: ['documents', 'storage'] });
  }, [storage, upload, qc, tr]);

  const hasFiles = (e: React.DragEvent) => Array.from(e.dataTransfer.types).includes('Files');
  const onDrop = (e: React.DragEvent) => {
    if (!hasFiles(e)) return;
    e.preventDefault(); dragDepth.current = 0; setDrag(false);
    if (!canWrite || progress) return;
    if (e.dataTransfer.files?.length) void uploadFiles(e.dataTransfer.files);
  };

  return (
    <div className="space-y-6"
      onDragEnter={(e) => { if (!canWrite || !hasFiles(e)) return; e.preventDefault(); dragDepth.current++; setDrag(true); }}
      onDragOver={(e) => { if (canWrite && hasFiles(e)) e.preventDefault(); }}
      onDragLeave={() => { dragDepth.current = Math.max(0, dragDepth.current - 1); if (dragDepth.current === 0) setDrag(false); }}
      onDrop={onDrop}>
      <div className="flex flex-col sm:flex-row justify-between items-start sm:items-center gap-4">
        <div>
          <h1 className="text-3xl font-display font-bold tracking-tight text-white glow-text">{tr('dc.title')}</h1>
          <p className="text-white/60 mt-1 text-sm">{tr('dc.sub')}</p>
        </div>
        <div className="flex gap-2">
          {canWrite && (<Button onClick={() => inputRef.current?.click()} disabled={!!progress} data-testid="document-upload-button" className="bg-white/10 text-white border border-white/20 hover:bg-white/20 cursor-pointer">
            {progress ? <Loader2 className="size-4 mr-2 animate-spin" /> : <Plus className="size-4 mr-2" />}
            {tr('dc.upload')}
          </Button>)}
          <input ref={inputRef} type="file" multiple className="hidden" data-testid="document-file-input" aria-label={tr('dc.choose')}
            onChange={(e) => { if (e.target.files?.length) void uploadFiles(e.target.files); e.target.value = ''; }} />
        </div>
      </div>

      <div className="grid grid-cols-1 md:grid-cols-3 gap-6 mb-8">
        <div className="glass-card p-6 rounded-2xl flex items-center gap-4 md:col-span-2" data-testid="document-storage">
           <div className="p-4 bg-sky-500/20 rounded-xl">
             <HardDrive className="size-6 text-sky-400" />
           </div>
           <div className="flex-1 min-w-0">
             <p className="text-sm font-medium text-white/50">{tr('dc.storage')}</p>
             <p className="text-2xl font-bold text-white mt-1">{formatBytes(usedBytes)} <span className="text-sm font-normal text-white/40">{tr('dc.of', { limit: limitBytes ? formatBytes(limitBytes) : tr('dc.unlimited') })}</span></p>
             {limitBytes != null && (
               <div className="mt-2 h-1.5 rounded-full bg-white/10 overflow-hidden" role="progressbar" aria-label={tr('dc.storageBar')} aria-valuemin={0} aria-valuemax={100} aria-valuenow={usedPct}>
                 <div className={`h-full ${usedPct >= 90 ? 'bg-red-400' : usedPct >= 70 ? 'bg-amber-400' : 'bg-sky-400'}`} style={{ width: `${usedPct}%` }} />
               </div>
             )}
             {storage && <p className="text-xs text-white/40 mt-1">{tr('dc.maxSize', { size: formatBytes(storage.maxUploadBytes) })}</p>}
           </div>
        </div>
        <div className="glass-card p-6 rounded-2xl flex items-center gap-4">
           <div className="p-4 bg-emerald-500/20 rounded-xl">
             <FileText className="size-6 text-emerald-400" />
           </div>
           <div>
             <p className="text-sm font-medium text-white/50">{tr('dc.total')}</p>
             <p className="text-2xl font-bold text-white mt-1">{documents.length}</p>
           </div>
        </div>
      </div>

      {canWrite && (
        <button type="button" onClick={() => inputRef.current?.click()} disabled={!!progress} data-testid="document-dropzone"
          className={`w-full rounded-2xl border-2 border-dashed p-6 text-center transition-colors ${drag ? 'border-sky-400 bg-sky-500/10' : 'border-white/15 bg-white/[0.02] hover:bg-white/5'}`}>
          <UploadCloud className={`size-8 mx-auto ${drag ? 'text-sky-300' : 'text-white/40'}`} />
          <p className="text-sm text-white/70 mt-2">{drag ? tr('dc.dropActive') : tr('dc.dropHere')}</p>
          {progress && (
            <div className="mt-3 max-w-md mx-auto" role="status">
              <p className="text-xs text-white/60 truncate">{tr('dc.uploading', { name: progress.name, pct: progress.pct })}</p>
              <div className="mt-1 h-1.5 rounded-full bg-white/10 overflow-hidden"><div className="h-full bg-sky-400 transition-all" style={{ width: `${progress.pct}%` }} /></div>
            </div>
          )}
        </button>
      )}

      {notice && (
        <div role={notice.error ? 'alert' : 'status'} data-testid="document-notice"
          className={`rounded-md px-3 py-2 text-sm border ${notice.error ? 'text-red-300 bg-red-500/10 border-red-500/20' : 'text-emerald-300 bg-emerald-500/10 border-emerald-500/20'}`}>
          {notice.error ?? notice.ok}
        </div>
      )}

      <Card className="flex flex-col min-h-[500px] overflow-hidden border-white/10 glass-card backdrop-blur-md">
        <div className="p-4 border-b border-white/10 flex gap-4 bg-white/[0.02]">
          <div className="relative flex-1 w-full max-w-sm">
            <Search className="absolute left-3 top-1/2 -translate-y-1/2 size-4 text-white/40" />
            <Input
              placeholder={tr('dc.search')}
              className="pl-9 bg-black/40 border-white/10 text-white"
              value={searchQuery}
              onChange={(e) => setSearchQuery(e.target.value)}
            />
          </div>
        </div>

        <div className="flex-1 overflow-x-auto custom-scrollbar p-6">
          {isLoading ? (
            <div className="flex h-60 items-center justify-center">
              <Loader2 className="size-8 animate-spin text-white/50" />
            </div>
          ) : error ? (
            <div className="p-12 text-center space-y-3">
              <p className="text-red-400">{tr('c.loadFailed')}</p>
              <Button variant="ghost" onClick={() => refetch()} className="text-white/70">{tr('dc.retry')}</Button>
            </div>
          ) : (
            <div className="grid grid-cols-1 sm:grid-cols-2 md:grid-cols-3 lg:grid-cols-4 gap-4" aria-label={tr('dc.list')}>
               {filteredDocs.map((doc) => (
                 <div key={doc.id} role="button" tabIndex={0} data-testid="document-card"
                   onClick={() => setOpen(doc)} onKeyDown={(e) => { if (e.key === 'Enter' || e.key === ' ') { e.preventDefault(); setOpen(doc); } }}
                   className="p-4 rounded-xl bg-white/5 border border-white/10 hover:bg-white/10 transition-all cursor-pointer group flex flex-col h-40 relative overflow-hidden focus:outline-none focus:border-sky-500/50">
                    <div className="absolute top-0 left-0 w-full h-1 bg-gradient-to-r from-transparent via-white/10 to-transparent opacity-0 group-hover:opacity-100 transition-opacity" />

                    <div className="flex justify-between items-start mb-auto">
                      <div className="p-2.5 bg-white/5 rounded-lg border border-white/5 text-sky-400">
                        <DocIcon doc={doc} />
                      </div>
                      {doc.type && <span className="text-[10px] uppercase tracking-wide text-white/40 border border-white/10 rounded px-1.5 py-0.5">{doc.type}</span>}
                    </div>

                    <div>
                      <p className="font-medium text-white text-sm truncate pr-2 group-hover:text-sky-300 transition-colors mb-1">{doc.title}</p>
                      {doc.uploaderName && <p className="text-xs text-white/40 truncate">{doc.uploaderName}</p>}
                      <div className="flex justify-between items-center text-xs text-white/40">
                        <span>{doc.hasFile ? formatBytes(doc.size) : '—'}</span>
                        <span>{doc.createdAt ? new Date(doc.createdAt).toLocaleDateString() : '—'}</span>
                      </div>
                    </div>
                 </div>
               ))}
            </div>
          )}
          {!isLoading && !error && filteredDocs.length === 0 && (
            <div className="p-12 text-center text-white/50 space-y-1" data-testid="documents-empty">
              <p>{tr('dc.none')}</p>
              {canWrite && documents.length === 0 && <p className="text-xs text-white/40">{tr('dc.emptyHint')}</p>}
            </div>
          )}
        </div>
      </Card>

      {open && <DocumentModal doc={open} canDelete={canDelete} onClose={() => setOpen(null)} onDelete={() => setConfirm(open)} />}
      {confirm && <ConfirmDelete doc={confirm} onCancel={() => setConfirm(null)} onDone={() => { setConfirm(null); setOpen(null); }} />}
    </div>
  );
}

export default DocumentsPage;
