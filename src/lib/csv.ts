/** CSV yuklab olish. Excel uchun BOM; formula sifatida bajariladigan qiymatlar (=, +, -, @) zararsizlantiriladi. */
export function downloadCsv(fileName: string, columns: string[], rows: Record<string, unknown>[], header: (column: string) => string = (c) => c,
  format: (column: string, value: unknown) => unknown = (_c, v) => v) {
  const cell = (v: unknown) => {
    let s = v === null || v === undefined ? '' : String(v);
    if (typeof v === 'string' && /^[=+\-@\t\r]/.test(s)) s = `'${s}`;
    return `"${s.replace(/"/g, '""')}"`;
  };
  const text = [columns.map((c) => cell(header(c))).join(','), ...rows.map((r) => columns.map((c) => cell(format(c, r[c]))).join(','))].join('\r\n');
  const url = URL.createObjectURL(new Blob(['﻿' + text], { type: 'text/csv;charset=utf-8' }));
  const a = document.createElement('a');
  a.href = url;
  a.download = fileName;
  a.click();
  URL.revokeObjectURL(url);
}
