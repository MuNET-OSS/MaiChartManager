import { ref } from 'vue';
import api from '@/client/api';
import type { SystemStatusDto } from '@/client/apiGen';

export const systemStatus = ref<SystemStatusDto | null>(null);
export const systemStatusLoading = ref(false);

let inFlight: Promise<void> | null = null;

export const refreshSystemStatus = async () => {
  if (inFlight) return inFlight;
  systemStatusLoading.value = true;
  inFlight = (async () => {
    try {
      const res = await api.GetSystemStatus();
      systemStatus.value = res.data;
    } catch (err) {
      // 状态栏轮询失败时静默记录，避免频繁打扰用户
      console.debug('Failed to refresh system status', err);
    } finally {
      systemStatusLoading.value = false;
      inFlight = null;
    }
  })();
  return inFlight;
};
