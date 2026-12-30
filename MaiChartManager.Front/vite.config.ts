import { sentryVitePlugin } from "@sentry/vite-plugin";
import { defineConfig } from 'vite';
import vueJsx from '@vitejs/plugin-vue-jsx';
import vue from '@vitejs/plugin-vue';
import UnoCSS from 'unocss/vite';
import ViteYaml from '@modyfi/vite-plugin-yaml';
import svgLoader from 'vite-svg-loader'

// https://vitejs.dev/config/
export default defineConfig(({ command }) => ({
  plugins: [
    vue(),
    vueJsx(),
    UnoCSS(),
    ViteYaml(),
    svgLoader(),
    sentryVitePlugin({
      org: "sentry",
      project: "maichartmanager-front",
      disable: command === 'serve',
      url: "https://sentry.c5y.moe",
    })
  ],
  resolve: {
    alias: {
      '@': '/src',
    },
  },
  build: {
    outDir: '../wwwroot',
    emptyOutDir: true,
    sourcemap: true
  },
  server: {
    proxy: {
      '/MaiChartManagerServlet': 'http://localhost:5181',
      '/chart-preview': {
        target: 'http://localhost:5183',
        ws: true, // 为了使Vite的代码更新通知能够正常送达浏览器，不然热更新会失效
      },
    },
    port: 5182,
    fs: {
      strict: false,
    }
  }
}));
