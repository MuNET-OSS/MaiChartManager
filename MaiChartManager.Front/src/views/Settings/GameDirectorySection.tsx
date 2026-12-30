import { computed, defineComponent, ref, watch } from "vue";
import { Button, Section, theme } from "@munet/ui";
import { useI18n } from "vue-i18n";
import api from "@/client/api";
import {
  assetDirs,
  isStandaloneMode,
  selectedADir,
  selectMusicId,
  splashLoading,
  standaloneOptPath,
  updateAll,
} from "@/store/refs";
import { refreshSystemStatus } from "@/store/systemStatus";
import { switchToStandaloneOpt } from "@/utils/standaloneMode";

export default defineComponent({
  setup() {
    const { t } = useI18n();

    const gamePath = ref('');
    const switching = ref(false);
    const error = ref('');
    const historyPaths = ref<string[]>([]);

    const currentPath = computed(() => (isStandaloneMode.value ? standaloneOptPath.value : gamePath.value));

    const loadDirectoryState = async () => {
      if (isStandaloneMode.value) {
        try {
          const res = await api.GetOptPathHistory();
          historyPaths.value = res.data || [];
        } catch {
          historyPaths.value = [];
        }
        return;
      }
      try {
        const res = await api.GetGamePath();
        gamePath.value = res.data || '';
      } catch {}
      try {
        const res = await api.GetGamePathHistory();
        historyPaths.value = res.data || [];
      } catch {
        historyPaths.value = [];
      }
    };

    watch(isStandaloneMode, () => {
      void loadDirectoryState();
    }, { immediate: true });

    const switchGameDirectory = async (path: string) => {
      if (switching.value) return;
      error.value = '';
      switching.value = true;
      // 同步拉起全屏 Splash，确保在异步请求发出前就封住侧边栏切页等操作
      splashLoading.value = true;
      try {
        await api.SetGamePath(path, { save: true });
        selectedADir.value = 'A000';
        selectMusicId.value = 0;
        await api.InitializeGameData();
        await updateAll();
        await refreshSystemStatus();
        if (assetDirs.value.length > 0 && !assetDirs.value.some(d => d.dirName === selectedADir.value)) {
          selectedADir.value = assetDirs.value[assetDirs.value.length - 1].dirName!;
        }
        gamePath.value = path;
        await loadDirectoryState();
      } catch {
        error.value = t('settings.changeDirectoryFailed');
      } finally {
        switching.value = false;
        splashLoading.value = false;
      }
    };

    const switchStandaloneDirectory = async (path: string) => {
      if (switching.value) return;
      error.value = '';
      switching.value = true;
      try {
        await switchToStandaloneOpt(path);
        await loadDirectoryState();
      } catch {
        error.value = t('settings.changeDirectoryFailed');
      } finally {
        switching.value = false;
      }
    };

    const handleChangeDirectory = async () => {
      if (switching.value) return;
      error.value = '';
      try {
        const res = await api.OpenFolderDialog();
        if (!res.data) return;
        if (isStandaloneMode.value) {
          await switchStandaloneDirectory(res.data);
        } else {
          await switchGameDirectory(res.data);
        }
      } catch {
        error.value = t('settings.changeDirectoryFailed');
      }
    };

    const handleSwitchToFullMode = async () => {
      if (switching.value) return;
      error.value = '';
      try {
        const res = await api.OpenFolderDialog();
        if (!res.data) return;
        await switchGameDirectory(res.data);
      } catch {
        error.value = t('settings.changeDirectoryFailed');
      }
    };

    const handleSwitchToStandaloneMode = async () => {
      if (switching.value) return;
      error.value = '';
      try {
        const res = await api.OpenFolderDialog();
        if (!res.data) return;
        await switchStandaloneDirectory(res.data);
      } catch {
        error.value = t('settings.changeDirectoryFailed');
      }
    };

    const handleSwitchToHistory = async (path: string) => {
      if (path === currentPath.value || switching.value) return;
      if (isStandaloneMode.value) {
        await switchStandaloneDirectory(path);
      } else {
        await switchGameDirectory(path);
      }
    };

    const handleDeleteHistory = async (path: string) => {
      try {
        if (isStandaloneMode.value) {
          await api.DeleteOptPathHistory(path);
        } else {
          await api.DeleteGamePathHistory(path);
        }
        historyPaths.value = historyPaths.value.filter(p => p !== path);
      } catch {}
    };

    return () => (
      <div class="mb-6">
        <div class="text-lg font-semibold mb-3 text-[var(--link-color)]">
          {isStandaloneMode.value ? t('standalone.optDirectory') : t('settings.gameDirectory')}
        </div>
        <div class="rounded-xl bg-white/60 p-4 flex flex-col gap-4 border border-gray-200 border-solid">
          <div class="flex items-center gap-3 flex-wrap">
            {isStandaloneMode.value && (
              <span class="shrink-0 inline-flex items-center gap-1 px-2 py-0.5 rounded-md text-xs font-semibold bg-amber-100 text-amber-800 border border-amber-300 border-solid">
                <span class="i-mdi-package-variant-closed text-sm" />
                {t('standalone.modeName')}
              </span>
            )}
            <span class="shrink-0 op-60">{t('settings.currentPath')}</span>
            <span class="text-sm break-all">{currentPath.value || '—'}</span>
          </div>
          <div class="flex items-center gap-3 flex-wrap">
            <Button
              disabled={switching.value}
              onClick={handleChangeDirectory}
              ing={switching.value}
            >
              {isStandaloneMode.value ? t('standalone.switchOptDir') : t('settings.changeDirectory')}
            </Button>
            {isStandaloneMode.value ? (
              <>
                <Button
                  variant="secondary"
                  disabled={switching.value}
                  onClick={() => void api.OpenStandaloneOptFolder()}
                >
                  {t('standalone.openFolder')}
                </Button>
                <Button
                  variant="secondary"
                  disabled={switching.value}
                  onClick={handleSwitchToFullMode}
                >
                  {t('standalone.switchToFull')}
                </Button>
              </>
            ) : (
              <>
                <Button
                  variant="secondary"
                  disabled={switching.value}
                  onClick={() => void api.SwitchToSetMode()}
                >
                  {t('settings.switchMode')}
                </Button>
                <Button
                  variant="secondary"
                  disabled={switching.value}
                  onClick={handleSwitchToStandaloneMode}
                >
                  {t('standalone.switchToStandalone')}
                </Button>
              </>
            )}
            {error.value && <span class="text-red-500 text-sm">{error.value}</span>}
          </div>
          {/* History */}
          <Section title={t('settings.historyPath')} icon="i-solar:history-linear">
            {historyPaths.value.length === 0
              ? <span class="text-sm op-50">{t('settings.noHistory')}</span>
              : historyPaths.value.map(path => (
                <div
                  class={[
                    'flex items-center gap-2 px-3 py-1 rounded-lg cursor-pointer',
                    theme.value.listItemHover,
                    path === currentPath.value && theme.value.listItem,
                  ]}
                  key={path}
                  onClick={() => handleSwitchToHistory(path)}
                >
                  <div class="i-material-symbols:folder-outline-rounded text-lg op-70 shrink-0" />
                  <span class="text-sm break-all grow">{path}</span>
                  <button
                    onClick={(e: Event) => { e.stopPropagation(); handleDeleteHistory(path); }}
                  >
                    <div class="i-tabler:trash text-base op-80 text-sm" />
                  </button>
                </div>
              ))
            }
          </Section>
        </div>
      </div>
    );
  },
});
