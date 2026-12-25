import { CheckBox, TransitionVertical } from '@munet/ui';
import type { AquaMaiConfigSection, EntryState, SectionState } from '@aquamai/config-editor';
import { ConfigEntry, ENTRY_GROUP_PADDING, ENTRY_LABEL_CLASS } from '@aquamai/config-editor';
import { computed, defineComponent, Fragment, type PropType } from 'vue';
import { useI18n } from 'vue-i18n';
import { version } from '@/store/refs';
import {
  isFullscreenOptimizationsDisabled,
  toggleFullscreenOptimizationsDisabled,
} from '../../fullscreenOptimizations';

const EXCLUSIVE_FULLSCREEN_PATH = 'GameSystem.Window.ExclusiveFullscreen';

// 走默认 override 槽位以便把「禁用全屏优化」紧插在 ExclusiveFullscreen 下方（避免被新增的
// Orientation 等后续配置项隔开），同时保留 @aquamai/config-editor 的 top 预设条。
export default defineComponent({
  props: {
    section: { type: Object as PropType<AquaMaiConfigSection>, required: true },
    entryStates: { type: Object as PropType<Record<string, EntryState>>, required: true },
    sectionState: { type: Object as PropType<SectionState>, required: true },
  },
  setup(props) {
    const { t } = useI18n();

    const showToggle = computed(() =>
      version.value?.platform === 'Windows'
      && props.entryStates[EXCLUSIVE_FULLSCREEN_PATH]?.value === true,
    );

    const disabledModel = computed({
      get: () => isFullscreenOptimizationsDisabled.value,
      set: (value: boolean) => {
        toggleFullscreenOptimizationsDisabled(value, t('mod.fullscreenOptimizations.setFailed'));
      },
    });

    const visibleEntries = computed(() =>
      props.section.entries.filter((entry) => {
        const state = props.entryStates[entry.path];
        return !entry.attribute.hideWhenDefault || (state && !state.isDefault);
      }),
    );

    return () => (
      <div class={['flex flex-col gap-2', ENTRY_GROUP_PADDING]}>
        {visibleEntries.value.map((entry) => {
          const state = props.entryStates[entry.path];
          if (!state) {
            return null;
          }
          return (
            <Fragment key={entry.path}>
              <ConfigEntry entry={entry} entryState={state} />
              {entry.path === EXCLUSIVE_FULLSCREEN_PATH && (
                <TransitionVertical>
                  {showToggle.value && (
                    <div class="flex gap-2 items-start">
                      <div class={[ENTRY_LABEL_CLASS, 'text-right']}>
                        {t('mod.fullscreenOptimizations.label')}
                      </div>
                      <div class="flex flex-col gap-2 w-full ws-pre-line">
                        <div class="flex gap-2 h-42px items-center">
                          <CheckBox v-model:value={disabledModel.value}>
                            {disabledModel.value ? t('mod.on') : t('mod.off')}
                          </CheckBox>
                        </div>
                      </div>
                    </div>
                  )}
                </TransitionVertical>
              )}
            </Fragment>
          );
        })}
      </div>
    );
  },
});
