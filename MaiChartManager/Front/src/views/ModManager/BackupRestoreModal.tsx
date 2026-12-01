import { computed, defineComponent, ref, watch, type PropType } from 'vue';
import { useI18n } from 'vue-i18n';
import { Button, Modal, theme } from '@munet/ui';
import {
  formatConfigEntryValue,
  getNameForPath,
  type AquaMaiConfigEntry,
  type AquaMaiConfigSection,
  type ConfigDto,
  type ConfigValue,
} from '@aquamai/config-editor';
import api from '@/client/api';
import { globalCapture } from '@/store/refs';
import { configSignatureSkipped } from './refs';
import {
  computeBackupDiff,
  countBackupDiffs,
  formatBackupTitle,
  getBackupSectionEnabled,
  toNormalizedBackup,
  type NormalizedBackup,
  type SectionDiff,
} from './backupDiff';

interface RestoredSectionRecord {
  readonly kind: 'section';
  readonly sectionPath: string;
  readonly backupEnabled: boolean;
  readonly prevEnabled: boolean;
  readonly prevIsDefault: boolean;
}

interface RestoredEntryRecord {
  readonly kind: 'entry';
  readonly sectionPath: string;
  readonly entry: AquaMaiConfigEntry;
  readonly backupValue: ConfigValue;
  readonly prevValue: ConfigValue;
  readonly prevIsDefault: boolean;
  readonly autoEnabledSection: boolean;
  readonly prevSectionEnabled: boolean;
  readonly prevSectionIsDefault: boolean;
}

type RestoredRecord = RestoredSectionRecord | RestoredEntryRecord;

interface DisplaySectionDiff {
  readonly section: AquaMaiConfigSection;
  readonly liveDiff: SectionDiff | null;
  readonly switchItem: {
    readonly key: string;
    readonly backupEnabled: boolean;
    readonly currentEnabled: boolean;
    readonly restored: boolean;
  } | null;
  readonly entryItems: readonly {
    readonly key: string;
    readonly entry: AquaMaiConfigEntry;
    readonly backupValue: ConfigValue;
    readonly currentValue: ConfigValue;
    readonly restored: boolean;
  }[];
  readonly backupEnabled: boolean;
}

