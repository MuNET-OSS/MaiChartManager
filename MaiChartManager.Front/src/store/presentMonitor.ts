import { ref } from 'vue';
import { fetchEventSource } from '@microsoft/fetch-event-source';
import { addToast, showTransactionalDialog } from '@munet/ui';
import api, { getUrl } from '@/client/api';
import {
  PresentModeCategory,
  type DisplayContextDto,
  type PresentMonitorEventDto,
  type PresentMonitorSnapshotDto,
} from '@/client/apiGen';
import { handleSseOpen } from '@/utils/sseOpen';
import { openWindow } from '@/utils/openWindow';

export type TranslateFn = (key: string, params?: Record<string, unknown>) => string;

const WIN11_26H2_BUILD = 26300;

export const presentMonitorStatus = ref<PresentMonitorSnapshotDto | null>(null);
export const presentMonitorBusy = ref(false);

let streamController: AbortController | null = null;
let streamSubscribers = 0;

export const refreshPresentMonitorStatus = async () => {
  try {
    const res = await api.GetPresentMonitorStatus();
    presentMonitorStatus.value = res.data;
  } catch (err) {
    console.debug('Failed to fetch present monitor status', err);
  }
};

export const startPresentMonitorStream = () => {
  streamSubscribers++;
  if (streamController) return;

  const controller = new AbortController();
  streamController = controller;

  void fetchEventSource(getUrl('PresentMonitorEventsApi'), {
    signal: controller.signal,
    // 窗口失焦或在副屏观察 Sinmai 时仍保持 SSE 连接活跃
    openWhenHidden: true,
    onopen: handleSseOpen,
    onmessage(ev) {
      if (!ev.data) return;
      try {
        const snapshot = JSON.parse(ev.data) as PresentMonitorSnapshotDto;
        presentMonitorStatus.value = snapshot;
        if (snapshot.available === false) {
          controller.abort();
          if (streamController === controller) {
            streamController = null;
          }
        }
      } catch (err) {
        console.debug('Failed to parse present monitor SSE payload', err);
      }
    },
    onerror(err) {
      if (controller.signal.aborted) {
        throw err;
      }
      console.debug('Present monitor SSE error, retrying', err);
    },
    onclose() {
      if (controller.signal.aborted) {
        if (streamController === controller) {
          streamController = null;
        }
        return;
      }
      // 非主动关闭时抛出错误，交由 fetchEventSource 的 onerror 重试逻辑自动重连
      throw new Error('Present monitor SSE closed unexpectedly');
    },
  }).catch(() => {
    if (streamController === controller) {
      streamController = null;
    }
  });
};

export const stopPresentMonitorStream = () => {
  streamSubscribers = Math.max(0, streamSubscribers - 1);
  if (streamSubscribers > 0) return;

  streamController?.abort();
  streamController = null;
};

export const enablePresentMonitor = async (t?: TranslateFn) => {
  if (presentMonitorBusy.value || presentMonitorStatus.value?.running) return false;
  presentMonitorBusy.value = true;
  try {
    if (presentMonitorStatus.value == null) {
      await refreshPresentMonitorStatus();
    }
    const osBuild = presentMonitorStatus.value?.osBuild;
    if (osBuild != null && osBuild >= WIN11_26H2_BUILD) {
      const proceed = await showTransactionalDialog(
        t ? t('presentMonitor.win26h2Title') : 'Windows 11 26H2 兼容性提示',
        t
          ? t('presentMonitor.win26h2Content', { build: osBuild })
          : `当前系统为 Windows 11 26H2（Build ${osBuild}），PresentMon 在该版本下可能无法正常采集呈现方式数据。`,
        [
          { text: t ? t('presentMonitor.tryAnyway') : '仍要尝试', action: true },
          { text: t ? t('common.cancel') : '取消', action: false },
        ],
      );
      if (!proceed) return false;
    }

    const res = await api.StartPresentMonitor();
    const result = res.data;
    if (result.cancelled) {
      await refreshPresentMonitorStatus();
      return false;
    }
    if (result.error) {
      addToast({
        message: t ? t('presentMonitor.startFailed', { error: result.error }) : result.error,
        type: 'error',
      });
      await refreshPresentMonitorStatus();
      return false;
    }
    await refreshPresentMonitorStatus();
    return true;
  } catch (err) {
    const msg = err instanceof Error ? err.message : String(err);
    addToast({
      message: t ? t('presentMonitor.startFailed', { error: msg }) : msg,
      type: 'error',
    });
    return false;
  } finally {
    presentMonitorBusy.value = false;
  }
};

