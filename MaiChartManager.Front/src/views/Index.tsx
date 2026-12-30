import { computed, defineComponent, onMounted, ref, Transition, watch, watchEffect, type Component } from 'vue';
import { showTransactionalDialog } from '@munet/ui';
import GenreVersionManager from './GenreVersionManager';
import { globalCapture, updateAll, updateVersion, version, assetDirs, selectedADir, sidebarActive, splashLoading, isStandaloneMode, standaloneOptPath } from '@/store/refs';
import ModManager from '@/views/ModManager';
import { captureException } from '@sentry/vue';
import { HardwareAccelerationStatus, LicenseStatus } from '@/client/apiGen';
import { useI18n } from 'vue-i18n';
import DragDropDispatcher, { mainDivRef } from '@/components/DragDropDispatcher';
import Sidebar, { SidebarItem } from '@/components/Sidebar';
import StatusBar from '@/components/StatusBar';
import BatchActionButton from '@/views/BatchAction';
import Charts from './Charts';
import Tools from './Tools';
import Settings from './Settings';
import Splash from '@/components/Splash';
import { ensureBackendUrl } from '@/utils/ensureBackendUrl';
import ChangelogModal from '@/components/ChangelogModal';
import { isLocalHost } from '@/client/api';
import styles from './Index.module.sass';

const tabOrder = ['charts', 'mods', 'batch', 'genres', 'tools', 'settings'] as const satisfies readonly SidebarItem[];

const tabViews = {
  charts: Charts,
  mods: ModManager,
  batch: BatchActionButton,
  genres: GenreVersionManager,
  tools: Tools,
  settings: Settings,
} satisfies Record<SidebarItem, Component>;

export default defineComponent({
  setup() {
    const { t } = useI18n();
    const transitionName = ref('tab-forward');
    const activeView = computed(() => tabViews[sidebarActive.value]);

    watch(sidebarActive, (current, previous) => {
      transitionName.value = tabOrder.indexOf(current) < tabOrder.indexOf(previous)
        ? 'tab-reverse'
        : 'tab-forward';
    });

    // 随模式、目录和语言变化实时更新页面标题
    watchEffect(() => {
      document.title = isStandaloneMode.value
        ? `MaiChartManager - ${t('standalone.modeName')}${standaloneOptPath.value ? ` - ${standaloneOptPath.value}` : ''}`
        : `MaiChartManager (${location.host})`;
    });

    onMounted(async () => {
      splashLoading.value = true;
      addEventListener('unhandledrejection', (event) => {
        console.log(event);
        captureException(event.reason?.error || event.reason, {
          tags: { context: 'unhandledrejection' },
        });
      });

      // 本地宿主（Windows WebView2 / Photino）下目录操作走后端原生对话框，不需要 File System Access API；
      // 仅当是远程浏览器时才检测并提示浏览器不支持
      if (!isLocalHost && window.showDirectoryPicker === undefined) {
        const showError = () => {
          showTransactionalDialog(
            t('error.browserUnsupported.title'),
            t('error.browserUnsupported.content'),
            [{ text: t('error.browserUnsupported.confirm'), action: true }],
          );
        };
        window.showDirectoryPicker = () => {
          showError();
          throw new DOMException(t('error.browserUnsupported.title'), 'AbortError');
        };
        showError();
      }

      await ensureBackendUrl();
      try {
        await updateAll();
        if (version.value?.license === LicenseStatus.Pending || version.value?.hardwareAcceleration === HardwareAccelerationStatus.Pending) {
          setTimeout(updateVersion, 2000);
        }
        if (isStandaloneMode.value) {
          selectedADir.value = 'OPT';
        } else if (assetDirs.value.length > 0) {
          const exists = assetDirs.value.some(d => d.dirName === selectedADir.value);
          if (!exists) {
            selectedADir.value = assetDirs.value[assetDirs.value.length - 1].dirName!;
          }
        }
      } catch (err) {
        globalCapture(err, t('error.initFailed'));
      } finally {
        splashLoading.value = false;
      }
    });


    return () => (
      <div class="md:h-100dvh md:flex md:flex-col md:of-hidden" ref={mainDivRef as any}>
        <DragDropDispatcher />
        <Splash show={splashLoading.value} />
        <ChangelogModal ready={!splashLoading.value} />
        <div class="md:flex-1 md:min-h-0 md:flex md:flex-col" inert={splashLoading.value}>
          <div class={['grid cols-1 pb-14 md:pb-0 md:cols-[auto_1fr] md:flex-1 md:min-h-0']}>
            <Sidebar v-model:active={sidebarActive.value} />
            {/* 窄屏下底部导航是 fixed 的 3.5rem（grid 的 pb-14 正好让出这块），
                内容区必须去掉它，否则页面底部 3.5rem 永远被导航条盖住 */}
            <div class="h-[calc(100dvh-3.5rem)] md:h-full min-w-0 of-hidden">
              <Transition name={transitionName.value} mode="out-in">
                <div key={sidebarActive.value} class={styles.page}>
                  <activeView.value />
                </div>
              </Transition>
            </div>
          </div>
          <StatusBar />
        </div>
      </div>
    );
  },
});
