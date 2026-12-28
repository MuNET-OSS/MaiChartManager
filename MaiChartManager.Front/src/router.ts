import { createRouter, createWebHashHistory } from 'vue-router';
import Index from '@/views/Index';
import FancyTool from '@/views/FancyTool';
import PresentMonitor from '@/views/PresentMonitor';
import Oobe from '@/views/Oobe';

const router = createRouter({
  history: createWebHashHistory(),
  routes: [
    { path: '/', component: Index },
    { path: '/fancy-tool', component: FancyTool },
    { path: '/present-monitor', component: PresentMonitor },
    { path: '/oobe', component: Oobe, name: 'oobe' },
    { path: '/server', component: Oobe, name: 'server' },
    { path: '/set-mode', component: Oobe, name: 'set-mode' },
  ],
});

export default router;
