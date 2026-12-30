import api from '@/client/api';
import { assetDirs, selectedADir, selectMusicId, splashLoading, updateAll } from '@/store/refs';
import { leftPanel, rightPanel } from '@/views/Charts/refs';

/**
 * 兼容 Windows 与 POSIX 分隔符，提取目录末尾名称用于紧凑展示
 */
export const getPathDisplayName = (path: string) => {
  const trimmed = path.replace(/[\\/]+$/, '');
  if (!trimmed) return path;
  const parts = trimmed.split(/[\\/]/);
  return parts[parts.length - 1] || trimmed;
};

/**
 * 进入或切换独立转谱模式的目标 opt 目录，同步重置界面状态并重载后端数据
 */
export const switchToStandaloneOpt = async (path: string) => {
  // 同步拉起全屏 Splash，确保在异步请求发出前就封住侧边栏切页等操作
  splashLoading.value = true;
  try {
    await api.SetStandaloneOptPath(path, { save: true });
    selectMusicId.value = 0;
    selectedADir.value = 'OPT';
    leftPanel.value = 'musicList';
    rightPanel.value = 'musicEdit';
    await api.InitializeGameData();
    await updateAll();
    if (assetDirs.value.length > 0 && !assetDirs.value.some(d => d.dirName === selectedADir.value)) {
      selectedADir.value = assetDirs.value[assetDirs.value.length - 1].dirName!;
    }
  } finally {
    splashLoading.value = false;
  }
};
