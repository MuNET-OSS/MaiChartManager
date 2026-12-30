import type { AquaMaiConfigBackupDto } from '@/client/apiGen';
import { areConfigValuesEqual } from '@aquamai/config-editor';
import type {
  AquaMaiConfigEntry,
  AquaMaiConfigSection,
  ConfigDto,
  ConfigValue,
  EntryState,
  SectionState,
} from '@aquamai/config-editor';
import { toConfigValue } from './editorAdapter';

export interface NormalizedBackup {
  readonly fileName: string;
  readonly timestamp: string;
  readonly sectionOverrides: Readonly<Record<string, boolean>>;
  readonly entryOverrides: Readonly<Record<string, ConfigValue>>;
  readonly parseError: string | null;
}

export interface SectionSwitchDiff {
  readonly key: string;
  readonly backupEnabled: boolean;
  readonly currentEnabled: boolean;
}

export interface EntryDiff {
  readonly key: string;
  readonly entry: AquaMaiConfigEntry;
  readonly backupValue: ConfigValue;
  readonly currentValue: ConfigValue;
}

export interface SectionDiff {
  readonly section: AquaMaiConfigSection;
  readonly switchDiff: SectionSwitchDiff | null;
  readonly entryDiffs: readonly EntryDiff[];
  readonly diffCount: number;
}

const TIMESTAMP_FILE_NAME_RE = /^(\d{4})-(\d{2})-(\d{2})_(\d{2})-(\d{2})-(\d{2})\.toml$/i;

export const toNormalizedBackup = (dto: AquaMaiConfigBackupDto): NormalizedBackup => {
  const entryOverrides: Record<string, ConfigValue> = {};
  for (const [path, value] of Object.entries(dto.entryOverrides ?? {})) {
    entryOverrides[path] = toConfigValue(value);
  }
  return {
    fileName: dto.fileName ?? '',
    timestamp: dto.timestamp ?? '',
    sectionOverrides: dto.sectionOverrides ?? {},
    entryOverrides,
    parseError: dto.parseError ?? null,
  };
};

export const formatBackupTitle = (backup: NormalizedBackup): { title: string; subtitle: string | null } => {
  const match = TIMESTAMP_FILE_NAME_RE.exec(backup.fileName);
  if (match) {
    const [, year, month, day, hour, minute, second] = match;
    return {
      title: `${year}-${month}-${day} ${hour}:${minute}:${second}`,
      subtitle: null,
    };
  }
  const name = backup.fileName.replace(/\.toml$/i, '') || backup.fileName;
  const date = backup.timestamp ? new Date(backup.timestamp) : null;
  return {
    title: name,
    subtitle: date && !Number.isNaN(date.getTime()) ? date.toLocaleString() : null,
  };
};

export const getBackupSectionEnabled = (
  backup: NormalizedBackup,
  section: AquaMaiConfigSection,
  currentState: SectionState,
): boolean => {
  if (section.attribute.alwaysEnabled) {
    return true;
  }
  if (Object.prototype.hasOwnProperty.call(backup.sectionOverrides, section.path)) {
    return backup.sectionOverrides[section.path] ?? currentState.defaultEnabled;
  }
  return currentState.defaultEnabled;
};

export const getBackupEntryValue = (
  backup: NormalizedBackup,
  entryPath: string,
  currentState: EntryState,
): ConfigValue => {
  if (Object.prototype.hasOwnProperty.call(backup.entryOverrides, entryPath)) {
    return backup.entryOverrides[entryPath]!;
  }
  return currentState.defaultValue;
};

export const computeBackupDiff = (backup: NormalizedBackup, config: ConfigDto): SectionDiff[] => {
  if (backup.parseError !== null) {
    return [];
  }

  const sectionDiffs: SectionDiff[] = [];
  for (const section of config.sections) {
    const sectionState = config.sectionStates[section.path];
    if (!sectionState) {
      continue;
    }

    const currentEnabled = section.attribute.alwaysEnabled || sectionState.enabled;
    const backupEnabled = getBackupSectionEnabled(backup, section, sectionState);

    if (section.attribute.exampleHidden && !currentEnabled && !backupEnabled) {
      continue;
    }

    const switchDiff: SectionSwitchDiff | null = !section.attribute.alwaysEnabled && backupEnabled !== currentEnabled
      ? {
          key: `section:${section.path}`,
          backupEnabled,
          currentEnabled,
        }
      : null;

    const entryDiffs: EntryDiff[] = [];
    if (backupEnabled || currentEnabled) {
      for (const entry of section.entries) {
        const entryState = config.entryStates[entry.path];
        if (!entryState) {
          continue;
        }
        const backupValue = backupEnabled ? getBackupEntryValue(backup, entry.path, entryState) : entryState.defaultValue;
        const currentValue = currentEnabled ? entryState.value : entryState.defaultValue;
        if (!areConfigValuesEqual(backupValue, currentValue)) {
          entryDiffs.push({
            key: `entry:${entry.path}`,
            entry,
            backupValue,
            currentValue,
          });
        }
      }
    }

    const diffCount = (switchDiff ? 1 : 0) + entryDiffs.length;
    if (diffCount > 0) {
      sectionDiffs.push({
        section,
        switchDiff,
        entryDiffs,
        diffCount,
      });
    }
  }

  return sectionDiffs;
};

export const countBackupDiffs = (diffs: readonly SectionDiff[]): number =>
  diffs.reduce((total, item) => total + item.diffCount, 0);
