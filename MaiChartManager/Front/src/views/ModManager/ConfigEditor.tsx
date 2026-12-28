import { computed, defineComponent, nextTick, ref, Transition, watch } from "vue";

import api from "@/client/api";
import { globalCapture, modInfo, updateModInfo, updateMusicList, version } from "@/store/refs";
import { refreshSystemStatus } from "@/store/systemStatus";
import { AquaMaiConfigurator } from '@aquamai/config-editor';
import type { ConfigDto as EditorConfigDto } from '@aquamai/config-editor';
import { toEditorConfig, toSaveDto } from './editorAdapter';
import { getMcmSectionPanelOverride } from './sectionPanelOverride';
import { latestVersion, shouldShowUpdate, isMuModMode } from "./shouldShowUpdateController";
import ModInstallDropdown from "@/views/ModManager/ModInstallDropdown";
import { useI18n } from 'vue-i18n';
import { Button, DropMenu, Modal, addToast, Radio, theme } from '@munet/ui';
import { debounce } from 'perfect-debounce';
import AquaMaiSignatureStatusDisplay from "./AquaMaiSignatureStatusDisplay";
import BackupRestoreView from "./BackupRestoreView";
import styles from "./ConfigEditor.module.sass";
import { useAsyncState } from '@vueuse/core';
import { aquaMaiConfig as config, configReadErr, configReadErrTitle, updateAquaMaiConfig, configJustLoaded, muModChannel, isBothModsPresent, updateMuModChannel } from "./refs";
import {
  exclusiveFullscreenProxyModal,
  isFullscreenOptimizationsDisabled,
  maybePromptExclusiveFullscreenProxy,
  setFullscreenOptimizationsDisabled,
} from "./fullscreenOptimizations";

