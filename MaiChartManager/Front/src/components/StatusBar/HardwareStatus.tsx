import { defineComponent } from 'vue';
import { useI18n } from 'vue-i18n';
import { Button, Popover } from '@munet/ui';
import type { HardwareSlotStatusDto, PlayerHardwareStatusDto } from '@/client/apiGen';
import { sidebarActive } from '@/store/refs';
import { refreshSystemStatus, systemStatus, systemStatusLoading } from '@/store/systemStatus';
import { openTouchTest } from '@/utils/openTouchTest';
import styles from './style.module.sass';

type SlotKind = 'button' | 'touch' | 'led';

export default defineComponent({
  setup() {
    const { t } = useI18n();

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
      if (source === 'npro') return 'NPRO';
      if (source === 'maimoller') return 'MML';
      return source || '';
    };

    const getSlotLabel = (slot: HardwareSlotStatusDto | undefined, kind: SlotKind) => {
      if (!slot) return getSlotName(kind);
      switch (slot.source) {
        case 'npro': return 'NPRO';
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
                  <div class="flex flex-col gap-1 text-xs text-amber-600 pt-1">
                    {player.warningCodes.map((code) => (
                      <div key={code} class="flex items-center gap-1">
                        <span class="i-mdi-alert-outline shrink-0" />
                        <span>{getWarningText(code)}</span>
                      </div>
                    ))}
                  </div>
                )}
                <div class="text-11px op-50">{t('statusBar.clickToOpenTouchTestHint')}</div>
                <div class="flex items-center gap-1.5 pt-1">
                  <Button variant="ghost" onClick={handleOpenTouchTest}>
                    {t('tools.touchTest.label')}
                  </Button>
                  <Button variant="ghost" onClick={() => (sidebarActive.value = 'mods')}>
                    {t('statusBar.openModSettings')}
                  </Button>
                  <Button
                    variant="ghost"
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

    return () => {
      const status = systemStatus.value;
      if (!status?.hardwareAvailable) return null;

      return (
        <div class="flex items-center gap-1 shrink-0">
          {renderPlayerStatus('1P', status.player1)}
          {status.player2 && (
            <>
              <div class="w-px h-3 bg-black/12 shrink-0" />
              {renderPlayerStatus('2P', status.player2)}
            </>
          )}
        </div>
      );
    };
  },
});
