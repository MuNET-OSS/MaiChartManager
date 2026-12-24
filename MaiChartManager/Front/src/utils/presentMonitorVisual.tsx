import {
  PresentMonitorEventKind,
  PresentMonitorEventLevel,
  PresentMonitorState,
  type PresentMonitorSnapshotDto,
} from '@/client/apiGen';
import type { TranslateFn } from '@/store/presentMonitor';

export const getStateMeta = (status: PresentMonitorSnapshotDto | null, t: TranslateFn) => {
  if (!status?.running) {
    return {
      dotClass: 'bg-gray-400/70',
      textClass: 'text-gray-600',
      label: status?.starting ? t('presentMonitor.stateStarting') : t('presentMonitor.stateStopped'),
    };
  }
  switch (status.state) {
    case PresentMonitorState.HardwareDirect:
      return {
        dotClass: 'bg-emerald-500',
        textClass: 'text-emerald-600',
        label: t('presentMonitor.stateHardwareDirect'),
      };
    case PresentMonitorState.DwmComposed:
      return {
        dotClass: 'bg-amber-500',
        textClass: 'text-amber-600',
        label: t('presentMonitor.stateDwmComposed'),
      };
    case PresentMonitorState.Background:
      return {
        dotClass: 'bg-gray-400/70',
        textClass: 'text-gray-600',
        label: t('presentMonitor.stateBackground'),
      };
    default:
      return {
        dotClass: 'bg-gray-400/70',
        textClass: 'text-gray-600',
        label: t('presentMonitor.stateWaiting'),
      };
  }
};

export const getEventKindMeta = (
  kind: PresentMonitorEventKind | undefined,
  level: PresentMonitorEventLevel | undefined,
  t: TranslateFn,
) => {
  const kindLabel = (() => {
    switch (kind) {
      case PresentMonitorEventKind.PresentMode:
        return t('presentMonitor.kindPresentMode');
      case PresentMonitorEventKind.Window:
        return t('presentMonitor.kindWindow');
      case PresentMonitorEventKind.Display:
        return t('presentMonitor.kindDisplay');
      case PresentMonitorEventKind.Process:
        return t('presentMonitor.kindProcess');
      default:
        return t('presentMonitor.kindMonitor');
    }
  })();

  const textClass = (() => {
    switch (level) {
      case PresentMonitorEventLevel.Success:
        return 'text-emerald-600';
      case PresentMonitorEventLevel.Warning:
        return 'text-amber-600';
      case PresentMonitorEventLevel.Info:
        return 'text-sky-600';
      case PresentMonitorEventLevel.Accent:
        return 'text-purple-600';
      default:
        return 'text-gray-600';
    }
  })();

  return { kindLabel, textClass };
};
