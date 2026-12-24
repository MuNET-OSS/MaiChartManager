import { CheckBox, TransitionVertical } from '@munet/ui';
import type { AquaMaiConfigSection, EntryState, SectionState } from '@aquamai/config-editor';
import { ENTRY_GROUP_PADDING, ENTRY_LABEL_CLASS } from '@aquamai/config-editor';
import { computed, defineComponent, type PropType } from 'vue';
import { useI18n } from 'vue-i18n';
import { version } from '@/store/refs';
import {
  isFullscreenOptimizationsDisabled,
  toggleFullscreenOptimizationsDisabled,
} from '../../fullscreenOptimizations';

// 仅在 MCM 中提供 Windows 兼容性标记开关，挂在 bottom 槽位紧跟在 ExclusiveFullscreen 下方，
// 与 @aquamai/config-editor 的 top 预设条共存且不覆盖配置项。
export const panelPosition = 'bottom';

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
      && props.entryStates['GameSystem.Window.ExclusiveFullscreen']?.value === true,
    );

    const disabledModel = computed({
      get: () => isFullscreenOptimizationsDisabled.value,
      set: (value: boolean) => {
        toggleFullscreenOptimizationsDisabled(value, t('mod.fullscreenOptimizations.setFailed'));
      },
    });

    return () => (
      <TransitionVertical>
        {showToggle.value && (
          <div class={['flex gap-2 items-start', ENTRY_GROUP_PADDING]}>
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
    );
  },
});
