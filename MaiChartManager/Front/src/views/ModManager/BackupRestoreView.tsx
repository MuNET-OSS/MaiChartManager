import { computed, defineComponent, nextTick, onBeforeUnmount, onMounted, ref, watch, type PropType } from 'vue';
import { useI18n } from 'vue-i18n';
import { Button, theme } from '@munet/ui';
import {
  areConfigValuesEqual,
  cloneConfigValue,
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
}

interface AutoEnabledSectionState {
  readonly prevEnabled: boolean;
  readonly prevIsDefault: boolean;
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

// 使用固定 rem 列宽，避免表头与正文因字体大小不同及操作按钮宽度变化导致错位
const DIFF_GRID_COLS = 'grid cols-[minmax(8rem,12rem)_1fr_1fr_8rem] items-center gap-2';
const PAGE_SIZE = 30;
const LOAD_MORE_THRESHOLD_PX = 120;

export default defineComponent({
  props: {
    config: { type: Object as PropType<ConfigDto>, required: true },
  },
  setup(props) {
    const { t, locale } = useI18n();
    const loading = ref(false);
    const loadingMore = ref(false);
    const hasMore = ref(false);
    const backups = ref<NormalizedBackup[]>([]);
    const selectedFileName = ref<string | null>(null);
    const restoredRecords = ref<Record<string, RestoredRecord>>({});
    // 按栏目维度记录自动启用前的状态，避免同栏目多条恢复记录撤销顺序影响栏目开关
    const autoEnabledSections = ref<Record<string, AutoEnabledSectionState>>({});
    const listScrollEl = ref<HTMLElement | null>(null);

    let loadEpoch = 0;
    let nextOffset = 0;

    const checkLoadMoreIfNeeded = () => {
      const el = listScrollEl.value;
      if (!el || loading.value || loadingMore.value || !hasMore.value) {
        return;
      }
      if (el.scrollHeight - el.scrollTop - el.clientHeight <= LOAD_MORE_THRESHOLD_PX) {
        void loadMoreBackups();
      }
    };

    const loadMoreBackups = async () => {
      if (loading.value || loadingMore.value || !hasMore.value) {
        return;
      }
      const epoch = loadEpoch;
      const offset = nextOffset;
      loadingMore.value = true;
      let succeeded = false;
      try {
        const res = await api.GetAquaMaiConfigBackups({
          skipSignatureCheck: configSignatureSkipped.value,
          offset,
          limit: PAGE_SIZE,
        });
        if (epoch !== loadEpoch) {
          return;
        }
        const rawItems = res.data.items ?? [];
        const existingNames = new Set(backups.value.map((item) => item.fileName));
        const appended = rawItems
          .map(toNormalizedBackup)
          .filter((item) => !existingNames.has(item.fileName));
        if (appended.length > 0) {
          backups.value = [...backups.value, ...appended];
        }
        nextOffset = offset + rawItems.length;
        hasMore.value = Boolean(res.data.hasMore) && rawItems.length > 0;
        succeeded = true;
      } catch (e) {
        if (epoch === loadEpoch) {
          globalCapture(e, t('mod.backup.loadFailed'));
        }
      } finally {
        if (epoch === loadEpoch) {
          loadingMore.value = false;
          // 仅在本次请求成功后检查容器是否未撑满，避免失败时陷入重试循环
          if (succeeded && hasMore.value) {
            void nextTick().then(checkLoadMoreIfNeeded);
          }
        }
      }
    };

    const loadBackups = async () => {
      const epoch = ++loadEpoch;
      loading.value = true;
      loadingMore.value = false;
      hasMore.value = false;
      nextOffset = 0;
      backups.value = [];
      selectedFileName.value = null;
      restoredRecords.value = {};
      autoEnabledSections.value = {};
      let succeeded = false;
      try {
        const res = await api.GetAquaMaiConfigBackups({
          skipSignatureCheck: configSignatureSkipped.value,
          offset: 0,
          limit: PAGE_SIZE,
        });
        if (epoch !== loadEpoch) {
          return;
        }
        const rawItems = res.data.items ?? [];
        const normalized = rawItems.map(toNormalizedBackup);
        backups.value = normalized;
        nextOffset = rawItems.length;
        hasMore.value = Boolean(res.data.hasMore) && rawItems.length > 0;
        const firstWithDiff = normalized.find(
          (item) => item.parseError === null && countBackupDiffs(computeBackupDiff(item, props.config)) > 0,
        );
        selectedFileName.value = (firstWithDiff ?? normalized[0])?.fileName ?? null;
        succeeded = true;
      } catch (e) {
        if (epoch === loadEpoch) {
          globalCapture(e, t('mod.backup.loadFailed'));
        }
      } finally {
        if (epoch === loadEpoch) {
          loading.value = false;
          if (succeeded && hasMore.value) {
            void nextTick().then(checkLoadMoreIfNeeded);
          }
        }
      }
    };

    onMounted(() => {
      void loadBackups();
    });

    onBeforeUnmount(() => {
      ++loadEpoch;
    });

    watch(selectedFileName, () => {
      restoredRecords.value = {};
      autoEnabledSections.value = {};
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
      // 显式恢复开关后由该开关记录接管栏目状态，不再作为自动启用处理
      if (autoEnabledSections.value[sectionPath]) {
        const nextAutoEnabled = { ...autoEnabledSections.value };
        delete nextAutoEnabled[sectionPath];
        autoEnabledSections.value = nextAutoEnabled;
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

      // 禁用栏目下的条目在保存时会被后端跳过，因此恢复其中条目时需一并启用栏目
      if (!section.attribute.alwaysEnabled && !sectionState.enabled && backupEnabled) {
        autoEnabledSections.value = {
          ...autoEnabledSections.value,
          [section.path]: {
            prevEnabled: sectionState.enabled,
            prevIsDefault: sectionState.isDefault,
          },
        };
        sectionState.enabled = true;
        sectionState.isDefault = sectionState.enabled === sectionState.defaultEnabled;
      }

      const key = `entry:${entry.path}`;
      restoredRecords.value = {
        ...restoredRecords.value,
        [key]: {
          kind: 'entry',
          sectionPath: section.path,
          entry,
          backupValue,
          prevValue: cloneConfigValue(entryState.value),
          prevIsDefault: entryState.isDefault,
        },
      };
      entryState.value = cloneConfigValue(backupValue);
      entryState.isDefault = areConfigValuesEqual(backupValue, entryState.defaultValue);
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

      if (record.kind === 'section') {
        const sectionState = props.config.sectionStates[record.sectionPath];
        if (sectionState) {
          sectionState.enabled = record.prevEnabled;
          sectionState.isDefault = record.prevIsDefault;
        }
        // 撤销开关后栏目回到禁用态时，同栏目已恢复条目在保存时会被跳过，需一并回滚
        if (!record.prevEnabled) {
          for (const [otherKey, other] of Object.entries(nextRecords)) {
            if (other.kind === 'entry' && other.sectionPath === record.sectionPath) {
              const entryState = props.config.entryStates[other.entry.path];
              if (entryState) {
                entryState.value = cloneConfigValue(other.prevValue);
                entryState.isDefault = other.prevIsDefault;
              }
              delete nextRecords[otherKey];
            }
          }
          if (autoEnabledSections.value[record.sectionPath]) {
            const nextAutoEnabled = { ...autoEnabledSections.value };
            delete nextAutoEnabled[record.sectionPath];
            autoEnabledSections.value = nextAutoEnabled;
          }
        }
        restoredRecords.value = nextRecords;
        return;
      }

      restoredRecords.value = nextRecords;
      const entryState = props.config.entryStates[record.entry.path];
      if (entryState) {
        entryState.value = cloneConfigValue(record.prevValue);
        entryState.isDefault = record.prevIsDefault;
      }
      const autoEnabled = autoEnabledSections.value[record.sectionPath];
      if (autoEnabled) {
        const stillNeedsSection = Object.values(nextRecords).some(
          (other) => other.sectionPath === record.sectionPath,
        );
        if (!stillNeedsSection) {
          const sectionState = props.config.sectionStates[record.sectionPath];
          if (sectionState) {
            sectionState.enabled = autoEnabled.prevEnabled;
            sectionState.isDefault = autoEnabled.prevIsDefault;
          }
          const nextAutoEnabled = { ...autoEnabledSections.value };
          delete nextAutoEnabled[record.sectionPath];
          autoEnabledSections.value = nextAutoEnabled;
        }
      }
    };

    const formatEntryDisplay = (entry: AquaMaiConfigEntry, value: ConfigValue): { text: string; muted: boolean } => {
      if (value === '') {
        return { text: t('mod.backup.emptyValue'), muted: true };
      }
      const text = formatConfigEntryValue(entry, value, t, locale.value);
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
          ? 'bg-red-500/12 border-red-500/25'
          : 'bg-emerald-500/12 border-emerald-500/25';

      return (
        <div
          class={[
            'px-2.5 py-1.5 rd border-1 border-solid text-sm break-all whitespace-pre-line flex items-center min-w-0',
            highlightClass,
            muted && 'op-60',
          ]}
        >
          {text}
        </div>
      );
    };

    const renderActionCell = (key: string, restored: boolean, onRestore: () => void) => (
      <div class="flex items-center justify-end gap-2">
        {restored ? (
          <>
            <span class="text-xs c-green-6 shrink-0">{t('mod.backup.restored')}</span>
            <Button size="small" onClick={() => undoRecord(key)}>
              {t('mod.backup.undo')}
            </Button>
          </>
        ) : (
          <Button size="small" onClick={onRestore}>
            {t('mod.backup.restore')}
          </Button>
        )}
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
          class={[DIFF_GRID_COLS, 'py-1']}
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
          {renderActionCell(item.key, item.restored, () =>
            restoreEntry(section, item.entry, item.backupValue, backupEnabled),
          )}
        </div>
      );
    };

    const renderBackupList = () => (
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
        {loadingMore.value && (
          <div class="flex items-center justify-center gap-1.5 py-2 text-xs op-60">
            <span class="i-mdi-loading animate-spin text-sm" />
            <span>{t('common.loading')}</span>
          </div>
        )}
      </div>
    );

    const renderSectionCard = (sectionDiff: DisplaySectionDiff) => {
      const sectionTitle = getNameForPath(
        sectionDiff.section.path,
        sectionDiff.section.path.split('.').pop() ?? sectionDiff.section.path,
        sectionDiff.section.attribute.comment.nameZh,
        locale.value,
      );
      const { switchItem } = sectionDiff;

      return (
        <div
          key={sectionDiff.section.path}
          class={['flex flex-col gap-1 px-3 py-2.5 rd-lg', theme.value.listItem]}
        >
          {switchItem ? (
            <div
              class={[
                DIFF_GRID_COLS,
                sectionDiff.entryItems.length > 0 && 'pb-2 border-b border-b-solid border-neutral-500/12',
              ]}
            >
              <div class="font-600 text-base truncate" title={sectionDiff.section.path}>
                {sectionTitle}
              </div>
              {renderValueCell(
                formatSwitchDisplay(switchItem.backupEnabled),
                false,
                'backup',
                switchItem.restored,
              )}
              {renderValueCell(
                formatSwitchDisplay(switchItem.currentEnabled),
                false,
                'current',
                switchItem.restored,
              )}
              {renderActionCell(switchItem.key, switchItem.restored, () =>
                restoreSwitch(sectionDiff.section.path, switchItem.backupEnabled),
              )}
            </div>
          ) : (
            <div class="flex items-center justify-between gap-2 pb-1.5 border-b border-b-solid border-neutral-500/12">
              <div class="font-600 text-base truncate" title={sectionDiff.section.path}>
                {sectionTitle}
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
          )}

          {sectionDiff.entryItems.map((entryItem) =>
            renderEntryRow(sectionDiff.section, sectionDiff.backupEnabled, entryItem),
          )}

          {switchItem
            && sectionDiff.liveDiff
            && sectionDiff.liveDiff.diffCount > 1
            && (switchItem.backupEnabled || switchItem.restored) && (
              <div class="flex justify-end pt-1">
                <Button
                  size="small"
                  onClick={() => restoreSectionDiff(sectionDiff.liveDiff!)}
                >
                  {t('mod.backup.restoreSection')}
                </Button>
              </div>
          )}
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
              <div class={[DIFF_GRID_COLS, 'px-3 mr-1 text-xs font-600 op-60 shrink-0']}>
                <div>{t('mod.backup.item')}</div>
                <div>{t('mod.backup.backupValue')}</div>
                <div>{t('mod.backup.currentValue')}</div>
                <div />
              </div>
              <div class="flex-1 min-h-0 of-y-auto cst pr-1 flex flex-col gap-3">
                {displaySections.value.map(renderSectionCard)}
              </div>
            </div>
          )}
        </div>
      );
    };

    return () => (
      <div class="h-full min-h-0 flex flex-col">
        {loading.value ? (
          <div class="flex-1 flex items-center justify-center gap-2 text-sm op-60">
            <span class="i-mdi-loading animate-spin text-lg" />
            <span>{t('common.loading')}</span>
          </div>
        ) : backupEntries.value.length === 0 ? (
          <div class="flex-1 flex items-center justify-center text-sm op-60 text-center px-2">
            {t('mod.backup.empty')}
          </div>
        ) : (
          <div class="grid cols-[15em_1fr] max-[760px]:cols-1 max-[760px]:rows-[12em_1fr] gap-4 flex-1 min-h-0">
            <div
              ref={listScrollEl}
              class="min-h-0 of-y-auto cst border-r max-[760px]:border-r-0 max-[760px]:border-b border-solid border-neutral-500/20 pr-2 max-[760px]:pr-0 max-[760px]:pb-2"
              onScroll={checkLoadMoreIfNeeded}
            >
              {renderBackupList()}
            </div>
            <div class="min-h-0 overflow-hidden">
              {renderDiffPanel()}
            </div>
          </div>
        )}
      </div>
    );
  },
});
