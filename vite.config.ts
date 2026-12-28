import tailwindcss from '@tailwindcss/vite';
import react from '@vitejs/plugin-react';
import fs from 'fs';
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


/**
 * Emoji ma'lumotlari (frimousse → Emojibase) o'z serverimizdan: CSP `connect-src 'self'`, CDN'ga so'rov yo'q.
 * Manba — `emojibase-data` npm paketi (package-lock'da qotirilgan). Build'da `assets/emojibase/<versiya>/<til>/*.json`
 * sifatida chiqariladi (Caddy /assets/* ni immutable keshlaydi — versiya yo'lda), dev'da shu yo'l node_modules'dan beriladi.
 * Faqat ilova ishlatadigan tillar (uz/uz-Cyrl/ru → ru, en → en) va kutubxona so'raydigan ikki fayl.
 */
const EMOJIBASE_LOCALES = ['en', 'ru'];
const EMOJIBASE_FILES = ['data.json', 'messages.json'];
function emojibaseSelfHost(): Plugin {
  const pkgDir = path.resolve(__dirname, 'node_modules/emojibase-data');
  const version = (JSON.parse(fs.readFileSync(path.join(pkgDir, 'package.json'), 'utf8')) as { version: string }).version;
  const base = `assets/emojibase/${version}`;
  const VIRTUAL = 'virtual:emojibase-url';
  return {
    name: 'emojibase-self-host',
    resolveId(id) { return id === VIRTUAL ? '\0' + VIRTUAL : undefined; },
    load(id) { return id === '\0' + VIRTUAL ? `export default ${JSON.stringify('/' + base)};` : undefined; },
    configureServer(server) {
      server.middlewares.use((req, res, next) => {
        const url = (req.url ?? '').split('?')[0];
        const m = url.startsWith('/' + base + '/') ? url.slice(base.length + 2).split('/') : null;
        if (!m || m.length !== 2 || !EMOJIBASE_LOCALES.includes(m[0]) || !EMOJIBASE_FILES.includes(m[1])) return next();
        res.setHeader('Content-Type', 'application/json');
        if (req.method === 'HEAD') { res.end(); return; }
        fs.createReadStream(path.join(pkgDir, m[0], m[1])).pipe(res);
      });
    },
    generateBundle() {
      for (const loc of EMOJIBASE_LOCALES) for (const f of EMOJIBASE_FILES) {
        this.emitFile({ type: 'asset', fileName: `${base}/${loc}/${f}`, source: fs.readFileSync(path.join(pkgDir, loc, f)) });
      }
    },
  };
}

export default defineConfig(() => {
  return {
    plugins: [react(), tailwindcss(), i18nSplit(), emojibaseSelfHost()],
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
