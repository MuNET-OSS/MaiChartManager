import { computed, defineComponent, onMounted, onUnmounted, ref, watch } from 'vue';
import { useIntervalFn, useMediaQuery, useWindowFocus } from '@vueuse/core';
import { useI18n } from 'vue-i18n';
import api from '@/client/api';
import { isStandaloneMode, modInfo, standaloneOptPath, version } from '@/store/refs';
import { presentMonitorStatus, startPresentMonitorStream, stopPresentMonitorStream } from '@/store/presentMonitor';
import { refreshSystemStatus } from '@/store/systemStatus';
import { ensureBackendUrl } from '@/utils/ensureBackendUrl';
import GameStatus from './GameStatus';
import GameVersion from './GameVersion';
import HardwareStatus from './HardwareStatus';
import ModInfo from './ModInfo';
import PresentMonitorStatus from './PresentMonitorStatus';
import styles from './style.module.sass';

const POLL_INTERVAL_MS = 4000;

export default defineComponent({
  setup() {
    const { t } = useI18n();
    const focused = useWindowFocus();
    const isVisible = useMediaQuery('(min-width: 768px)');
    const backendReady = ref(false);
    // 必须等 GetAppVersion 确认非独立模式后才开启系统状态轮询与性能监控流，避免独立模式启动瞬间发出无效请求
    const versionLoaded = computed(() => version.value !== undefined);
    const shouldPoll = computed(() => backendReady.value && versionLoaded.value && !isStandaloneMode.value && focused.value && isVisible.value);

    const { pause, resume } = useIntervalFn(
      () => {
        if (!shouldPoll.value) return;
        void refreshSystemStatus();
      },
      POLL_INTERVAL_MS,
      { immediate: false },
    );

    let disposed = false;
    let streamStarted = false;

    onMounted(async () => {
      await ensureBackendUrl();
      if (disposed) return;
      backendReady.value = true;
    });

    onUnmounted(() => {
      disposed = true;
      if (streamStarted) {
        stopPresentMonitorStream();
      }
    });

    watch([backendReady, versionLoaded, isStandaloneMode], ([ready, loaded, standalone]) => {
      if (!ready || !loaded) return;
      if (standalone) {
        if (streamStarted) {
          stopPresentMonitorStream();
          streamStarted = false;
        }
        return;
      }
      if (!streamStarted) {
        // 性能监控流独立于窗口焦点，确保双屏副屏观察时实时刷新
        startPresentMonitorStream();
        streamStarted = true;
        if (isVisible.value && !focused.value) {
          void refreshSystemStatus();
        }
      }
    }, { immediate: true });

    watch(shouldPoll, (active) => {
      if (active) {
        void refreshSystemStatus();
        resume();
      } else {
        pause();
      }
    }, { immediate: true });

    const divider = () => <div class="w-px h-3 bg-black/12 shrink-0" />;

    return () => isStandaloneMode.value ? (
      <div
        class={[
          styles.statusBar,
          'hidden md:flex items-center justify-between gap-2 px-2.5 h-6.5 text-xs select-none shrink-0',
          'border-t border-t-solid border-t-amber-300 bg-amber-50',
          'text-amber-950 whitespace-nowrap of-hidden z-20',
        ]}
      >
        <div class="flex items-center gap-2 min-w-0 of-hidden">
          <span class="inline-flex items-center gap-1 px-1.5 py-0.25 rounded bg-amber-500 text-white font-semibold shrink-0">
            <span class="i-mdi-package-variant-closed text-xs" />
            {t('standalone.modeName')}
          </span>
          <span class="truncate op-85" title={standaloneOptPath.value}>
            {standaloneOptPath.value || '—'}
          </span>
        </div>
        <button
          class="inline-flex items-center gap-1 px-1.5 py-0.25 rounded border-none bg-transparent hover:bg-amber-200/70 text-amber-900 text-xs cursor-pointer shrink-0 transition-colors"
          onClick={() => void api.OpenStandaloneOptFolder()}
        >
          <span class="i-mdi-folder-open-outline text-sm" />
          <span>{t('standalone.openFolder')}</span>
        </button>
      </div>
    ) : (
      <div
        class={[
          styles.statusBar,
          'hidden md:flex items-center justify-between gap-2 px-2.5 h-6.5 text-xs select-none shrink-0',
          'border-t border-t-solid border-t-[oklch(0.9_0.02_var(--hue))] bg-[oklch(0.98_0.01_var(--hue))]',
          'text-gray-700 whitespace-nowrap of-hidden z-20',
        ]}
      >
        {/* 左侧：游戏版本 | Sinmai 进程 | Mod 版本 */}
        <div class="flex items-center gap-1.5 min-w-0 of-hidden">
          <GameVersion />
          {divider()}
          <GameStatus />
          {presentMonitorStatus.value?.available && presentMonitorStatus.value?.running && (
            <>
              {divider()}
              <PresentMonitorStatus />
            </>
          )}
          {modInfo.value && (
            <>
              {divider()}
              <ModInfo />
            </>
          )}
        </div>

        {/* 右侧：1P / 2P 硬件状态（仅 Windows 可用） */}
        <HardwareStatus />
      </div>
    );
  },
});
