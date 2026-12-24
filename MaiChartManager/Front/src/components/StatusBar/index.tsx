import { defineComponent, onMounted, ref, watch } from 'vue';
import { useIntervalFn, useWindowFocus } from '@vueuse/core';
import { modInfo } from '@/store/refs';
import { refreshSystemStatus } from '@/store/systemStatus';
import { ensureBackendUrl } from '@/utils/ensureBackendUrl';
import GameStatus from './GameStatus';
import GameVersion from './GameVersion';
import HardwareStatus from './HardwareStatus';
import ModInfo from './ModInfo';
import styles from './style.module.sass';

const POLL_INTERVAL_MS = 4000;

export default defineComponent({
  setup() {
    const focused = useWindowFocus();
    const backendReady = ref(false);

    const { pause, resume } = useIntervalFn(
      () => {
        if (!backendReady.value) return;
        void refreshSystemStatus();
      },
      POLL_INTERVAL_MS,
      { immediate: false },
    );

    onMounted(async () => {
      await ensureBackendUrl();
      backendReady.value = true;
      void refreshSystemStatus();
      if (focused.value) resume();
    });

    watch(focused, (isFocused) => {
      if (!backendReady.value) return;
      if (isFocused) {
        void refreshSystemStatus();
        resume();
      } else {
        pause();
      }
    });

    const divider = () => <div class="w-px h-3 bg-black/12 shrink-0" />;

    return () => (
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