export default defineComponent({
  setup() {

    const { t } = useI18n();
    const editorConfig = ref<EditorConfigDto>();
    const showBackupRestore = ref(false);
    const { isLoading: installingMelonLoader, execute: installMelonLoader } = useAsyncState(async () => {
      await api.InstallMelonLoader()
      await updateModInfo()
    }, undefined, {
      immediate: false,
      onError: (e: any) => globalCapture(e, t('mod.installMelonLoaderFailed')),
    })

    const { isLoading: reinstallingMelonLoader, error: reinstallMelonLoaderError, execute: reinstallMelonLoader } = useAsyncState(async () => {
      try {
        await api.ReinstallMelonLoader()
      } catch (e) {
        await updateModInfo().catch(() => {})
        throw e
      }
      await updateModInfo()
      addToast({ message: t('mod.reinstallMelonLoaderSuccess'), type: 'success' })
    }, undefined, {
      immediate: false,
      onError: (e: any) => globalCapture(e, t('mod.installMelonLoaderFailed')),
    })

    const { isLoading: renamingMelonLoader, execute: renameMelonLoaderToWinHttp } = useAsyncState(async () => {
      await api.RenameMelonLoaderToWinHttp()
      await updateModInfo()
      exclusiveFullscreenProxyModal.value = null
      addToast({ message: t('mod.exclusiveFullscreenProxy.renameSuccess'), type: 'success' })
    }, undefined, {
      immediate: false,
      onError: (e: any) => globalCapture(e, t('mod.exclusiveFullscreenProxy.renameFailed')),
    })

    const confirmReinstallMelonLoaderFromModal = async () => {
      await reinstallMelonLoader()
      if (!reinstallMelonLoaderError.value) {
        exclusiveFullscreenProxyModal.value = null
      }
    }

    const melonLoaderMenuOptions = computed(() => [
      {
        label: t('mod.reinstall'),
        disabled: reinstallingMelonLoader.value,
        action: () => reinstallMelonLoader(),
      },
    ])


    // 串行化保存请求，避免慢保存（含曲库扫描）期间再次修改导致并发乱序覆盖
    let isSaving = false;
    let hasPendingSave = false;
    let activeSavePromise: Promise<void> | null = null;
    const saveImpl = async () => {
      if (isSaving) {
        hasPendingSave = true;
        await activeSavePromise;
        return;
      }
      isSaving = true;
      activeSavePromise = (async () => {
        try {
          do {
            hasPendingSave = false;
            if (!editorConfig.value) return;
            try {
              await api.SetAquaMaiConfig(toSaveDto(editorConfig.value))
              await updateMusicList()
              void refreshSystemStatus()
              addToast({ message: t('music.save.saveSuccess'), type: 'success' })
            } catch (e) {
              globalCapture(e, t('mod.saveConfigFailed'))
            }
          } while (hasPendingSave);
        } finally {
          isSaving = false;
          activeSavePromise = null;
        }
      })();
      await activeSavePromise;
    }
    const save = debounce(saveImpl, 2000);

    const isWindowSectionEnabled = computed(() =>
      Boolean(editorConfig.value?.sectionStates['GameSystem.Window']?.enabled),
    );

    const isExclusiveFullscreenValue = computed(() =>
      editorConfig.value?.entryStates['GameSystem.Window.ExclusiveFullscreen']?.value === true,
    );

    const isExclusiveFullscreenEnabled = computed(() =>
      isWindowSectionEnabled.value && isExclusiveFullscreenValue.value,
    );

    // 区分“代码载入/替换整份配置”与“用户手动开启独占全屏”，避免切目录或重置时误写注册表或误弹窗。
    let suppressExclusiveFullscreenPrompt = false;

    watch(() => config.value, (value) => {
      suppressExclusiveFullscreenPrompt = true;
      try {
        editorConfig.value = value ? toEditorConfig(value) : undefined;
      } finally {
        suppressExclusiveFullscreenPrompt = false;
      }
    }, { immediate: true });

    watch(isExclusiveFullscreenValue, (enabled, prev) => {
      if (suppressExclusiveFullscreenPrompt) return;
      if (!enabled || prev) return;
      if (!isWindowSectionEnabled.value) return;
      if (version.value?.platform !== 'Windows') return;

      if (!isFullscreenOptimizationsDisabled.value) {
        void setFullscreenOptimizationsDisabled(true, t('mod.fullscreenOptimizations.setFailed'));
      }
      maybePromptExclusiveFullscreenProxy();
    }, { flush: 'sync' });

    watch(isExclusiveFullscreenEnabled, (enabled, prev) => {
      if (suppressExclusiveFullscreenPrompt) return;
      if (!enabled || prev) return;
      if (isFullscreenOptimizationsDisabled.value) {
        maybePromptExclusiveFullscreenProxy();
      }
    }, { flush: 'sync' });

    watch(editorConfig, async () => {
      if (!editorConfig.value) return;
      if (configJustLoaded.value) {
        configJustLoaded.value = false;
        console.log('配置刚加载')
        return;
      }
      if (configReadErr.value) return;
      console.log('配置变动');
      save();
    }, { deep: true })

    const resetToDefault = async () => {
      await updateAquaMaiConfig(true);
      await nextTick();
      await saveImpl();
    }

    const loadConfigIgnoreSignature = async () => {
      await updateAquaMaiConfig(false, true);
    }

    const localMuModChannel = ref(muModChannel.value);
    watch(muModChannel, (v) => { localMuModChannel.value = v; });

    const { execute: deleteAquaMai } = useAsyncState(async () => {
      await api.DeleteAquaMai();
      await updateModInfo();
      await updateAquaMaiConfig();
    }, undefined, {
      immediate: false,
      onError: (e: any) => globalCapture(e, t('mod.conflict.deleteAquaMai')),
    });

    const { execute: deleteMuMod } = useAsyncState(async () => {
      await api.DeleteMuMod();
      await updateModInfo();
      await updateAquaMaiConfig();
    }, undefined, {
      immediate: false,
      onError: (e: any) => globalCapture(e, t('mod.conflict.deleteMuMod')),
    });

    watch(localMuModChannel, (v) => {
      if (v !== muModChannel.value) {
        updateMuModChannel(v);
      }
    });

    watch([editorConfig, isBothModsPresent], ([cfg, conflict]) => {
      if (!cfg || conflict) {
        showBackupRestore.value = false;
      }
    });

    return () => {

      let editorPart = <></>;
      if (configReadErrTitle.value.includes('ConfigCorruptedException')) {
        editorPart = <div class="flex flex-col gap-2 justify-center items-center min-h-100">
          <div class="text-8">{t('mod.configCorrupted')}</div>
          <div class="c-gray-5 text-lg">{t('mod.configCorruptedMessage')}</div>
          <div>
            <Button onClick={resetToDefault}>
              {t('mod.resetToDefault')}
            </Button>
          </div>
        </div>
      }
      else if (configReadErrTitle.value.includes('AquaMaiSignatureVerificationFailedException')) {
        editorPart = <div class="flex flex-col gap-2 justify-center items-center min-h-100">
          <div class="text-8">{t('mod.aquaMaiSignatureVerificationFailed')}</div>
          <div class="c-gray-5 text-lg">{t('mod.aquaMaiSignatureVerificationFailedMessage')}</div>
          <div>
            <Button onClick={loadConfigIgnoreSignature}>
              {t('mod.loadConfigIgnoreSignature')}
            </Button>
          </div>
        </div>
      }
      else if (configReadErr.value) {
        const errTitle = t(configReadErrTitle.value === 'mod.configVersionHigher' ? 'mod.configVersionHigher' : 'mod.needInstallOrUpdate');
        const errMsg = configReadErr.value.startsWith('mod.') ? t(configReadErr.value) : configReadErr.value;
        editorPart = <div class="flex flex-col gap-2 justify-center items-center min-h-100">
          <div class="text-8">{errTitle}</div>
          <div class="c-gray-5 text-lg">{errMsg}</div>
          <div class="c-gray-4 text-sm">{configReadErrTitle.value}</div>
        </div>
      }
      else {
        editorPart = editorConfig.value
          ? <AquaMaiConfigurator config={editorConfig.value} useNewSort={true} getSectionPanelOverride={getMcmSectionPanelOverride}/>
          : <></>
      }

      return <div class="flex flex-col gap-2 flex-1 min-h-0">
        {!!modInfo.value && <div class="flex flex-col gap-2 flex-1 min-h-0">
          <div class="flex gap-2 items-center flex-wrap">
            {modInfo.value.melonLoaderInstalled ? (
              modInfo.value.melonLoaderProxy === 'native' ? (
                <div class="max-[1060px]:hidden flex gap-2 items-center">
                  <span>MelonLoader:</span>
                  <span class={modInfo.value.isMelonLoaderRecommendedVersion ? 'c-green-6' : 'c-orange'}>
                    {modInfo.value.isMelonLoaderRecommendedVersion ? t('mod.installed') : t('mod.notRecommendedVersion')}
                  </span>
                </div>
              ) : modInfo.value.isMelonLoaderRecommendedVersion ? (
                  <div class="max-[1060px]:hidden">
                    <DropMenu options={melonLoaderMenuOptions.value}>
                      {{
                        trigger: (toggle: (val?: boolean) => void) => (
                          <div
                            class="flex gap-2 items-center cursor-pointer select-none"
                            onClick={() => !reinstallingMelonLoader.value && toggle()}
                          >
                            <span>MelonLoader:</span>
                            <span class="c-green-6">{t('mod.installed')}</span>
                            {reinstallingMelonLoader.value && <span class="i-mdi-loading animate-spin text-sm c-green-6" />}
                          </div>
                        ),
                      }}
                    </DropMenu>
                  </div>
              ) : (
                <>
                  <span class="max-[1060px]:hidden">MelonLoader:</span>
                  <span class="c-orange">{t('mod.notRecommendedVersion')}</span>
                  <Button ing={reinstallingMelonLoader.value} onClick={() => reinstallMelonLoader()}>{t('mod.reinstall')}</Button>
                </>
              )
            ) : (
              <>
                <span class="max-[1060px]:hidden">MelonLoader:</span>
                <span class="c-red-6">{t('mod.notInstalled')}</span>
                <Button ing={installingMelonLoader.value} onClick={() => installMelonLoader()}>{t('mod.install')}</Button>
              </>
            )}
            <div class={["w-8", "max-[1060px]:hidden"]}/>
            <span class="max-[1060px]:hidden">{isMuModMode.value ? 'MuMod:' : 'AquaMai:'}</span>
            {isMuModMode.value ? (
              <span class="c-green-6 max-[1060px]:hidden">{t('mod.mumodInstalled')}</span>
            ) : (
              modInfo.value.aquaMaiInstalled ?
                !shouldShowUpdate.value ? <span class="c-green-6 max-[1060px]:hidden">{t('mod.installed')}</span> : <span class="c-orange">{t('mod.updateAvailable')}</span> :
                <span class="c-red-6">{t('mod.notInstalled')}</span>
            )}
            <ModInstallDropdown/>
            <span class="max-[1060px]:hidden">{t('mod.installedVersion')}:</span>
            {isMuModMode.value ? (
              <span class="max-[450px]:hidden">v{modInfo.value.muModVersion ?? 'N/A'}</span>
            ) : (
              <span class="max-[450px]:hidden">{modInfo.value.aquaMaiVersion !== 'N/A' && 'v'}{modInfo.value.aquaMaiVersion}</span>
            )}
            <AquaMaiSignatureStatusDisplay/>
            <span class="max-[1060px]:hidden">{t('mod.availableVersion')}:</span>
            <span class={[shouldShowUpdate.value && "c-orange", "max-[1060px]:hidden"]}>{latestVersion.value.version}{isMuModMode.value && ` (${t('mod.loaded')})`}</span>
            <Button onClick={() => api.KillGameProcess()}>
              {t('mod.killGameProcess')}
            </Button>
            {isMuModMode.value && (
              <div class="flex gap-2 items-center">
                <span class="shrink-0">{t('mod.mumodChannel')}:</span>
                <Radio k={'slow'} v-model:value={localMuModChannel.value}>{t('mod.mumodChannelSlow')}</Radio>
                <Radio k={'fast'} v-model:value={localMuModChannel.value}>{t('mod.mumodChannelFast')}</Radio>
              </div>
            )}
            {editorConfig.value && !isBothModsPresent.value && (
              <span
                class={[theme.value.lc, 'fl cursor-pointer ml-auto mr-1 shrink-0 select-none inline-flex items-center gap-1 z-0']}
                onClick={() => { showBackupRestore.value = !showBackupRestore.value; }}
              >
                {showBackupRestore.value ? (
                  <>
                    <span class="i-mdi-arrow-left" />
                    <span>{t('common.back')}</span>
                  </>
                ) : t('mod.backup.title')}
              </span>
            )}
          </div>
          {isBothModsPresent.value && (
            <div class="flex flex-col gap-2 p-4 bg-orange-50 border border-orange-200 border-solid rounded-xl">
              <div class="font-semibold c-orange-7">{t('mod.conflict.title')}</div>
              <div class="c-orange-6">{t('mod.conflict.message')}</div>
              <div class="flex gap-2">
                <Button onClick={() => deleteAquaMai()}>{t('mod.conflict.deleteAquaMai')}</Button>
                <Button onClick={() => deleteMuMod()}>{t('mod.conflict.deleteMuMod')}</Button>
              </div>
            </div>
          )}
          {!isBothModsPresent.value && (
            <div class="flex-1 min-h-0 relative of-hidden">
              <Transition name={showBackupRestore.value ? 'mod-slide-forward' : 'mod-slide-backward'}>
                {showBackupRestore.value && editorConfig.value ? (
                  <div key="backup" class={styles.pane}>
                    <BackupRestoreView config={editorConfig.value} />
                  </div>
                ) : (
                  <div key="editor" class={styles.pane}>
                    {editorPart}
                  </div>
                )}
              </Transition>
            </div>
          )}
        </div>}
        <Modal
          width="min(90vw, 40em)"
          title={exclusiveFullscreenProxyModal.value === 'rename'
            ? t('mod.exclusiveFullscreenProxy.renameTitle')
            : t('mod.exclusiveFullscreenProxy.reinstallTitle')}
          show={exclusiveFullscreenProxyModal.value !== null}
          onUpdateShow={(val: boolean) => {
            if (!val && !renamingMelonLoader.value && !reinstallingMelonLoader.value) {
              exclusiveFullscreenProxyModal.value = null;
            }
          }}
        >{{
          default: () => exclusiveFullscreenProxyModal.value === 'rename'
            ? t('mod.exclusiveFullscreenProxy.renameMessage')
            : t('mod.exclusiveFullscreenProxy.reinstallMessage'),
          actions: () => <>
            <Button
              class="w-0 grow"
              disabled={renamingMelonLoader.value || reinstallingMelonLoader.value}
              onClick={() => { exclusiveFullscreenProxyModal.value = null; }}
            >
              {t('common.cancel')}
            </Button>
            {exclusiveFullscreenProxyModal.value === 'rename' ? (
              <Button
                class="w-0 grow"
                variant="primary"
                ing={renamingMelonLoader.value}
                onClick={() => renameMelonLoaderToWinHttp()}
              >
                {t('mod.exclusiveFullscreenProxy.renameConfirm')}
              </Button>
            ) : (
              <Button
                class="w-0 grow"
                variant="primary"
                ing={reinstallingMelonLoader.value}
                onClick={() => confirmReinstallMelonLoaderFromModal()}
              >
                {t('mod.exclusiveFullscreenProxy.reinstallConfirm')}
              </Button>
            )}
          </>,
        }}</Modal>
      </div>
    };
  }
})
