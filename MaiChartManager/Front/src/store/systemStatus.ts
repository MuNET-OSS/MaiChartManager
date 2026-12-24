import { ref } from 'vue';
import api from '@/client/api';
import type { SystemStatusDto } from '@/client/apiGen';

export const systemStatus = ref<SystemStatusDto | null>(null);
export const systemStatusLoading = ref(false);

let inFlight: Promise<void> | null = null;
let queued: Promise<void> | null = null;

export const refreshSystemStatus = (): Promise<void> => {
  if (inFlight) {
    // 切换目录或终止进程时可能撞上旧请求，等它结束后再排队补发一次新请求
    if (!queued) {
      queued = inFlight.then(() => {
        queued = null;
        return refreshSystemStatus();
      });
    }
    return queued;
  }
  systemStatusLoading.value = true;
  inFlight = (async () => {
    try {
      const res = await api.GetSystemStatus();
      systemStatus.value = res.data;
    } catch (err) {
      // 状态栏轮询失败时静默记录，避免频繁打扰用户
      console.debug('Failed to refresh system status', err);
    } finally {
      inFlight = null;
      if (!queued) {
        systemStatusLoading.value = false;
      }
    }
  })();
  return inFlight;
};