export const disablePresentMonitor = async () => {
  if (presentMonitorBusy.value) return;
  presentMonitorBusy.value = true;
  try {
    await api.StopPresentMonitor();
    await refreshPresentMonitorStatus();
  } catch (err) {
    console.debug('Failed to stop present monitor', err);
  } finally {
    presentMonitorBusy.value = false;
  }
};

export const clearPresentMonitorEvents = async () => {
  try {
    await api.ClearPresentMonitorEvents();
    await refreshPresentMonitorStatus();
  } catch (err) {
    console.debug('Failed to clear present monitor events', err);
  }
};

export const openPresentMonitorWindow = (title: string) => {
  openWindow({
    path: '/present-monitor',
    title,
    width: 920,
    height: 640,
    singletonKey: 'present-monitor',
  });
};

export const formatEventTime = (timestampMs?: number, withMs = false) => {
  if (!timestampMs) return '--:--:--';
  const d = new Date(timestampMs);
  const hh = String(d.getHours()).padStart(2, '0');
  const mm = String(d.getMinutes()).padStart(2, '0');
  const ss = String(d.getSeconds()).padStart(2, '0');
  if (!withMs) return `${hh}:${mm}:${ss}`;
  const ms = String(d.getMilliseconds()).padStart(3, '0');
  return `${hh}:${mm}:${ss}.${ms}`;
};

export const formatDuration = (seconds?: number) => {
  const total = Math.max(0, Math.round(seconds ?? 0));
  const m = Math.floor(total / 60);
  const s = total % 60;
  return `${String(m).padStart(2, '0')}:${String(s).padStart(2, '0')}`;
};

export const formatWindowMode = (mode: string | null | undefined, t: TranslateFn) => {
  switch (mode) {
    case 'fullscreen_borderless':
      return t('presentMonitor.windowModeFullscreen');
    case 'windowed':
      return t('presentMonitor.windowModeWindowed');
    case 'minimized':
      return t('presentMonitor.windowModeMinimized');
    default:
      return t('presentMonitor.windowModeUnknown');
  }
};

export const formatDisplayText = (display: DisplayContextDto | null | undefined, t: TranslateFn) => {
  if (!display) return t('presentMonitor.unknown');
  const orientation = display.isPortrait
    ? t('presentMonitor.orientationPortrait', { deg: display.orientationDegrees ?? 0 })
    : t('presentMonitor.orientationLandscape', { deg: display.orientationDegrees ?? 0 });
  return `${t('presentMonitor.displayLabel', { index: display.displayIndex ?? 1 })} · ${display.width}x${display.height} @ ${display.refreshRateHz}Hz · ${orientation}`;
};

export const formatPresentMonitorEvent = (ev: PresentMonitorEventDto, t: TranslateFn) => {
  const p = ev.params ?? {};
  switch (ev.code) {
    case 'monitor_started':
      return t('presentMonitor.evMonitorStarted');
    case 'monitor_stopped':
      return t('presentMonitor.evMonitorStopped');
    case 'monitor_error':
      return t('presentMonitor.evMonitorError', { message: p.message ?? '' });
    case 'process_started':
      return t('presentMonitor.evProcessStarted', { pid: p.pid ?? '' });
    case 'process_exited':
      return t('presentMonitor.evProcessExited', { pid: p.pid ?? '' });
    case 'window_foreground':
      return t('presentMonitor.evWindowForeground', {
        display: p.display || t('presentMonitor.unknown'),
        windowMode: formatWindowMode(p.windowMode, t),
      });
    case 'window_background':
      return p.foregroundProcess
        ? t('presentMonitor.evWindowBackgroundWithProc', { proc: p.foregroundProcess })
        : t('presentMonitor.evWindowBackground');
    case 'display_changed':
      return t('presentMonitor.evDisplayChanged', { display: p.display || t('presentMonitor.unknown') });
    case 'present_mode_changed': {
      const catLabel = p.category === PresentModeCategory.HardwareDirect
        ? t('presentMonitor.categoryDirect')
        : p.category === PresentModeCategory.DwmComposed
          ? t('presentMonitor.categoryComposed')
          : t('presentMonitor.unknown');
      return t('presentMonitor.evPresentModeChanged', { mode: p.mode ?? '', category: catLabel });
    }
    case 'present_mode_glitch':
      return t('presentMonitor.evPresentModeGlitch', {
        mode: p.mode ?? '',
        frames: p.frames ?? '0',
        durationMs: p.durationMs ?? '0',
      });
    default:
      return ev.code ?? '';
  }
};
