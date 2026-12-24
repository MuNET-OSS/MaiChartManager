import { computed, ref } from 'vue';
import api from '@/client/api';
import { globalCapture, modInfo, updateModInfo, version } from '@/store/refs';

export const exclusiveFullscreenProxyModal = ref<'rename' | 'reinstall' | null>(null);

const optimisticDisabled = ref<boolean | null>(null);
let pendingTarget: boolean | null = null;
let isSyncing = false;

export const isFullscreenOptimizationsDisabled = computed(
  () => optimisticDisabled.value ?? Boolean(modInfo.value?.isFullscreenOptimizationsDisabled),
);

export const maybePromptExclusiveFullscreenProxy = () => {
  if (exclusiveFullscreenProxyModal.value !== null) return;
  if (version.value?.platform !== 'Windows') return;
  const info = modInfo.value;
  if (!info?.melonLoaderInstalled || info.melonLoaderProxy !== 'version.dll') return;

  // 非推荐版本统一建议重新安装，推荐版本且代理支持改名才走直接重命名。
  if (info.isMelonLoaderRecommendedVersion && info.canRenameMelonLoaderToWinHttp) {
    exclusiveFullscreenProxyModal.value = 'rename';
  } else {
    exclusiveFullscreenProxyModal.value = 'reinstall';
  }
};

export const setFullscreenOptimizationsDisabled = async (disabled: boolean, errorContext: string) => {
  optimisticDisabled.value = disabled;
  pendingTarget = disabled;
  if (isSyncing) return;

  isSyncing = true;
  try {
    while (pendingTarget !== null) {
      const next = pendingTarget;
      pendingTarget = null;
      const result = (await api.SetDisableFullscreenOptimizations({ disabled: next })).data;
      if (modInfo.value) {
        modInfo.value = {
          ...modInfo.value,
          isFullscreenOptimizationsDisabled: result,
        };
      }
    }
  } catch (e) {
    pendingTarget = null;
    optimisticDisabled.value = null;
    await updateModInfo().catch(() => {});
    globalCapture(e, errorContext);
  } finally {
    isSyncing = false;
    optimisticDisabled.value = null;
  }
};

export const toggleFullscreenOptimizationsDisabled = (disabled: boolean, errorContext: string) => {
  void setFullscreenOptimizationsDisabled(disabled, errorContext);
  if (disabled) {
    maybePromptExclusiveFullscreenProxy();
  }
};
