import { computed, defineComponent, onMounted, ref, watch } from 'vue';
import { useIntervalFn, useWindowFocus } from '@vueuse/core';
import { useI18n } from 'vue-i18n';
import { addToast, Button, Popover, showTransactionalDialog } from '@munet/ui';
import api from '@/client/api';
import type { HardwareSlotStatusDto, PlayerHardwareStatusDto } from '@/client/apiGen';
import { modInfo, sidebarActive, version } from '@/store/refs';
import { refreshSystemStatus, systemStatus, systemStatusLoading } from '@/store/systemStatus';
import { ensureBackendUrl } from '@/utils/ensureBackendUrl';
import { openTouchTest } from '@/utils/openTouchTest';
import styles from './style.module.sass';

type SlotKind = 'button' | 'touch' | 'led';

const POLL_INTERVAL_MS = 4000;

export default defineComponent({
  setup() {
    const { t } = useI18n();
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
        const ver = info.muModVersion || info.muModCacheVersion;
        return ver ? `MuMod ${ver}` : 'MuMod';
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
        const ver = info.muModVersion || info.muModCacheVersion;
        return ver ? `MM ${ver}` : 'MM';
      }
      if (info.aquaMaiInstalled) {
        return info.aquaMaiVersion && info.aquaMaiVersion !== 'N/A'
          ? `AM ${info.aquaMaiVersion}`
          : 'AM';
      }
      return t('statusBar.noMod');
    });

    const handleKillSinmai = async () => {
      const confirmed = await showTransactionalDialog(
        t('statusBar.killConfirmTitle'),
        t('statusBar.killConfirmContent'),
        [
          { text: t('statusBar.killProcess'), action: true },
          { text: t('common.cancel'), action: false },
        ],
      );
      if (!confirmed) return;
      try {
        await api.KillGameProcess();
        addToast({ message: t('statusBar.killSuccess'), type: 'success' });
        await refreshSystemStatus();
      } catch {
        addToast({ message: t('statusBar.killFailed'), type: 'error' });
      }
    };

    const getDotClass = (connected?: boolean, warning?: boolean) => {
      if (warning) return 'bg-amber-500';
      if (connected) return 'bg-emerald-500';
      return 'bg-gray-400/70';
    };

    const getSlotName = (kind: SlotKind) => {
      switch (kind) {
        case 'button': return t('statusBar.slotButton');
        case 'touch': return t('statusBar.slotTouch');
        case 'led': return t('statusBar.slotLed');
      }
    };

    const getSlotShortChar = (kind: SlotKind) => {
      switch (kind) {
        case 'button': return t('statusBar.slotButtonShort');
        case 'touch': return t('statusBar.slotTouchShort');
        case 'led': return t('statusBar.slotLedShort');
      }
    };

    const getMergedShortLabel = (source?: string | null) => {
      if (source === 'npro') return 'NPro';
      if (source === 'maimoller') return 'MML';
      return source || '';
    };

    const getSlotLabel = (slot: HardwareSlotStatusDto | undefined, kind: SlotKind) => {
      if (!slot) return getSlotName(kind);
      switch (slot.source) {
        case 'npro': return 'NPro';
        case 'maimoller': return 'MML';
        case 'adx': return 'ADX';
        case 'io4': return 'IO4';
        case 'pdx': return 'PDX';
        case 'serial': return slot.portOrId || getSlotName(kind);
        default: return getSlotName(kind);
      }
    };

    const getSlotDetailText = (slot: HardwareSlotStatusDto | undefined) => {
      if (!slot) return t('statusBar.disconnected');
      if (slot.warningCode === 'pdx_driver_not_winusb') {
        const prefix = slot.portOrId ? `${slot.portOrId} · ` : '';
        return `${prefix}${t('statusBar.warnPdxDriverShort')}`;
      }
      if (!slot.connected) {
        if (slot.source === 'serial' && slot.portOrId) {
          return `${slot.portOrId} (${t('statusBar.notDetected')})`;
        }
        if (slot.source === 'pdx') {
          return slot.portOrId
            ? `PDX ${slot.portOrId} (${t('statusBar.notDetected')})`
            : `PDX (${t('statusBar.notDetected')})`;
        }
        if (slot.source === 'maimoller') {
          return `Maimoller (${t('statusBar.notDetected')})`;
        }
        return t('statusBar.disconnected');
      }

      const name = slot.source === 'serial' && slot.portOrId
        ? (slot.deviceName && slot.deviceName !== slot.portOrId ? `${slot.portOrId} (${slot.deviceName})` : slot.portOrId)
        : (slot.deviceName || getSlotLabel(slot, 'button'));
      return slot.vidPid ? `${name} (${slot.vidPid})` : name;
    };

    const getWarningText = (code: string) => {
      switch (code) {
        case 'pdx_driver_not_winusb':
          return t('statusBar.warnPdxDriver');
        default:
          return code;
      }
    };

    const handleOpenTouchTest = () => {
      openTouchTest(t('tools.touchTest.label'));
    };

    const renderSlotIndicator = (slot: HardwareSlotStatusDto | undefined, kind: SlotKind, compact: boolean) => (
      <span class="inline-flex items-center gap-1">
        <span class={['w-1.5 h-1.5 rounded-full shrink-0', getDotClass(slot?.connected, slot?.warning)]} />
        <span class={slot?.warning ? 'text-amber-600' : slot?.connected ? '' : 'op-55'}>
          {compact ? getSlotShortChar(kind) : getSlotLabel(slot, kind)}
        </span>
      </span>
    );

    const renderPlayerStatus = (label: string, player: PlayerHardwareStatusDto | null | undefined) => {
      const hasWarning = !!player?.warningCodes?.length;
      const connected = !!player?.connected;
      const merged = !!player?.merged;

      const slots: { kind: SlotKind; slot: HardwareSlotStatusDto | undefined }[] = [
        { kind: 'button', slot: player?.button },
        { kind: 'touch', slot: player?.touch },
        { kind: 'led', slot: player?.led },
      ];

      return (
        <Popover trigger="hover" offset={6}>
          {{
            trigger: () => (
              <div
                class="inline-flex items-center gap-1.5 px-1.5 h-5 rounded cursor-pointer hover:bg-black/5 transition-colors"
                onClick={handleOpenTouchTest}
              >
                <span class="font-medium op-70">{label}</span>
                {merged ? (
                  <span class="inline-flex items-center gap-1">
                    <span class={['w-1.5 h-1.5 rounded-full shrink-0', getDotClass(true, hasWarning)]} />
                    <span>{getMergedShortLabel(player?.mergedSource)}</span>
                  </span>
                ) : !connected && !hasWarning ? (
                  <>
                    <span class={[styles.wideOnly, 'items-center gap-1 op-55']}>
                      <span class={['w-1.5 h-1.5 rounded-full shrink-0', getDotClass(false, false)]} />
                      <span>{t('statusBar.disconnected')}</span>
                    </span>
                    <span class={[styles.compactOnly, 'items-center gap-1 op-55']}>
                      <span class={['w-1.5 h-1.5 rounded-full shrink-0', getDotClass(false, false)]} />
                    </span>
                  </>
                ) : (
                  <>
                    <span class={[styles.wideOnly, 'items-center gap-1.5']}>
                      {slots.map(({ kind, slot }, idx) => (
                        <span key={kind} class="inline-flex items-center gap-1.5">
                          {idx > 0 && <span class="op-30">·</span>}
                          {renderSlotIndicator(slot, kind, false)}
                        </span>
                      ))}
                    </span>
                    <span class={[styles.compactOnly, 'items-center gap-1.5']}>
                      {slots.map(({ kind, slot }) => (
                        <span key={kind} class="inline-flex items-center">
                          {renderSlotIndicator(slot, kind, true)}
                        </span>
                      ))}
                    </span>
                  </>
                )}
              </div>
            ),
            default: () => (
              <div class="flex flex-col gap-2 min-w-68 p-1">
                <div class="font-semibold text-sm">{t('statusBar.playerHardware', { player: label })}</div>
                <div class="flex flex-col gap-1.5 text-xs">
                  {slots.map(({ kind, slot }) => (
                    <div key={kind} class="flex items-start gap-2">
                      <span class={['w-2 h-2 rounded-full shrink-0 mt-1', getDotClass(slot?.connected, slot?.warning)]} />
                      <span class="op-60 shrink-0 w-9">{getSlotName(kind)}</span>
                      <span class={['break-all', slot?.warning ? 'text-amber-600' : '']}>{getSlotDetailText(slot)}</span>
                    </div>
                  ))}
                </div>
                {player?.warningCodes && player.warningCodes.length > 0 && (
                  <div class="flex flex-col gap-1 text-xs text-amber-600 pt-1 border-t border-t-solid border-t-black/8">
                    {player.warningCodes.map((code) => (
                      <div key={code} class="flex items-center gap-1">
                        <span class="i-mdi-alert-outline shrink-0" />
                        <span>{getWarningText(code)}</span>
                      </div>
                    ))}
                  </div>
                )}
                <div class="text-11px op-50">{t('statusBar.clickToOpenTouchTestHint')}</div>
                <div class="flex items-center gap-1.5 pt-1 border-t border-t-solid border-t-black/8">
                  <Button variant="secondary" onClick={handleOpenTouchTest}>
                    {t('tools.touchTest.label')}
                  </Button>
                  <Button variant="secondary" onClick={() => (sidebarActive.value = 'mods')}>
                    {t('statusBar.openModSettings')}
                  </Button>
                  <Button
                    variant="secondary"
                    ing={systemStatusLoading.value}
                    onClick={() => void refreshSystemStatus()}
                  >
                    {t('common.refresh')}
                  </Button>
                </div>
              </div>
            ),
          }}
        </Popover>
      );
    };

    const divider = () => <div class="w-px h-3 bg-black/12 shrink-0" />;

    return () => {
      const status = systemStatus.value;
      const sinmaiRunning = !!status?.sinmaiRunning;

      return (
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
            {/* 游戏版本 */}
            <Popover trigger="hover" offset={6}>
              {{
                trigger: () => (
                  <div
                    class="inline-flex items-center gap-1 px-1.5 h-5 rounded cursor-pointer hover:bg-black/5 transition-colors shrink-0"
                    onClick={() => (sidebarActive.value = 'settings')}
                  >
                    <span class="font-medium">
                      {version.value?.gameVersion ? `1.${version.value.gameVersion}` : '—'}
                    </span>
                  </div>
                ),
                default: () => (
                  <div class="flex flex-col gap-2 min-w-60 max-w-90 p-1 text-xs">
                    <div class="flex items-center gap-2">
                      <span class="op-60 shrink-0">{t('about.gameVersion')}</span>
                      <span class="font-medium">
                        {version.value?.gameVersion ? `1.${version.value.gameVersion}` : '—'}
                      </span>
                    </div>
                    <div class="flex items-start gap-2">
                      <span class="op-60 shrink-0">{t('settings.gameDirectory')}</span>
                      <span class="break-all">{status?.gamePath || '—'}</span>
                    </div>
                    <div class="flex items-center gap-1.5 pt-1 border-t border-t-solid border-t-black/8">
                      <Button variant="secondary" onClick={() => (sidebarActive.value = 'settings')}>
                        {t('statusBar.switchGameDir')}
                      </Button>
                    </div>
                  </div>
                ),
              }}
            </Popover>

            {divider()}

            {/* Sinmai 进程状态 */}
            <Popover trigger="hover" offset={6}>
              {{
                trigger: () => (
                  <div class="inline-flex items-center gap-1.5 px-1.5 h-5 rounded cursor-pointer hover:bg-black/5 transition-colors shrink-0">
                    <span class={[
                      'w-1.5 h-1.5 rounded-full shrink-0',
                      sinmaiRunning
                        ? (status?.sinmaiPathMatchesCurrent === false ? 'bg-amber-500' : 'bg-emerald-500')
                        : 'bg-gray-400/70',
                    ]} />
                    <span>Sinmai</span>
                    <span class={[styles.wideOnly, sinmaiRunning ? '' : 'op-55']}>
                      {sinmaiRunning ? t('statusBar.running') : t('statusBar.stopped')}
                    </span>
                  </div>
                ),
                default: () => (
                  <div class="flex flex-col gap-2 min-w-60 p-1 text-xs">
                    <div class="flex items-center gap-2">
                      <span class={['w-2 h-2 rounded-full shrink-0', sinmaiRunning ? 'bg-emerald-500' : 'bg-gray-400/70']} />
                      <span class="font-medium">
                        Sinmai.exe {sinmaiRunning ? t('statusBar.running') : t('statusBar.stopped')}
                      </span>
                      {sinmaiRunning && status?.sinmaiPid != null && (
                        <span class="op-60">(PID {status.sinmaiPid})</span>
                      )}
                    </div>
                    {sinmaiRunning && status?.sinmaiPathMatchesCurrent === false && (
                      <div class="flex items-center gap-1 text-amber-600">
                        <span class="i-mdi-alert-outline shrink-0" />
                        <span>{t('statusBar.warnSinmaiDirMismatch')}</span>
                      </div>
                    )}
                    {sinmaiRunning && (
                      <div class="flex items-center gap-1.5 pt-1 border-t border-t-solid border-t-black/8">
                        <Button variant="secondary" onClick={handleKillSinmai}>
                          {t('statusBar.killProcess')}
                        </Button>
                      </div>
                    )}
                  </div>
                ),
              }}
            </Popover>

            {modInfo.value && (
              <>
                {divider()}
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
                            <span>{modInfo.value.muModChannel}</span>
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
                          <div class="flex flex-col gap-1 text-amber-600 pt-1 border-t border-t-solid border-t-black/8">
                            {modWarnings.value.map((msg) => (
                              <div key={msg} class="flex items-center gap-1">
                                <span class="i-mdi-alert-outline shrink-0" />
                                <span>{msg}</span>
                              </div>
                            ))}
                          </div>
                        )}
                        <div class="flex items-center gap-1.5 pt-1 border-t border-t-solid border-t-black/8">
                          <Button variant="secondary" onClick={() => (sidebarActive.value = 'mods')}>
                            {t('statusBar.openModManager')}
                          </Button>
                        </div>
                      </div>
                    ),
                  }}
                </Popover>
              </>
            )}
          </div>

          {/* 右侧：1P / 2P 硬件状态（仅 Windows 可用） */}
          {status?.hardwareAvailable && (
            <div class="flex items-center gap-1 shrink-0">
              {renderPlayerStatus('1P', status.player1)}
              {divider()}
              {renderPlayerStatus('2P', status.player2)}
            </div>
          )}
        </div>
      );
    };
  },
});
