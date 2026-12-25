import { computed, ref } from 'vue';
import api from '@/client/api';
import { globalCapture, modInfo, updateModInfo, version } from '@/store/refs';

export const exclusiveFullscreenProxyModal = ref<'rename' | 'reinstall' | null>(null);

const optimisticDisabled = ref<boolean | null>(null);
let pendingTarget: boolean | null = null;
let pendingErrorContext = '';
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
  pendingErrorContext = errorContext;
  if (isSyncing) return;

  isSyncing = true;
  try {
    while (pendingTarget !== null) {
      const next = pendingTarget;
      const nextErrorContext = pendingErrorContext;
      pendingTarget = null;
      try {
        const result = (await api.SetDisableFullscreenOptimizations({ disabled: next })).data;
        if (modInfo.value) {
          modInfo.value = {
            ...modInfo.value,
            isFullscreenOptimizationsDisabled: result,
          };
        }
      } catch (e) {
        if (pendingTarget === null) {
          optimisticDisabled.value = null;
        }
        let refreshed = false;
        try {
          await updateModInfo();
          refreshed = true;
        } catch {}
        globalCapture(e, nextErrorContext);
        // 刷新成功后，若真实状态已与待同步目标一致则不再重复发请求
        if (
          refreshed
          && pendingTarget !== null
          && modInfo.value
          && Boolean(modInfo.value.isFullscreenOptimizationsDisabled) === pendingTarget
        ) {
          pendingTarget = null;
        }
      }
    }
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
