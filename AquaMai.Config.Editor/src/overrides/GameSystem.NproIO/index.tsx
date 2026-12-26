import { CheckBox } from '@munet/ui';
import { defineComponent, type PropType } from 'vue';
import { useI18n } from 'vue-i18n';
import { ENTRY_GROUP_PADDING, ENTRY_LABEL_CLASS } from '../../constants';
import { ConfigEntry } from '../../components/ConfigEntry';
import type { ConfigSection, EntryState, SectionState } from '../../types';

const PREFIX = 'GameSystem.NproIO.';

const knownPaths = ['Touch1p', 'Button1p', 'Led1p', 'Touch2p', 'Button2p', 'Led2p']
  .map((it) => PREFIX + it);

export default defineComponent({
  props: {
    section: { type: Object as PropType<ConfigSection>, required: true },
    entryStates: { type: Object as PropType<Record<string, EntryState>>, required: true },
    sectionState: { type: Object as PropType<SectionState>, required: true },
  },
  setup(props) {
    const { t } = useI18n();
    const has = (path: string) => props.section.entries.some((entry) => entry.path === path);

    // 触屏 / 按键 / 灯光三个开关排在同一行，文案复用现有词条
    const renderSideGroup = (suffix: '1p' | '2p') => (
      <div class="flex gap-2 items-start">
        <div class={ENTRY_LABEL_CLASS}>{suffix === '1p' ? '1P' : '2P'}</div>
        <div class="flex gap-4 h-42px items-center">
          {(['Touch', 'Button', 'Led'] as const).map((group) => {
            const path = `${PREFIX}${group}${suffix}`;
            const state = props.entryStates[path];
            if (!state) return null;
            return (
              <CheckBox key={path} v-model:value={state.value}>
                {state.value ? t('mod.enable') : t('mod.disable')}
                {t(`mod.mmlIo.${group}`)}
              </CheckBox>
            );
          })}
        </div>
      </div>
    );

    const renderEntries = (include: (path: string) => boolean) =>
      props.section.entries
        .filter((entry) => include(entry.path))
        .map((entry) => {
          const state = props.entryStates[entry.path];
          return state ? <ConfigEntry key={entry.path} entry={entry} entryState={state} /> : null;
        });

    return () => (
      <div class={['flex flex-col gap-2', ENTRY_GROUP_PADDING]}>
        <div class="grid grid-cols-1 min-[1300px]:grid-cols-2 gap-y-12px">
          {has(PREFIX + 'Touch1p') && renderSideGroup('1p')}
          {has(PREFIX + 'Touch2p') && renderSideGroup('2p')}
        </div>
        {renderEntries((path) => !knownPaths.includes(path))}
      </div>
    );
  },
});
