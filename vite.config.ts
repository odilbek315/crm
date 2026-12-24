import tailwindcss from '@tailwindcss/vite';
import react from '@vitejs/plugin-react';
import path from 'path';
import { pathToFileURL } from 'url';
import type { Plugin } from 'vite';
import {defineConfig} from 'vitest/config';

/**
 * Til lug'atlarini alohida bo'laklarga ajratadi: `virtual:i18n/<til>` → faqat shu tilning kalit→matn jadvali.
 * Manba fayllar (src/lib/i18n-*.ts, [uz, ru, en] qatorlari) o'zgarmaydi. Build'da lug'at Node'da hisoblanadi
 * (faol bo'lmagan tillar asosiy JS'ga kirmaydi); dev/test rejimida manba to'g'ridan-to'g'ri import qilinadi (HMR ishlaydi).
 */
function i18nSplit(): Plugin {
  const PREFIX = 'virtual:i18n/';
  const LANGS = ['uz', 'uz-Cyrl', 'ru', 'en'];
  const dicts = path.resolve(__dirname, 'src/lib/i18n-dicts.ts');
  let serve = true;
  return {
    name: 'i18n-split',
    configResolved(c) { serve = c.command === 'serve'; },
    resolveId(id) { return id.startsWith(PREFIX) && LANGS.includes(id.slice(PREFIX.length)) ? '\0' + id : undefined; },
    async load(id) {
      if (!id.startsWith('\0' + PREFIX)) return undefined;
      const lang = JSON.stringify(id.slice(PREFIX.length + 1));
      if (serve) return `import { buildDictionary } from ${JSON.stringify(dicts)}; export default buildDictionary(${lang});`;
      const mod = await import(pathToFileURL(dicts).href) as { buildDictionary: (l: string) => Record<string, string> };
      return `export default ${JSON.stringify(mod.buildDictionary(JSON.parse(lang)))};`;
    },
  };
}

export default defineConfig(() => {
  return {
    plugins: [react(), tailwindcss(), i18nSplit()],
    // Birlik testlari src ichida (*.test.ts); E2E (Playwright) e2e/ papkasida alohida ishlaydi
    test: { include: ['src/**/*.test.{ts,tsx}'] },
    resolve: {
      alias: {
        '@': path.resolve(__dirname, '.'),
      },
    },
    server: {
      port: 5173,
      strictPort: true,
      // API: backend/scripts/dev.sh (http://127.0.0.1:5000). Cookie'lar Secure/__Host- bo'lgani uchun localhost orqali ochiladi.
      proxy: {
        '/api': { target: 'http://127.0.0.1:5000', changeOrigin: false, ws: true },
      },
      hmr: process.env.DISABLE_HMR !== 'true',
      watch: process.env.DISABLE_HMR === 'true' ? null : {},
    },
  };
});
