import tailwindcss from '@tailwindcss/vite';
import react from '@vitejs/plugin-react';
import path from 'path';
import {defineConfig} from 'vitest/config';

export default defineConfig(() => {
  return {
    plugins: [react(), tailwindcss()],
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
