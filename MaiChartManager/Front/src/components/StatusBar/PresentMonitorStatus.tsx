import { defineComponent, onBeforeUnmount, ref, watch } from 'vue';
import { useI18n } from 'vue-i18n';
import { Button, Popover } from '@munet/ui';
import {
  disablePresentMonitor,
  enablePresentMonitor,
  formatDisplayText,
  formatEventTime,
  formatPresentMonitorEvent,
  openPresentMonitorWindow,
  presentMonitorBusy,
  presentMonitorStatus,
} from '@/store/presentMonitor';
import { getEventKindMeta, getStateMeta } from '@/utils/presentMonitorVisual';
import styles from './style.module.sass';

export default defineComponent({
  setup() {
    const { t } = useI18n();
    const popoverContentRef = ref<HTMLElement | null>(null);
    let resizeObserver: ResizeObserver | null = null;

    const cleanupObserver = () => {
      resizeObserver?.disconnect();
      resizeObserver = null;
    };

    const requestPopoverReposition = (el: HTMLElement | null) => {
      if (!el) return;
      // 复用 MuNET-UI Popover 在捕获阶段监听的 scroll 事件触发重定位，无需改动 submodule
      el.dispatchEvent(new Event('scroll'));
    };

    watch(popoverContentRef, (el) => {
      cleanupObserver();
      if (!el) return;

      resizeObserver = new ResizeObserver(() => {
        requestPopoverReposition(el);
      });
      resizeObserver.observe(el);
      requestPopoverReposition(el);
    });

    onBeforeUnmount(cleanupObserver);

    const handleOpenWindow = () => {
      openPresentMonitorWindow(t('presentMonitor.title'));
    };

    const handleEnable = () => {
      void enablePresentMonitor(t);
    };

    return () => {
      const status = presentMonitorStatus.value;
      if (!status?.available) return null;

      const running = !!status.running;
      const meta = getStateMeta(status, t);
      const recentEvents = (status.recentEvents ?? []).slice(0, 5);

      return (
        <Popover trigger="hover" offset={6}>
          {{
            trigger: () => running ? (
              <div
                class="inline-flex items-center gap-1.5 px-1.5 h-5 rounded cursor-pointer hover:bg-black/5 transition-colors shrink-0"
                onClick={handleOpenWindow}
              >
                <span class={['w-1.5 h-1.5 rounded-full shrink-0', meta.dotClass]} />
                <span class={meta.textClass}>{meta.label}</span>
              </div>
            ) : (
              <div
                class={[
                  'inline-flex items-center gap-1 px-1.5 h-5 rounded cursor-pointer hover:bg-black/5 transition-colors shrink-0',
                  presentMonitorBusy.value ? 'op-60 pointer-events-none' : '',
                ]}
                onClick={handleEnable}
              >
                <span class="i-mdi-speedometer text-13px op-70 shrink-0" />
                <span class={styles.wideOnly}>{t('presentMonitor.title')}</span>
              </div>
            ),
            default: () => running ? (
              <div ref={popoverContentRef} class="flex flex-col gap-2 min-w-80 max-w-96 p-1 text-xs">
                <div class="flex items-center justify-between gap-2">
                  <div class="flex items-center gap-2">
                    <span class={['w-2 h-2 rounded-full shrink-0', meta.dotClass]} />
                    <span class={['font-medium', meta.textClass]}>
                      {t('presentMonitor.title')} · {meta.label}
                    </span>
                  </div>
                  {status.currentFps != null && (
                    <span class="tabular-nums op-70">{status.currentFps.toFixed(1)} FPS</span>
                  )}
                </div>

                <div class="flex flex-col gap-1 op-85">
                  <div class="flex gap-1.5">
                    <span class="op-60 shrink-0">{t('presentMonitor.currentMode')}:</span>
                    <span class="font-mono break-all">{status.currentPresentMode || t('presentMonitor.none')}</span>
                  </div>
                  <div class="flex gap-1.5">
                    <span class="op-60 shrink-0">{t('presentMonitor.foregroundDirectRatio')}:</span>
                    <span class="tabular-nums">
                      {(status.foregroundTotalSeconds ?? 0) > 0
                        ? `${(status.foregroundDirectRatio ?? 0).toFixed(1)}%`
                        : t('presentMonitor.none')}
                    </span>
                  </div>
                  <div class="flex gap-1.5">
                    <span class="op-60 shrink-0">{t('presentMonitor.display')}:</span>
                    <span class="break-words">{formatDisplayText(status.window?.display, t)}</span>
                  </div>
                </div>

                {recentEvents.length > 0 && (
                  <div class="flex flex-col gap-1 pt-1 border-t border-t-solid border-t-black/10">
                    <div class="op-60">{t('presentMonitor.recentEvents')}</div>
                    {recentEvents.map((ev) => {
                      const kindMeta = getEventKindMeta(ev.kind, ev.level, t);
                      return (
                        <div key={ev.id} class="flex items-baseline gap-1.5 leading-snug">
                          <span class="font-mono text-11px op-55 shrink-0">{formatEventTime(ev.timestampMs)}</span>
                          <span class={['shrink-0 font-medium', kindMeta.textClass]}>{kindMeta.kindLabel}</span>
                          <span class={['break-words min-w-0', kindMeta.textClass]}>{formatPresentMonitorEvent(ev, t)}</span>
                        </div>
                      );
                    })}
                  </div>
                )}

                <div class="flex items-center gap-1.5 pt-1">
                  <Button variant="ghost" ing={presentMonitorBusy.value} onClick={() => void disablePresentMonitor()}>
                    {t('presentMonitor.stop')}
                  </Button>
                </div>
              </div>
            ) : (
              <div ref={popoverContentRef} class="flex flex-col gap-1.5 min-w-56 p-1 text-xs">
                <div class="font-medium">{t('presentMonitor.title')}</div>
                <div class="op-70">{t('presentMonitor.clickToEnableHint')}</div>
              </div>
            ),
          }}
        </Popover>
      );
    };
  },
});
