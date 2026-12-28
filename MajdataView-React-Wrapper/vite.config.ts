import { defineConfig } from 'vite';
import tailwindcss from '@tailwindcss/vite';

export default defineConfig({
  base: '/chart-preview/',
  publicDir: '../MajdataView-js/skin',
  plugins: [tailwindcss()],
  build: {
    outDir: '../MaiChartManager.Front/public/chart-preview',
    emptyOutDir: true,
  },
});
