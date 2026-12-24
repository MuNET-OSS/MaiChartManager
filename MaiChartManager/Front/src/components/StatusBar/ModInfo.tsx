import { computed, defineComponent } from 'vue';
import { useI18n } from 'vue-i18n';
import { Popover } from '@munet/ui';
import { modInfo, sidebarActive } from '@/store/refs';
import styles from './style.module.sass';

export default defineComponent({
  setup() {
    const { t } = useI18n();

    const modWarnings = computed(() => {
      const info = modInfo.value;
      if (!info) return [];
      const list: string[] = [];
      if (info.isBothModsPresent) list.push(t('statusBar.warnBothMods'));
      if (!info.melonLoaderInstalled) list.push(t('statusBar.warnNoMelonLoader'));
      else if (!info.isMelonLoaderRecommendedVersion) list.push(t('statusBar.warnMelonVersion'));
      if (info.isHidConflictExist) list.push(t('statusBar.warnHidConflict'));
      if (!info.isAdxHidIoModAbsent) list.push(t('statusBar.warnAdxHidIoMod'));
      return list;
    });

    const modDisplayText = computed(() => {
      const info = modInfo.value;
      if (!info) return '';
      if (info.isBothModsPresent) return t('statusBar.modConflictShort');
      if (info.muModInstalled) {
        return info.muModVersion ? `MuMod ${info.muModVersion}` : 'MuMod';
      }
      if (info.aquaMaiInstalled) {
        return info.aquaMaiVersion && info.aquaMaiVersion !== 'N/A'
          ? `AquaMai ${info.aquaMaiVersion}`
          : 'AquaMai';
      }
      return t('statusBar.noMod');
    });

    const modCompactText = computed(() => {
      const info = modInfo.value;
      if (!info) return '';
      if (info.isBothModsPresent) return t('statusBar.modConflictShort');
      if (info.muModInstalled) {
        return info.muModVersion ? `MM ${info.muModVersion}` : 'MM';
      }
      if (info.aquaMaiInstalled) {
        return info.aquaMaiVersion && info.aquaMaiVersion !== 'N/A'
          ? `AM ${info.aquaMaiVersion}`
          : 'AM';
      }
      return t('statusBar.noMod');
    });

    const formatMuModChannel = (channel: string) => {
      if (channel === 'slow') return t('mod.mumodChannelSlow');
      if (channel === 'fast') return t('mod.mumodChannelFast');
      return channel;
    };

    return () => {
      if (!modInfo.value) return null;

      return (
        <Popover trigger="hover" offset={6}>
          {{
            trigger: () => (
              <div
                class="inline-flex items-center gap-1 px-1.5 h-5 rounded cursor-pointer hover:bg-black/5 transition-colors min-w-0"
                onClick={() => (sidebarActive.value = 'mods')}
              >
                <span class={styles.wideOnly}>
                  <span class={[styles.modLabel, !modInfo.value?.aquaMaiInstalled && !modInfo.value?.muModInstalled ? 'op-55' : '']}>
                    {modDisplayText.value}
                  </span>
                </span>
                <span class={styles.compactOnly}>
                  <span class={[styles.modLabel, !modInfo.value?.aquaMaiInstalled && !modInfo.value?.muModInstalled ? 'op-55' : '']}>
                    {modCompactText.value}
                  </span>
                </span>
                {modWarnings.value.length > 0 && (
                  <span class="i-mdi-alert-outline text-amber-500 text-xs shrink-0" />
                )}
              </div>
            ),
            default: () => (
              <div class="flex flex-col gap-2 min-w-60 p-1 text-xs">
                <div class="flex items-center gap-2">
                  <span class="op-60 shrink-0">Mod</span>
                  <span class="font-medium break-all">{modDisplayText.value}</span>
                </div>
                {modInfo.value?.muModInstalled && modInfo.value?.muModChannel && (
                  <div class="flex items-center gap-2">
                    <span class="op-60 shrink-0">{t('settings.updateChannel')}</span>
                    <span>{formatMuModChannel(modInfo.value.muModChannel)}</span>
                  </div>
                )}
                <div class="flex items-center gap-2">
                  <span class="op-60 shrink-0">MelonLoader</span>
                  <span>
                    {modInfo.value?.melonLoaderInstalled
                      ? (modInfo.value.melonLoaderVersion || t('statusBar.installed'))
                      : t('statusBar.notInstalled')}
                  </span>
                </div>
                {modWarnings.value.length > 0 && (
                  <div class="flex flex-col gap-1 text-amber-600 pt-1">
                    {modWarnings.value.map((msg) => (
                      <div key={msg} class="flex items-center gap-1">
                        <span class="i-mdi-alert-outline shrink-0" />
                        <span>{msg}</span>
                      </div>
                    ))}
                  </div>
                )}
              </div>
            ),
          }}
        </Popover>
      );
    };
  },
});
