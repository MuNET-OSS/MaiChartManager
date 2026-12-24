import { defineComponent, onUnmounted, ref, type PropType } from 'vue';
import { addToast, Button, CheckBox } from '@munet/ui';
import { KeyCodeID } from '../../types/KeyCodeID';
import type { ConfigSection, EntryState, SectionState } from '../../types';
import { ConfigEntry } from '../../components/ConfigEntry';
import { KeyCodeSelect } from '../../components/KeyCodeSelect';
import { formatUnsupportedKey, startKeyRecording, stopKeyRecording } from '../../keyRecording';
import { useI18n } from 'vue-i18n';
import { ENTRY_GROUP_PADDING, ENTRY_LABEL_CLASS } from '../../constants';

const options = Object.entries(KeyCodeID).map(([key, value]) => ({label: key, value}))
const BUTTON_COUNT = 8;

export default defineComponent({
  props: {
    section: { type: Object as PropType<ConfigSection>, required: true },
    entryStates: {type: Object as PropType<Record<string, EntryState>>, required: true},
    sectionState: {type: Object as PropType<SectionState>, required: true},
  },
  setup(props) {
    const { t } = useI18n();
    const knownPaths = [
      ...new Array(BUTTON_COUNT).fill(0).flatMap((_, i) => [`GameSystem.KeyMap.Button${i + 1}_1P`, `GameSystem.KeyMap.Button${i + 1}_2P`]),
      'GameSystem.KeyMap.Select_1P', 'GameSystem.KeyMap.Select_2P',
      'GameSystem.KeyMap.Test', 'GameSystem.KeyMap.Service',
      'GameSystem.KeyMap.DisableIO4_1P', 'GameSystem.KeyMap.DisableIO4_2P', 'GameSystem.KeyMap.DisableIO4System',
    ];

    const sequenceState = ref<{ side: '1P' | '2P'; index: number } | null>(null);
    let sequenceToken: symbol | null = null;

    const clearSequence = () => {
      sequenceToken = null;
      sequenceState.value = null;
    };

    const toggleSequence = (side: '1P' | '2P') => {
      if (sequenceState.value?.side === side) {
        const token = sequenceToken;
        clearSequence();
        stopKeyRecording(token ?? undefined);
        return;
      }

      sequenceToken = startKeyRecording({
        kind: 'KeyCodeID',
        onKey(value) {
          const current = sequenceState.value;
          if (!current) {
            return false;
          }
          const entry = props.entryStates[`GameSystem.KeyMap.Button${current.index + 1}_${current.side}`];
          if (entry) {
            entry.value = value;
          }
          if (current.index + 1 < BUTTON_COUNT) {
            sequenceState.value = { side: current.side, index: current.index + 1 };
            return true;
          }
          clearSequence();
          return false;
        },
        onUnsupported(event) {
          clearSequence();
          addToast({
            type: 'warning',
            message: t('mod.keyRecord.unsupportedKey', { key: formatUnsupportedKey(event) }),
          });
        },
        onCancel() {
          clearSequence();
        },
      });
      // startKeyRecording 会同步触发旧会话的 onCancel（clearSequence），必须在启动后再写入新状态
      sequenceState.value = { side, index: 0 };
    };

    const isSlotRecording = (side: '1P' | '2P', index: number) =>
      sequenceState.value?.side === side && sequenceState.value.index === index;

    const renderSequenceButton = (side: '1P' | '2P') => {
      const active = sequenceState.value?.side === side;
      return (
        <div class="flex gap-2 items-center">
          <div class={ENTRY_LABEL_CLASS} />
          <div data-key-recorder-keep="true">
            <Button
              size="small"
              class={[
                'whitespace-nowrap',
                active && 'border-2! border-[var(--link-color)]! text-[var(--link-color)]!',
              ]}
              onClick={() => toggleSequence(side)}
            >
              {active ? (
                <>
                  <span class="i-material-symbols:stop-circle-outline-rounded text-base mr-1" />
                  {t('mod.keyRecord.stopSequence', {
                    current: (sequenceState.value?.index ?? 0) + 1,
                    total: BUTTON_COUNT,
                  })}
                </>
              ) : (
                <>
                  <span class="i-material-symbols:keyboard-outline-rounded text-base mr-1" />
                  {t(side === '1P' ? 'mod.keyRecord.sequence1P' : 'mod.keyRecord.sequence2P')}
                </>
              )}
            </Button>
          </div>
        </div>
      );
    };

    onUnmounted(() => {
      if (sequenceToken) {
        stopKeyRecording(sequenceToken);
      }
    });

    return () => <div class="flex flex-col gap-2">
      <div class="grid grid-cols-1 min-[500px]:grid-cols-2 gap-y-12px">
        <div class={["flex flex-col gap-2", ENTRY_GROUP_PADDING]}>
          {renderSequenceButton('1P')}
          {
            new Array(BUTTON_COUNT).fill(0).map((_, i) => <div key={i} class="flex gap-2 items-start">
              <div class={ENTRY_LABEL_CLASS}>{t('mod.keyMap.button1P', {index: i + 1})}</div>
              <KeyCodeSelect
                v-model:value={props.entryStates[`GameSystem.KeyMap.Button${i + 1}_1P`]!.value}
                options={options}
                kind="KeyCodeID"
                recording={isSlotRecording('1P', i)}
              />
            </div>)
          }
          <div class="flex gap-2 items-start">
            <div class={ENTRY_LABEL_CLASS}>{t('mod.keyMap.select1P')}</div>
            <KeyCodeSelect v-model:value={props.entryStates['GameSystem.KeyMap.Select_1P']!.value} options={options} kind="KeyCodeID" />
          </div>
          <div class="flex gap-2 items-start">
            <div class={ENTRY_LABEL_CLASS}>Test</div>
            <KeyCodeSelect v-model:value={props.entryStates['GameSystem.KeyMap.Test']!.value} options={options} kind="KeyCodeID" />
          </div>
        </div>
        <div class="flex flex-col gap-2">
          {renderSequenceButton('2P')}
          {
            new Array(BUTTON_COUNT).fill(0).map((_, i) => <div key={i} class="flex gap-2 items-start">
              <div class={ENTRY_LABEL_CLASS}>{t('mod.keyMap.button2P', {index: i + 1})}</div>
              <KeyCodeSelect
                v-model:value={props.entryStates[`GameSystem.KeyMap.Button${i + 1}_2P`]!.value}
                options={options}
                kind="KeyCodeID"
                recording={isSlotRecording('2P', i)}
              />
            </div>)
          }
          <div class="flex gap-2 items-start">
            <div class={ENTRY_LABEL_CLASS}>{t('mod.keyMap.select2P')}</div>
            <KeyCodeSelect v-model:value={props.entryStates['GameSystem.KeyMap.Select_2P']!.value} options={options} kind="KeyCodeID" />
          </div>
          <div class="flex gap-2 items-start">
            <div class={ENTRY_LABEL_CLASS}>Service</div>
            <KeyCodeSelect v-model:value={props.entryStates['GameSystem.KeyMap.Service']!.value} options={options} kind="KeyCodeID" />
          </div>
        </div>
      </div>
      <div class="flex flex-col gap-2 p-l-15">
        {props.section.entries?.some(it=>it.path === 'GameSystem.KeyMap.DisableIO4_1P') &&
          <div class="flex gap-2 items-start">
            <div class={ENTRY_LABEL_CLASS}>{t('mod.keyMap.disableIO4')}</div>
            <div class="flex flex-col gap-2 w-full ws-pre-line">
              <div class='flex gap-4 h-42px items-center'>
                  <CheckBox v-model:value={props.entryStates['GameSystem.KeyMap.DisableIO4_1P']!.value}>{props.entryStates['GameSystem.KeyMap.DisableIO4_1P']!.value ? t('mod.keyMap.disable1P') : t('mod.keyMap.enable1P')}</CheckBox>
                  <CheckBox v-model:value={props.entryStates['GameSystem.KeyMap.DisableIO4_2P']!.value}>{props.entryStates['GameSystem.KeyMap.DisableIO4_2P']!.value ? t('mod.keyMap.disable2P') : t('mod.keyMap.enable2P')}</CheckBox>
                  <CheckBox v-model:value={props.entryStates['GameSystem.KeyMap.DisableIO4System']!.value}>{props.entryStates['GameSystem.KeyMap.DisableIO4System']!.value ? t('mod.keyMap.disableSystem') : t('mod.keyMap.enableSystem')}</CheckBox>
              </div>
              <div class="text-sm op-80">{t('mod.keyMap.disableIO4Tip')}</div>
            </div>
          </div>}
        {props.section.entries?.filter(it => !knownPaths.includes(it.path!))
          .map((entry) => {
            const state = props.entryStates[entry.path];
            return state ? <ConfigEntry key={entry.path} entry={entry} entryState={state} /> : null;
          })}
      </div>
    </div>;
  }
})
