import { defineConfig } from 'vite';
import tailwindcss from '@tailwindcss/vite';

export default defineConfig({
  base: '/chart-preview/',
  publicDir: '../MajdataView-js/skin',
  plugins: [tailwindcss()],
  build: {
    outDir: '../wwwroot/chart-preview',
    emptyOutDir: true,
  },
  server: {
    port: 5183,
    strictPort: true,
    proxy: {
      '/MaiChartManagerServlet': 'http://localhost:5181',
    },
  },
});
