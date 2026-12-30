import { computed, defineComponent, onMounted, onUnmounted, ref } from 'vue';
import { useTitle } from '@vueuse/core';
import { useI18n } from 'vue-i18n';
import { Button } from '@munet/ui';
import { PresentModeCategory, PresentMonitorEventKind } from '@/client/apiGen';
import {
  clearPresentMonitorEvents,
  disablePresentMonitor,
  enablePresentMonitor,
  formatDisplayText,
  formatDuration,
  formatEventTime,
  formatPresentMonitorEvent,
  formatWindowMode,
  presentMonitorBusy,
  presentMonitorStatus,
  startPresentMonitorStream,
  stopPresentMonitorStream,
} from '@/store/presentMonitor';
import { getEventKindMeta, getStateMeta } from '@/utils/presentMonitorVisual';
import { ensureBackendUrl } from '@/utils/ensureBackendUrl';
import LatencySparkline from './LatencySparkline';

type EventFilter = 'all' | PresentMonitorEventKind;

export default defineComponent({
  setup() {
    const { t } = useI18n();
    useTitle(t('presentMonitor.title'));

    const filter = ref<EventFilter>('all');

    let disposed = false;
    let streamStarted = false;

    onMounted(async () => {
      await ensureBackendUrl();
      if (disposed) return;
      startPresentMonitorStream();
      streamStarted = true;
    });

    onUnmounted(() => {
      disposed = true;
      if (streamStarted) {
        stopPresentMonitorStream();
      }
    });

    const events = computed(() => presentMonitorStatus.value?.recentEvents ?? []);

    const filteredEvents = computed(() => {
      if (filter.value === 'all') return events.value;
      return events.value.filter((ev) => ev.kind === filter.value);
    });

    const filterOptions = computed(() => {
      const list = events.value;
      const countKind = (kind: PresentMonitorEventKind) => list.filter((e) => e.kind === kind).length;
      return [
        { key: 'all' as EventFilter, label: t('presentMonitor.filterAll'), count: list.length },
        { key: PresentMonitorEventKind.PresentMode, label: t('presentMonitor.kindPresentMode'), count: countKind(PresentMonitorEventKind.PresentMode) },
        { key: PresentMonitorEventKind.Window, label: t('presentMonitor.kindWindow'), count: countKind(PresentMonitorEventKind.Window) },
        { key: PresentMonitorEventKind.Display, label: t('presentMonitor.kindDisplay'), count: countKind(PresentMonitorEventKind.Display) },
        { key: PresentMonitorEventKind.Process, label: t('presentMonitor.kindProcess'), count: countKind(PresentMonitorEventKind.Process) },
        { key: PresentMonitorEventKind.Monitor, label: t('presentMonitor.kindMonitor'), count: countKind(PresentMonitorEventKind.Monitor) },
      ];
    });

    return () => {
      const status = presentMonitorStatus.value;
      const running = !!status?.running;
      const meta = getStateMeta(status, t);
      const stats = status?.foregroundModeStats ?? [];
      const modeStatsText = stats.length > 0
        ? stats
            .map((s) => (
              s.avgDisplayLatencyMs != null
                ? `${s.mode} ${s.percentage?.toFixed(0)}% (${s.avgDisplayLatencyMs.toFixed(1)} ms)`
                : `${s.mode} ${s.percentage?.toFixed(0)}%`
            ))
            .join(' / ')
        : '';

      const framePrimaryParts: string[] = [];
      if (status?.currentFps != null) framePrimaryParts.push(`${status.currentFps.toFixed(1)} FPS`);
      if (status?.avgDisplayLatencyMs != null) framePrimaryParts.push(`${status.avgDisplayLatencyMs.toFixed(1)} ms`);

      const frameSubParts: string[] = [];
      if (status?.p95DisplayLatencyMs != null) frameSubParts.push(`P95 ${status.p95DisplayLatencyMs.toFixed(1)} ms`);
      if (status?.avgFrameTimeMs != null) frameSubParts.push(`${status.avgFrameTimeMs.toFixed(2)} ms`);
      if (status?.presentRuntime) frameSubParts.push(status.presentRuntime);
      if (status?.allowsTearing != null) frameSubParts.push(t(status.allowsTearing ? 'presentMonitor.tearingOn' : 'presentMonitor.tearingOff'));

      return (
        <div class="flex flex-col h-100dvh of-hidden text-gray-800">
          {/* 顶部栏 */}
          <div class="flex items-center gap-3 px-4 py-3 border-b border-b-solid border-b-[oklch(0.9_0.02_var(--hue))] shrink-0">
            <div class={['inline-flex items-center gap-2 text-lg font-600 shrink-0', meta.textClass]}>
              <span class={['w-2.5 h-2.5 rounded-full shrink-0', meta.dotClass]} />
              <span>{meta.label}</span>
            </div>
            <div class="grow-1" />
            {running ? (
              <Button ing={presentMonitorBusy.value} onClick={() => void disablePresentMonitor()}>
                {t('presentMonitor.stop')}
              </Button>
            ) : (
              <Button
                variant="primary"
                ing={presentMonitorBusy.value}
                onClick={() => void enablePresentMonitor(t)}
                disabled={status?.available === false}
              >
                {t('presentMonitor.enable')}
              </Button>
            )}
            <Button
              variant="ghost"
              onClick={() => void clearPresentMonitorEvents()}
              disabled={
                events.value.length === 0
                && (status?.foregroundTotalSeconds ?? 0) === 0
                && (status?.latencyHistory?.length ?? 0) === 0
              }
            >
              {t('presentMonitor.clearEvents')}
            </Button>
          </div>

          {status?.lastError && (
            <div class="px-4 py-2 text-xs text-amber-700 bg-amber-50 border-b border-b-solid border-b-amber-200 shrink-0 break-all">
              {status.lastError}
            </div>
          )}

          {/* 4 格概览条 */}
          <div class="grid grid-cols-2 lg:grid-cols-4 gap-3 px-4 py-3 border-b border-b-solid border-b-[oklch(0.9_0.02_var(--hue))] bg-[oklch(0.97_0.01_var(--hue))] shrink-0">
            <div class="flex flex-col gap-1 min-w-0">
              <div class="text-xs op-55">{t('presentMonitor.processLabel')}</div>
              <div class="text-sm font-600 truncate">
                {status?.sinmaiRunning
                  ? `Sinmai.exe (PID ${status.sinmaiPid ?? '?'})`
                  : t('presentMonitor.sinmaiNotRunning')}
              </div>
              <div class="text-xs op-65 truncate">
                {status?.sinmaiRunning
                  ? `${status.sinmaiForeground ? t('presentMonitor.inForeground') : t('presentMonitor.inBackground')} · ${formatWindowMode(status?.window?.windowMode, t)}`
                  : t('presentMonitor.none')}
              </div>
            </div>

            <div class="flex flex-col gap-1 min-w-0">
              <div class="text-xs op-55">{t('presentMonitor.currentMode')}</div>
              <div
                class={[
                  'text-sm font-mono font-600 truncate',
                  status?.currentCategory === PresentModeCategory.HardwareDirect
                    ? 'text-emerald-600'
                    : status?.currentCategory === PresentModeCategory.DwmComposed
                      ? 'text-amber-600'
                      : 'text-gray-700',
                ]}
                title={status?.currentPresentMode ?? undefined}
              >
                {status?.currentPresentMode || t('presentMonitor.none')}
              </div>
              <div class="text-xs op-65 truncate" title={formatDisplayText(status?.window?.display, t)}>
                {formatDisplayText(status?.window?.display, t)} · {formatWindowMode(status?.window?.windowMode, t)}
              </div>
            </div>

            <div class="flex flex-col gap-1 min-w-0">
              <div class="text-xs op-55">{t('presentMonitor.foregroundDirectRatio')}</div>
              <div class="text-sm font-600 tabular-nums">
                {(status?.foregroundTotalSeconds ?? 0) > 0
                  ? `${(status?.foregroundDirectRatio ?? 0).toFixed(1)}%`
                  : t('presentMonitor.none')}
                <span class="text-xs font-normal op-60 ml-1.5">
                  ({formatDuration(status?.foregroundTotalSeconds)})
                </span>
              </div>
              <div class="text-xs op-65 truncate" title={modeStatsText || undefined}>
                {modeStatsText || t('presentMonitor.noForegroundData')}
              </div>
            </div>

            <div class="flex flex-col gap-1 min-w-0">
              <div class="text-xs op-55">{t('presentMonitor.frameRate')}</div>
              <div class="text-sm font-600 tabular-nums">
                {framePrimaryParts.length > 0 ? framePrimaryParts.join(' · ') : t('presentMonitor.none')}
              </div>
              <div class="text-xs op-65 tabular-nums truncate" title={frameSubParts.length > 0 ? frameSubParts.join(' · ') : undefined}>
                {frameSubParts.length > 0 ? frameSubParts.join(' · ') : t('presentMonitor.none')}
              </div>
            </div>
          </div>

          <LatencySparkline history={status?.latencyHistory ?? []} running={running} />

          {/* 筛选条 */}
          <div class="flex items-center gap-1.5 px-4 py-2 border-b border-b-solid border-b-[oklch(0.9_0.02_var(--hue))] shrink-0 overflow-x-auto">
            {filterOptions.value.map((opt) => (
              <button
                key={opt.key}
                type="button"
                class={[
                  'px-2.5 py-1 rounded text-xs cursor-pointer transition-colors border border-solid shrink-0',
                  filter.value === opt.key
                    ? 'bg-[var(--link-color)]/10 border-[var(--link-color)]/40 text-[var(--link-color)] font-500'
                    : 'bg-transparent border-gray-200 text-gray-600 hover:bg-gray-100',
                ]}
                onClick={() => { filter.value = opt.key; }}
              >
                {opt.label}
                <span class="ml-1 op-60 tabular-nums">{opt.count}</span>
              </button>
            ))}
          </div>

          {/* 时间线事件日志 */}
          <div class="grow-1 of-y-auto px-4 py-2 text-xs">
            {filteredEvents.value.length === 0 ? (
              <div class="h-full flex items-center justify-center op-50">
                {running ? t('presentMonitor.emptyRunning') : t('presentMonitor.emptyStopped')}
              </div>
            ) : (
              <div class="flex flex-col divide-y divide-gray-100">
                {filteredEvents.value.map((ev) => {
                  const kindMeta = getEventKindMeta(ev.kind, ev.level, t);
                  return (
                    <div key={ev.id} class="flex items-baseline gap-3 py-1.5 leading-relaxed">
                      <span class="font-mono text-11px op-55 shrink-0 tabular-nums">
                        {formatEventTime(ev.timestampMs, true)}
                      </span>
                      <span class={['w-10 shrink-0 font-600', kindMeta.textClass]}>
                        {kindMeta.kindLabel}
                      </span>
                      <span class={['break-all min-w-0', kindMeta.textClass]}>
                        {formatPresentMonitorEvent(ev, t)}
                      </span>
                    </div>
                  );
                })}
              </div>
            )}
          </div>
        </div>
      );
    };
  },
});
