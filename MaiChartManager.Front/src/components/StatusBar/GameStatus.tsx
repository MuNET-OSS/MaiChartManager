import { defineComponent } from 'vue';
import { useI18n } from 'vue-i18n';
import { addToast, Button, Popover, showTransactionalDialog } from '@munet/ui';
import api from '@/client/api';
import { enablePresentMonitor, presentMonitorBusy, presentMonitorStatus } from '@/store/presentMonitor';
import { refreshSystemStatus, systemStatus } from '@/store/systemStatus';
import styles from './style.module.sass';

export default defineComponent({
  setup() {
    const { t } = useI18n();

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
        await refreshSystemStatus();
        if (systemStatus.value?.sinmaiRunning) {
          addToast({ message: t('statusBar.killFailed'), type: 'error' });
          return;
        }
        addToast({ message: t('statusBar.killSuccess'), type: 'success' });
      } catch {
        await refreshSystemStatus();
        addToast({ message: t('statusBar.killFailed'), type: 'error' });
      }
    };

    return () => {
      const status = systemStatus.value;
      const sinmaiRunning = !!status?.sinmaiRunning;
      const showEnableMonitor = !!presentMonitorStatus.value?.available && !presentMonitorStatus.value?.running;
      const dotColor = sinmaiRunning
        ? (status?.sinmaiPathMatchesCurrent === false ? 'bg-amber-500' : 'bg-emerald-500')
        : 'bg-gray-400/70';

      return (
        <Popover trigger="hover" offset={6}>
          {{
            trigger: () => (
              <div class="inline-flex items-center gap-1.5 px-1.5 h-5 rounded cursor-pointer hover:bg-black/5 transition-colors shrink-0">
                <span class={['w-1.5 h-1.5 rounded-full shrink-0', dotColor]} />
                <span>Sinmai</span>
                <span class={[styles.wideOnly, sinmaiRunning ? '' : 'op-55']}>
                  {sinmaiRunning ? t('statusBar.running') : t('statusBar.stopped')}
                </span>
              </div>
            ),
            default: () => (
              <div class="flex flex-col gap-2 min-w-60 p-1 text-xs">
                <div class="flex items-center gap-2">
                  <span class={['w-2 h-2 rounded-full shrink-0', dotColor]} />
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
                {(sinmaiRunning || showEnableMonitor) && (
                  <div class="flex items-center gap-1.5 pt-1">
                    {sinmaiRunning && (
                      <Button variant="ghost" onClick={handleKillSinmai}>
                        {t('statusBar.killProcess')}
                      </Button>
                    )}
                    {showEnableMonitor && (
                      <Button
                        variant="ghost"
                        ing={presentMonitorBusy.value}
                        onClick={() => void enablePresentMonitor(t)}
                      >
                        {t('presentMonitor.showMonitor')}
                      </Button>
                    )}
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