export default defineComponent({
  props: {
    show: Boolean,
    onUpdateShow: Function as PropType<(v: boolean) => void>,
    config: { type: Object as PropType<ConfigDto>, required: true },
  },
  setup(props, { emit }) {
    const { t, locale } = useI18n();
    const loading = ref(false);
    const backups = ref<NormalizedBackup[]>([]);
    const selectedFileName = ref<string | null>(null);
    const restoredRecords = ref<Record<string, RestoredRecord>>({});

    let loadEpoch = 0;

    const show = computed({
      get: () => props.show,
      set: (value: boolean) => {
        props.onUpdateShow?.(value);
        emit('update:show', value);
      },
    });

    const loadBackups = async () => {
      const epoch = ++loadEpoch;
      loading.value = true;
      backups.value = [];
      selectedFileName.value = null;
      restoredRecords.value = {};
      try {
        const res = await api.GetAquaMaiConfigBackups({
          skipSignatureCheck: configSignatureSkipped.value,
        });
        if (epoch !== loadEpoch) {
          return;
        }
        const normalized = res.data.map(toNormalizedBackup);
        backups.value = normalized;
        const firstWithDiff = normalized.find(
          (item) => item.parseError === null && countBackupDiffs(computeBackupDiff(item, props.config)) > 0,
        );
        selectedFileName.value = (firstWithDiff ?? normalized[0])?.fileName ?? null;
      } catch (e) {
        if (epoch === loadEpoch) {
          globalCapture(e, t('mod.backup.loadFailed'));
        }
      } finally {
        if (epoch === loadEpoch) {
          loading.value = false;
        }
      }
    };

    watch(() => props.show, (visible) => {
      if (visible) {
        void loadBackups();
      } else {
        ++loadEpoch;
        restoredRecords.value = {};
      }
    });

    watch(selectedFileName, () => {
      restoredRecords.value = {};
    });

    const backupEntries = computed(() =>
      backups.value.map((backup) => {
        const diffs = computeBackupDiff(backup, props.config);
        return {
          backup,
          diffs,
          diffCount: countBackupDiffs(diffs),
        };
      }),
    );

    const selectedEntry = computed(() =>
      backupEntries.value.find((item) => item.backup.fileName === selectedFileName.value) ?? null,
    );

    // 将当前实时差异与本轮已恢复但尚未切走的行合并，避免点击恢复后行突然消失导致误触
    const displaySections = computed<DisplaySectionDiff[]>(() => {
      const current = selectedEntry.value;
      if (!current || current.backup.parseError !== null) {
        return [];
      }

      const liveBySection = new Map(current.diffs.map((item) => [item.section.path, item]));
      const result: DisplaySectionDiff[] = [];

      for (const section of props.config.sections) {
        const sectionState = props.config.sectionStates[section.path];
        if (!sectionState) {
          continue;
        }

        const liveDiff = liveBySection.get(section.path) ?? null;
        const switchKey = `section:${section.path}`;
        const restoredSwitch = restoredRecords.value[switchKey];

        const switchItem = liveDiff?.switchDiff
          ? {
              key: liveDiff.switchDiff.key,
              backupEnabled: liveDiff.switchDiff.backupEnabled,
              currentEnabled: liveDiff.switchDiff.currentEnabled,
              restored: false,
            }
          : restoredSwitch?.kind === 'section'
            ? {
                key: switchKey,
                backupEnabled: restoredSwitch.backupEnabled,
                currentEnabled: sectionState.enabled,
                restored: true,
              }
            : null;

        const liveEntryMap = new Map(liveDiff?.entryDiffs.map((item) => [item.entry.path, item]) ?? []);
        const entryItems: DisplaySectionDiff['entryItems'][number][] = [];

        for (const entry of section.entries) {
          const entryKey = `entry:${entry.path}`;
          const liveItem = liveEntryMap.get(entry.path);
          if (liveItem) {
            entryItems.push({
              key: liveItem.key,
              entry: liveItem.entry,
              backupValue: liveItem.backupValue,
              currentValue: liveItem.currentValue,
              restored: false,
            });
            continue;
          }

          const restoredEntry = restoredRecords.value[entryKey];
          if (restoredEntry?.kind === 'entry') {
            const entryState = props.config.entryStates[entry.path];
            if (entryState) {
              entryItems.push({
                key: entryKey,
                entry,
                backupValue: restoredEntry.backupValue,
                currentValue: entryState.value,
                restored: true,
              });
            }
          }
        }

        if (switchItem || entryItems.length > 0) {
          result.push({
            section,
            liveDiff,
            switchItem,
            entryItems,
            backupEnabled: getBackupSectionEnabled(current.backup, section, sectionState),
          });
        }
      }

      return result;
    });

    const restoreSwitch = (sectionPath: string, backupEnabled: boolean) => {
      const sectionState = props.config.sectionStates[sectionPath];
      if (!sectionState) {
        return;
      }
      const key = `section:${sectionPath}`;
      restoredRecords.value = {
        ...restoredRecords.value,
        [key]: {
          kind: 'section',
          sectionPath,
          backupEnabled,
          prevEnabled: sectionState.enabled,
          prevIsDefault: sectionState.isDefault,
        },
      };
      sectionState.enabled = backupEnabled;
      sectionState.isDefault = backupEnabled === sectionState.defaultEnabled;
    };

    const restoreEntry = (
      section: AquaMaiConfigSection,
      entry: AquaMaiConfigEntry,
      backupValue: ConfigValue,
      backupEnabled: boolean,
    ) => {
      const sectionState = props.config.sectionStates[section.path];
      const entryState = props.config.entryStates[entry.path];
      if (!sectionState || !entryState) {
        return;
      }

      const prevSectionEnabled = sectionState.enabled;
      const prevSectionIsDefault = sectionState.isDefault;
      let autoEnabledSection = false;
      // 禁用栏目下的条目在保存时会被后端跳过，因此恢复其中条目时需一并启用栏目
      if (!section.attribute.alwaysEnabled && !sectionState.enabled && backupEnabled) {
        sectionState.enabled = true;
        sectionState.isDefault = sectionState.enabled === sectionState.defaultEnabled;
        autoEnabledSection = true;
      }

      const key = `entry:${entry.path}`;
      restoredRecords.value = {
        ...restoredRecords.value,
        [key]: {
          kind: 'entry',
          sectionPath: section.path,
          entry,
          backupValue,
          prevValue: entryState.value,
          prevIsDefault: entryState.isDefault,
          autoEnabledSection,
          prevSectionEnabled,
          prevSectionIsDefault,
        },
      };
      entryState.value = backupValue;
      entryState.isDefault = backupValue === entryState.defaultValue;
    };

    const restoreSectionDiff = (sectionDiff: SectionDiff) => {
      if (sectionDiff.switchDiff) {
        restoreSwitch(sectionDiff.section.path, sectionDiff.switchDiff.backupEnabled);
        if (!sectionDiff.switchDiff.backupEnabled) {
          return;
        }
      }
      for (const item of sectionDiff.entryDiffs) {
        restoreEntry(sectionDiff.section, item.entry, item.backupValue, true);
      }
    };

    const restoreAll = () => {
      const current = selectedEntry.value;
      if (!current) {
        return;
      }
      for (const sectionDiff of current.diffs) {
        restoreSectionDiff(sectionDiff);
      }
    };

    const undoRecord = (key: string) => {
      const record = restoredRecords.value[key];
      if (!record) {
        return;
      }
      const nextRecords = { ...restoredRecords.value };
      delete nextRecords[key];
      restoredRecords.value = nextRecords;

      if (record.kind === 'section') {
        const sectionState = props.config.sectionStates[record.sectionPath];
        if (sectionState) {
          sectionState.enabled = record.prevEnabled;
          sectionState.isDefault = record.prevIsDefault;
        }
        return;
      }

      const entryState = props.config.entryStates[record.entry.path];
      if (entryState) {
        entryState.value = record.prevValue;
        entryState.isDefault = record.prevIsDefault;
      }
      if (record.autoEnabledSection) {
        const stillNeedsSection = Object.values(nextRecords).some(
          (other) => other.kind === 'entry' && other.sectionPath === record.sectionPath && other.autoEnabledSection,
        );
        if (!stillNeedsSection) {
          const sectionState = props.config.sectionStates[record.sectionPath];
          if (sectionState) {
            sectionState.enabled = record.prevSectionEnabled;
            sectionState.isDefault = record.prevSectionIsDefault;
          }
        }
      }
    };

    const formatEntryDisplay = (entry: AquaMaiConfigEntry, value: ConfigValue): { text: string; muted: boolean } => {
      if (value === '') {
        return { text: t('mod.backup.emptyValue'), muted: true };
      }
      const text = formatConfigEntryValue(entry, value, t);
      if (text === '') {
        return { text: t('mod.backup.emptyValue'), muted: true };
      }
      return { text, muted: value === null || value === undefined };
    };

    const formatSwitchDisplay = (enabled: boolean) => (enabled ? t('mod.on') : t('mod.off'));

    const renderValueCell = (text: string, muted: boolean, side: 'backup' | 'current', restored: boolean) => {
      const highlightClass = restored
        ? 'bg-neutral-500/8 border-neutral-500/20'
        : side === 'backup'
          ? 'bg-emerald-500/12 border-emerald-500/25'
          : 'bg-red-500/12 border-red-500/25';

      return (
        <div
          class={[
            'px-2.5 py-1.5 rd border-1 border-solid text-sm break-all flex items-center min-w-0',
            highlightClass,
            muted && 'op-60',
          ]}
        >
          {text}
        </div>
      );
    };

    const renderSwitchRow = (
      section: AquaMaiConfigSection,
      item: NonNullable<DisplaySectionDiff['switchItem']>,
    ) => (
      <div
        key={item.key}
        class="grid cols-[minmax(8em,12em)_1fr_1fr_auto] items-center gap-2 py-1"
      >
        <div class="text-sm font-medium truncate" title={`${section.path}.Disabled`}>
          {t('mod.backup.sectionEnabled')}
        </div>
        {renderValueCell(formatSwitchDisplay(item.backupEnabled), false, 'backup', item.restored)}
        {renderValueCell(formatSwitchDisplay(item.currentEnabled), false, 'current', item.restored)}
        <div class="flex items-center justify-end gap-2 min-w-6.5em">
          {item.restored ? (
            <>
              <span class="text-xs c-green-6">{t('mod.backup.restored')}</span>
              <Button size="small" onClick={() => undoRecord(item.key)}>
                {t('mod.backup.undo')}
              </Button>
            </>
          ) : (
            <Button size="small" onClick={() => restoreSwitch(section.path, item.backupEnabled)}>
              {t('mod.backup.restore')}
            </Button>
          )}
        </div>
      </div>
    );

    const renderEntryRow = (
      section: AquaMaiConfigSection,
      backupEnabled: boolean,
      item: DisplaySectionDiff['entryItems'][number],
    ) => {
      const backupDisplay = formatEntryDisplay(item.entry, item.backupValue);
      const currentDisplay = formatEntryDisplay(item.entry, item.currentValue);
      return (
        <div
          key={item.key}
          class="grid cols-[minmax(8em,12em)_1fr_1fr_auto] items-center gap-2 py-1"
        >
          <div class="text-sm truncate" title={item.entry.path}>
            {getNameForPath(
              item.entry.path,
              item.entry.name,
              item.entry.attribute.comment.nameZh,
              locale.value,
            )}
          </div>
          {renderValueCell(backupDisplay.text, backupDisplay.muted, 'backup', item.restored)}
          {renderValueCell(currentDisplay.text, currentDisplay.muted, 'current', item.restored)}
          <div class="flex items-center justify-end gap-2 min-w-6.5em">
            {item.restored ? (
              <>
                <span class="text-xs c-green-6">{t('mod.backup.restored')}</span>
                <Button size="small" onClick={() => undoRecord(item.key)}>
                  {t('mod.backup.undo')}
                </Button>
              </>
            ) : (
              <Button
                size="small"
                onClick={() => restoreEntry(section, item.entry, item.backupValue, backupEnabled)}
              >
                {t('mod.backup.restore')}
              </Button>
            )}
          </div>
        </div>
      );
    };

    const renderBackupList = () => {
      if (loading.value) {
        return (
          <div class="h-full flex items-center justify-center gap-2 text-sm op-60">
            <span class="i-mdi-loading animate-spin text-lg" />
            <span>{t('common.loading')}</span>
          </div>
        );
      }

      if (backupEntries.value.length === 0) {
        return (
          <div class="h-full flex items-center justify-center text-sm op-60 text-center px-2">
            {t('mod.backup.empty')}
          </div>
        );
      }

      return (
        <div class="flex flex-col gap-1 pr-1">
          {backupEntries.value.map(({ backup, diffCount }) => {
            const label = formatBackupTitle(backup);
            const selected = selectedFileName.value === backup.fileName;
            return (
              <div
                key={backup.fileName}
                class={[
                  'px-3 py-2 rd cursor-pointer transition-colors flex flex-col gap-1',
                  selected && theme.value.listItemSelect,
                  theme.value.listItemHover,
                ]}
                onClick={() => {
                  selectedFileName.value = backup.fileName;
                }}
              >
                <div class="flex items-center justify-between gap-2">
                  <span class="text-sm font-mono truncate" title={backup.fileName}>
                    {label.title}
                  </span>
                </div>
                <div class="flex items-center justify-between gap-2 text-xs">
                  <span class="op-55 truncate">{label.subtitle ?? ''}</span>
                  {backup.parseError !== null ? (
                    <span class="c-orange-6 shrink-0">{t('mod.backup.parseFailed')}</span>
                  ) : diffCount > 0 ? (
                    <span class="px-1.5 py-0.5 rd bg-[color-mix(in_oklab,var(--link-color)_16%,transparent)] text-[var(--link-color)] font-500 shrink-0">
                      {t('mod.backup.diffCount', { count: diffCount })}
                    </span>
                  ) : (
                    <span class="op-50 shrink-0">{t('mod.backup.noDiff')}</span>
                  )}
                </div>
              </div>
            );
          })}
        </div>
      );
    };

    const renderDiffPanel = () => {
      const current = selectedEntry.value;
      if (!current) {
        return null;
      }

      const label = formatBackupTitle(current.backup);
      return (
        <div class="flex flex-col h-full min-h-0 gap-3">
          <div class="flex items-center justify-between gap-2 shrink-0 pb-2 border-b border-b-solid border-neutral-500/20">
            <div class="flex items-center gap-2 min-w-0">
              <span class="font-mono font-600 truncate" title={current.backup.fileName}>
                {label.title}
              </span>
              {current.backup.parseError === null && current.diffCount > 0 && (
                <span class="text-xs op-65 shrink-0">
                  {t('mod.backup.diffCount', { count: current.diffCount })}
                </span>
              )}
            </div>
            <Button
              size="small"
              disabled={current.backup.parseError !== null || current.diffCount === 0}
              onClick={restoreAll}
            >
              {t('mod.backup.restoreAll')}
            </Button>
          </div>

          {current.backup.parseError !== null ? (
            <div class="flex-1 flex flex-col items-center justify-center gap-2 text-center px-4">
              <div class="text-lg font-600 c-orange-6">{t('mod.backup.parseFailed')}</div>
              <div class="text-sm op-70 break-all max-w-120">{current.backup.parseError}</div>
            </div>
          ) : displaySections.value.length === 0 ? (
            <div class="flex-1 flex items-center justify-center text-sm op-60">
              {t('mod.backup.identical')}
            </div>
          ) : (
            <div class="flex flex-col flex-1 min-h-0 gap-2">
              <div class="grid cols-[minmax(8em,12em)_1fr_1fr_auto] items-center gap-2 px-2 text-xs font-600 op-60 shrink-0">
                <div>{t('mod.backup.item')}</div>
                <div>{t('mod.backup.backupValue')}</div>
                <div>{t('mod.backup.currentValue')}</div>
                <div class="min-w-6.5em text-right" />
              </div>
              <div class="flex-1 min-h-0 of-y-auto cst pr-1 flex flex-col gap-3">
                {displaySections.value.map((sectionDiff) => (
                  <div
                    key={sectionDiff.section.path}
                    class="flex flex-col gap-1 p-2.5 rd-lg border border-solid border-neutral-500/20"
                  >
                    <div class="flex items-center justify-between gap-2 pb-1 border-b border-b-solid border-neutral-500/12">
                      <div class="font-600 text-base truncate" title={sectionDiff.section.path}>
                        {getNameForPath(
                          sectionDiff.section.path,
                          sectionDiff.section.path.split('.').pop() ?? sectionDiff.section.path,
                          sectionDiff.section.attribute.comment.nameZh,
                          locale.value,
                        )}
                      </div>
                      {sectionDiff.liveDiff && sectionDiff.liveDiff.diffCount > 1 && (
                        <Button
                          size="small"
                          onClick={() => restoreSectionDiff(sectionDiff.liveDiff!)}
                        >
                          {t('mod.backup.restoreSection')}
                        </Button>
                      )}
                    </div>
                    {sectionDiff.switchItem && renderSwitchRow(sectionDiff.section, sectionDiff.switchItem)}
                    {sectionDiff.entryItems.map((entryItem) =>
                      renderEntryRow(sectionDiff.section, sectionDiff.backupEnabled, entryItem),
                    )}
                  </div>
                ))}
              </div>
            </div>
          )}
        </div>
      );
    };

    return () => (
      <Modal
        width="min(92vw, 76em)"
        innerClass="h-[min(85dvh,48em)]"
        title={t('mod.backup.title')}
        v-model:show={show.value}
      >
        <div class="h-full min-h-0 grid cols-[16em_1fr] max-[760px]:cols-1 max-[760px]:rows-[12em_1fr] gap-4">
          <div class="min-h-0 of-y-auto cst border-r max-[760px]:border-r-0 max-[760px]:border-b border-solid border-neutral-500/20 pr-2 max-[760px]:pr-0 max-[760px]:pb-2">
            {renderBackupList()}
          </div>
          <div class="min-h-0 overflow-hidden">
            {renderDiffPanel()}
          </div>
        </div>
      </Modal>
    );
  },
});
