import { useCallback, useEffect, useReducer, useRef } from 'react';
import { useQuery } from '@tanstack/react-query';
import { api } from '../../lib/api';
import { useI18n } from '../../lib/i18n';
import type { ChatAttachment } from '../../frontend/hooks/useChat';
import { formatBytes, normalizeAttachment } from './format';
import { trayReducer, trayRoom, type TrayItem } from './uploadTray';
import { uploadError } from './uploadErrors';

const PARALLEL = 3;
let seq = 0;

/** Server chegaralari (GET /chat/limits): fayl hajmi va bitta xabardagi fayllar soni. */
export interface ChatLimits { maxUploadBytes: number; maxAttachmentsPerMessage: number }
export function useChatLimits() {
  return useQuery<ChatLimits>({ queryKey: ['chat', 'limits'], queryFn: async () => (await api.get('/chat/limits')).data, staleTime: 10 * 60_000 });
}

/**
 * Suhbatga fayl yuklash navbati (bir vaqtda 3 tagacha). Komponent (suhbat) yopilsa — yuklanayotganlar to'xtatiladi,
 * yuklangan-u yuborilmaganlar serverdan o'chiriladi (`DELETE /attachments/{id}`); `commit()` qilinganlari (yuborilayotgan xabar) tegilmaydi.
 */
export function useAttachmentUploads(conversationId: string) {
  const { t, language } = useI18n();
  const [items, dispatch] = useReducer(trayReducer, []);
  const itemsRef = useRef<TrayItem[]>(items);
  itemsRef.current = items;
  const aborts = useRef(new Map<string, AbortController>());
  const launched = useRef(new Set<string>());
  const committed = useRef(new Set<string>());
  const tr = useRef({ t, language });
  tr.current = { t, language };
  // Hajm brauzerda oldindan tekshiriladi: juda katta faylni server/proksi uzib qo'yadi va sabab ko'rinmay qoladi (UAT AA7)
  const maxBytes = useRef<number | null>(null);
  maxBytes.current = useChatLimits().data?.maxUploadBytes ?? null;
  const tooBig = (size: number) => maxBytes.current !== null && size > maxBytes.current;
  const tooBigText = () => tr.current.t('ch.up.tooBig', { size: formatBytes(maxBytes.current ?? 0) });

  const start = useCallback((item: TrayItem) => {
    launched.current.add(item.key);
    const ctrl = new AbortController();
    aborts.current.set(item.key, ctrl);
    dispatch({ type: 'start', key: item.key });
    const form = new FormData();
    form.append('file', item.file, item.name);
    api.post(`/chat/conversations/${conversationId}/attachments`, form, {
      signal: ctrl.signal,
      onUploadProgress: (e) => { if (e.total) dispatch({ type: 'progress', key: item.key, progress: e.loaded / e.total }); },
    })
      .then((r) => {
        const a = normalizeAttachment(r.data as ChatAttachment);
        // Kutish paytida olib tashlangan bo'lsa — serverdagi nusxani ham o'chiramiz
        if (!itemsRef.current.some((i) => i.key === item.key)) { void api.delete(`/chat/attachments/${a.id}`).catch(() => {}); return; }
        dispatch({ type: 'done', key: item.key, attachment: a });
      })
      .catch((err) => {
        if (ctrl.signal.aborted) return;
        // Chegara keyin ma'lum bo'lgan yoki server 413 qaytargan bo'lsa ham sababi aniq aytiladi
        if (tooBig(item.size) || (err as { response?: { status?: number } })?.response?.status === 413) {
          dispatch({ type: 'error', key: item.key, error: maxBytes.current !== null ? tooBigText() : tr.current.t('ch.up.file_too_large'), retryable: false });
          return;
        }
        const { text, retryable } = uploadError(err, tr.current.language, tr.current.t);
        dispatch({ type: 'error', key: item.key, error: text, retryable });
      })
      .finally(() => { aborts.current.delete(item.key); launched.current.delete(item.key); });
  }, [conversationId]);

  // Navbat: bo'sh joy bo'lsa keyingisini boshlaymiz
  useEffect(() => {
    let active = items.filter((i) => i.status === 'uploading' || launched.current.has(i.key)).length;
    for (const i of items) {
      if (active >= PARALLEL) break;
      if (i.status === 'queued' && !launched.current.has(i.key)) { start(i); active++; }
    }
  }, [items, start]);

  // Yopilganda: to'xtatish, yuborilmaganlarni o'chirish, lokal ko'rinishlarni bo'shatish
  useEffect(() => {
    const ab = aborts.current;
    const com = committed.current;
    return () => {
      ab.forEach((c) => c.abort());
      for (const i of itemsRef.current) {
        if (i.preview) URL.revokeObjectURL(i.preview);
        if (i.attachment && !com.has(i.attachment.id)) void api.delete(`/chat/attachments/${i.attachment.id}`).catch(() => {});
      }
    };
  }, []);

  /** Fayllarni qo'shadi; sig'maganlari soni qaytadi (10 tadan ortig'i). */
  const addFiles = useCallback((files: File[]): number => {
    const room = trayRoom(itemsRef.current);
    const take = files.slice(0, room);
    const items: TrayItem[] = take.map((file): TrayItem => ({
      key: `u${++seq}`,
      file,
      name: file.name || (file.type.startsWith('image/') ? `image-${seq}.${file.type.slice(6) || 'png'}` : `file-${seq}`),
      size: file.size,
      type: file.type,
      preview: file.type.startsWith('image/') ? URL.createObjectURL(file) : null,
      status: tooBig(file.size) ? 'error' : 'queued',
      progress: 0,
      attachment: null,
      error: tooBig(file.size) ? tooBigText() : null,
      retryable: false,
    }));
    if (items.length) {
      itemsRef.current = [...itemsRef.current, ...items];
      dispatch({ type: 'add', items });
    }
    return files.length - take.length;
  }, []);

  const remove = useCallback((key: string) => {
    const item = itemsRef.current.find((i) => i.key === key);
    if (!item) return;
    aborts.current.get(key)?.abort();
    if (item.preview) URL.revokeObjectURL(item.preview);
    if (item.attachment) void api.delete(`/chat/attachments/${item.attachment.id}`).catch(() => {});
    itemsRef.current = itemsRef.current.filter((i) => i.key !== key);
    dispatch({ type: 'remove', key });
  }, []);

  const retry = useCallback((key: string) => dispatch({ type: 'retry', key }), []);

  /** Yuborishdan oldin: bu biriktirmalar endi xabarga tegishli — yopilganda o'chirilmaydi. */
  const commit = useCallback((ids: string[]) => { ids.forEach((id) => committed.current.add(id)); }, []);

  /**
   * Xabar yuborilgach: yuborish paytida navbatda bo'lgan fayllar (tayyorlari va xatolilari — ular yuborilmadi) olib tashlanadi.
   * Yuborish davomida qo'shilganlari qoladi.
   */
  const consume = useCallback((keys: string[]) => {
    const gone = new Set(keys);
    for (const i of itemsRef.current) if (gone.has(i.key) && i.preview) URL.revokeObjectURL(i.preview);
    itemsRef.current = itemsRef.current.filter((i) => !gone.has(i.key));
    keys.forEach((key) => dispatch({ type: 'remove', key }));
  }, []);

  return { items, addFiles, remove, retry, commit, consume };
}
