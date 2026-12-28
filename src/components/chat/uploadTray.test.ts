import { describe, expect, it } from 'vitest';
import { MAX_ATTACHMENTS, trayBusy, trayCanSend, trayProgress, trayReadyIds, trayReducer, trayRoom, type TrayItem } from './uploadTray';
import { uploadError } from './uploadErrors';

const item = (key: string, o: Partial<TrayItem> = {}): TrayItem => ({
  key, file: new Blob(['x']) as File, name: `${key}.txt`, size: 100, type: 'text/plain', preview: null,
  status: 'queued', progress: 0, attachment: null, error: null, retryable: false, ...o,
});
const att = (id: string) => ({ id, kind: 'file' as const, name: id, contentType: 'text/plain', size: 1, width: null, height: null, hasThumb: false });

describe('trayReducer', () => {
  it('caps at 10 files', () => {
    const s = trayReducer([], { type: 'add', items: Array.from({ length: 12 }, (_, i) => item(`k${i}`)) });
    expect(s).toHaveLength(MAX_ATTACHMENTS);
    expect(trayRoom(s)).toBe(0);
  });
  it('walks queued → uploading → done', () => {
    let s = trayReducer([], { type: 'add', items: [item('a'), item('b')] });
    s = trayReducer(s, { type: 'start', key: 'a' });
    s = trayReducer(s, { type: 'progress', key: 'a', progress: 0.5 });
    expect(s[0]).toMatchObject({ status: 'uploading', progress: 0.5 });
    // progress never goes backwards and only applies while uploading
    s = trayReducer(s, { type: 'progress', key: 'a', progress: 0.2 });
    expect(s[0].progress).toBe(0.5);
    s = trayReducer(s, { type: 'progress', key: 'b', progress: 0.9 });
    expect(s[1].progress).toBe(0);
    expect(trayBusy(s)).toBe(true);
    s = trayReducer(s, { type: 'done', key: 'a', attachment: att('A') });
    s = trayReducer(s, { type: 'error', key: 'b', error: 'Virus topildi', retryable: false });
    expect(trayBusy(s)).toBe(false);
    expect(trayReadyIds(s)).toEqual(['A']);
    expect(trayCanSend(s, '')).toBe(true);
  });
  it('cannot send while uploading or with only failed files', () => {
    const uploading = [item('a', { status: 'uploading' })];
    expect(trayCanSend(uploading, 'matn')).toBe(false);
    const failed = [item('a', { status: 'error', error: 'x' })];
    expect(trayCanSend(failed, '')).toBe(false);
    expect(trayCanSend(failed, 'matn')).toBe(true);
    expect(trayCanSend([], '   ')).toBe(false);
  });
  it('retry resets only failed items; remove and clear', () => {
    let s = [item('a', { status: 'error', error: 'x', retryable: true }), item('b', { status: 'done', attachment: att('B') })];
    s = trayReducer(s, { type: 'retry', key: 'a' });
    expect(s[0]).toMatchObject({ status: 'queued', error: null });
    expect(trayReducer(s, { type: 'retry', key: 'b' })[1].status).toBe('done');
    expect(trayReducer(s, { type: 'remove', key: 'a' }).map((i) => i.key)).toEqual(['b']);
    expect(trayReducer(s, { type: 'clear' })).toEqual([]);
  });
  it('progress is weighted by size and ignores failed files', () => {
    const s = [item('a', { status: 'done', size: 300 }), item('b', { status: 'uploading', size: 100, progress: 0.5 }), item('c', { status: 'error', size: 1000 })];
    expect(trayProgress(s)).toBeCloseTo(350 / 400);
    expect(trayProgress([])).toBe(1);
  });
});

describe('uploadError', () => {
  const t = (k: string) => `T:${k}`;
  const res = (status: number, data: unknown) => ({ response: { status, data } });
  it('shows the server title in Uzbek, even for 503', () => {
    expect(uploadError(res(422, { title: 'Faylda virus topildi', code: 'malware_detected' }), 'uz', t)).toEqual({ text: 'Faylda virus topildi', retryable: false });
    expect(uploadError(res(503, { title: 'Antivirus ishlamayapti', code: 'scan_unavailable' }), 'uz', t)).toEqual({ text: 'Antivirus ishlamayapti', retryable: true });
  });
  it('translates known codes for ru/en', () => {
    expect(uploadError(res(400, { title: 'Bu turdagi fayl taqiqlangan', code: 'blocked_type' }), 'en', t).text).toBe('T:ch.up.blocked_type');
    expect(uploadError(res(413, ''), 'ru', t).text).toBe('T:ch.up.file_too_large');
  });
  it('network error is retryable', () => {
    expect(uploadError({ request: {} }, 'uz', t)).toEqual({ text: 'T:ch.up.network', retryable: true });
  });
  it('unknown error without title falls back', () => {
    expect(uploadError(res(500, {}), 'uz', t)).toEqual({ text: 'T:ch.up.failed', retryable: true });
  });
});
