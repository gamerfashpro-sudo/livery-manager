import { defineConfig } from 'vite';
import react from '@vitejs/plugin-react';

// base './' — dist открывается из локальной папки внутри WebView2
export default defineConfig({
  plugins: [react()],
  base: './',
  build: { outDir: 'dist', assetsInlineLimit: 0 },
});
