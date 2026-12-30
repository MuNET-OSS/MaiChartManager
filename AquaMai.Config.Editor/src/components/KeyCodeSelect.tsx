import { addToast, Button, Select, type SelectOption } from '@munet/ui';
import { computed, defineComponent, onUnmounted, ref, type PropType } from 'vue';
import { useI18n } from 'vue-i18n';
import {
  formatUnsupportedKey,
  startKeyRecording,
  stopKeyRecording,
  type KeyBindingKind,
} from '../keyRecording';
import type { ConfigScalarValue } from '../types';

export const KeyCodeSelect = defineComponent({
  props: {
    value: { type: [String, Number, Boolean] as PropType<ConfigScalarValue>, default: undefined },
    options: { type: Array as PropType<SelectOption[]>, required: true },
    kind: { type: String as PropType<KeyBindingKind>, required: true },
    // 受控录制高亮态（例如 GameSystem.KeyMap 顺次连录时高亮当前槽位）
    recording: { type: Boolean, default: false },
    disabled: { type: Boolean, default: false },
  },
  emits: ['update:value'],
  setup(props, { emit }) {
    const { t } = useI18n();
    const selfRecording = ref(false);
    let sessionToken: symbol | null = null;

    const isRecording = computed(() => props.recording || selfRecording.value);
    const selectValue = computed(() =>
      typeof props.value === 'string' || typeof props.value === 'number' ? props.value : undefined,
    );

    const handleRecordClick = () => {
      if (props.disabled) {
        return;
      }
      if (props.recording) {
        stopKeyRecording();
        return;
      }
      if (selfRecording.value) {
        const token = sessionToken;
        sessionToken = null;
        selfRecording.value = false;
        stopKeyRecording(token ?? undefined);
        return;
      }

      sessionToken = startKeyRecording({
        kind: props.kind,
        onKey(mappedValue) {
          sessionToken = null;
          selfRecording.value = false;
          emit('update:value', mappedValue);
          return false;
        },
        onUnsupported(event) {
          sessionToken = null;
          selfRecording.value = false;
          addToast({
            type: 'warning',
            message: t('mod.keyRecord.unsupportedKey', { key: formatUnsupportedKey(event) }),
          });
        },
        onCancel() {
          sessionToken = null;
          selfRecording.value = false;
        },
      });
      selfRecording.value = true;
    };

    onUnmounted(() => {
      if (selfRecording.value && sessionToken) {
        stopKeyRecording(sessionToken);
      }
    });

    return () => (
      <div class="flex gap-1.5 items-center w-full">
        <Select
          class="flex-1 min-w-0"
          value={selectValue.value}
          onUpdate:value={(val: string | number | undefined) => emit('update:value', val)}
          options={props.options}
          disabled={props.disabled}
        />
        <div
          class="shrink-0"
          data-key-recorder-keep={isRecording.value ? 'true' : undefined}
        >
          <Button
            class={[
              'h-42px',
              isRecording.value
                ? 'border-2! border-[var(--link-color)]! text-[var(--link-color)]! px-3 whitespace-nowrap'
                : 'w-42px p-0!',
            ]}
            disabled={props.disabled}
            title={isRecording.value ? t('mod.keyRecord.pressKey') : t('mod.keyRecord.record')}
            onClick={handleRecordClick}
          >
            {isRecording.value ? (
              <>
                <span class="i-material-symbols:fiber-manual-record text-sm animate-pulse mr-1" />
                {t('mod.keyRecord.pressKey')}
              </>
            ) : (
              <span class="i-material-symbols:keyboard-outline-rounded text-lg" />
            )}
          </Button>
        </div>
      </div>
    );
  },
});
