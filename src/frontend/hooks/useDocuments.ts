import { useQuery, useMutation, useQueryClient } from '@tanstack/react-query';
import { api, listAll, pick } from '../../lib/api';

export interface DocumentData {
  id?: string;
  title: string;
  type?: string;
  size?: number;
  url?: string | null;
  status?: string;
  createdAt?: string;
  customerId?: string | null;
  dealId?: string | null;
  /** Server tomonida yuklangan fayl bor (aks holda faqat nom/havola). */
  hasFile?: boolean;
  fileName?: string | null;
  contentType?: string | null;
  uploaderName?: string | null;
}

export interface StorageInfo {
  usedBytes: number;
  limitBytes: number | null;
  maxUploadBytes: number;
  blockedExtensions: string[];
  forceDownloadExtensions: string[];
}

/** Brauzerda xavfsiz ko'rsatish mumkin bo'lgan turlar (server ham faqat imzosi mos kelganda shu turni beradi). */
export const PREVIEWABLE = new Set(['application/pdf', 'image/png', 'image/jpeg', 'image/gif', 'image/webp']);

export function useDocuments() {
  return useQuery<DocumentData[]>({
    queryKey: ['documents'],
    queryFn: async () => {
      return listAll('/documents');
    }
  });
}

export function useDocumentStorage() {
  return useQuery<StorageInfo>({ queryKey: ['documents', 'storage'], queryFn: async () => (await api.get('/documents/storage')).data });
}

export function useCreateDocument() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: async (data: DocumentData) => {
      const res = await api.post('/documents', pick(data as any, ['title','type','size','url','status']));
      return res.data;
    },
    onSuccess: () => {
      queryClient.invalidateQueries({ queryKey: ['documents'] });
    }
  });
}

/** Faylni multipart bilan yuklaydi; onProgress — 0..100. */
export function useUploadDocument() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: async ({ file, customerId, dealId, onProgress }: { file: File; customerId?: string; dealId?: string; onProgress?: (pct: number) => void }) => {
      const form = new FormData();
      if (customerId) form.append('customerId', customerId);
      if (dealId) form.append('dealId', dealId);
      form.append('file', file, file.name);
      const res = await api.post<DocumentData>('/documents/upload', form, {
        onUploadProgress: (e) => onProgress?.(e.total ? Math.round((e.loaded / e.total) * 100) : 0),
      });
      return res.data;
    },
    onSuccess: () => {
      queryClient.invalidateQueries({ queryKey: ['documents'] });
    }
  });
}

export function useDeleteDocument() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: async (id: string) => {
      await api.delete(`/documents/${id}`);
    },
    onSuccess: () => {
      queryClient.invalidateQueries({ queryKey: ['documents'] });
    }
  });
}

/** Faylni Blob sifatida oladi (cookie bilan; to'g'ridan-to'g'ri havola ochilmaydi). */
export async function fetchDocumentBlob(id: string): Promise<Blob> {
  const res = await api.get<Blob>(`/documents/${id}/file`, { responseType: 'blob' });
  return res.data;
}

/** Blob'ni berilgan nom bilan yuklab olishga beradi. */
export function saveBlob(blob: Blob, fileName: string) {
  const url = URL.createObjectURL(blob);
  const a = document.createElement('a');
  a.href = url;
  a.download = fileName;
  a.rel = 'noopener';
  document.body.appendChild(a);
  a.click();
  a.remove();
  setTimeout(() => URL.revokeObjectURL(url), 30_000);
}

export function formatBytes(n: number | null | undefined): string {
  const v = n ?? 0;
  if (v < 1024) return `${v} B`;
  if (v < 1024 * 1024) return `${(v / 1024).toFixed(1)} KB`;
  if (v < 1024 * 1024 * 1024) return `${(v / (1024 * 1024)).toFixed(1)} MB`;
  return `${(v / (1024 * 1024 * 1024)).toFixed(2)} GB`;
}
