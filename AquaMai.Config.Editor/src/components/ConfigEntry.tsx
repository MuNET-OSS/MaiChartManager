import { Button, CheckBox, NumberInput, Select, TextInput } from '@munet/ui';
import { computed, defineComponent, type PropType } from 'vue';
import { useI18n } from 'vue-i18n';
import { ENTRY_LABEL_CLASS } from '../constants';
import { modComments } from '../modComments';
import type {
  ConfigEntry as ConfigEntryModel,
  ConfigObjectValue,
  ConfigScalarValue,
  ConfigValue,
  EntryState,
} from '../types';
import { KeyCodeID } from '../types/KeyCodeID';
import { KeyCodeName } from '../types/KeyCodeName';
import { VKCode } from '../types/VKCode';
import { areConfigValuesEqual, cloneConfigValue, getNameForPath, toJsonFieldName } from '../utils';
import { KeyCodeSelect } from './KeyCodeSelect';
import { ProblemsDisplay } from './ProblemsDisplay';

export function optionsIoKeyMap(t: (key: string) => string): { label: string; value: string }[] {
  return [
    { label: t('mod.ioKeyMap.disabled'), value: 'None' },
    { label: t('mod.ioKeyMap.select'), value: 'Select' },
    { label: t('mod.ioKeyMap.select1P'), value: 'Select1P' },
    { label: t('mod.ioKeyMap.select2P'), value: 'Select2P' },
    { label: t('mod.ioKeyMap.service'), value: 'Service' },
    { label: t('mod.ioKeyMap.test'), value: 'Test' },
    { label: `${t('mod.ioKeyMap.customFn')}1`, value: 'CustomFn1' },
    { label: `${t('mod.ioKeyMap.customFn')}2`, value: 'CustomFn2' },
    { label: `${t('mod.ioKeyMap.customFn')}3`, value: 'CustomFn3' },
    { label: `${t('mod.ioKeyMap.customFn')}4`, value: 'CustomFn4' },
  ];
}

export function optionsKeyCodeOrName(t: (key: string) => string): { label: string; value: string }[] {
  return Object.entries(KeyCodeName).map(([label, value]) => {
    if (label.startsWith('CustomFn')) {
      const suffix = label.slice('CustomFn'.length);
      return { label: `${t('mod.ioKeyMap.customFn')}${suffix}`, value };
    }
    return { label, value };
  });
}

export function optionsVKCode(t: (key: string) => string): { label: string; value: string }[] {
  return Object.entries(VKCode).map(([label, value]) => {
    if (label === 'None') {
      return { label: t('mod.disable'), value };
    }
    return { label, value };
  });
}

export function optionsSoundChannel(t: (key: string) => string): { label: string; value: string }[] {
  return [
    'None',
    'P1SpeakerLeft',
    'P1SpeakerRight',
    'P1HeadphoneLeft',
    'P1HeadphoneRight',
    'P2SpeakerLeft',
    'P2SpeakerRight',
    'P2HeadphoneLeft',
    'P2HeadphoneRight',
  ].map((channel) => ({
    label: t(`mod.soundChannel.${channel}`),
    value: channel,
  }));
}

export function optionsDisplayOrientation(t: (key: string) => string): { label: string; value: string }[] {
  return [
    'None',
    'Portrait',
    'LandscapeFlipped',
    'PortraitFlipped',
  ].map((orientation) => ({
    label: t(`mod.displayOrientation.${orientation}`),
    value: orientation,
  }));
}

export function formatConfigEntryValue(
  entry: ConfigEntryModel,
  value: ConfigValue,
  t: (key: string) => string,
  locale = 'zh',
): string {
  if (value === null || value === undefined) {
    return '-';
  }

  if (Array.isArray(value)) {
    if (value.length === 0) {
      return '';
    }
    const element = entry.arrayElement;
    if (element?.fields?.length) {
      return value
        .map((item) => {
          if (item === null || typeof item !== 'object' || Array.isArray(item)) {
            return String(item ?? '');
          }
          const obj = item as ConfigObjectValue;
          const parts: string[] = [];
          for (const field of element.fields!) {
            const fieldKey = toJsonFieldName(field.name);
            const rawVal = obj[fieldKey] ?? null;
            if (rawVal === '' || rawVal === null || rawVal === undefined) {
              continue;
            }
            const label = getNameForPath(field.path, field.name, field.attribute.comment.nameZh, locale);
            parts.push(`${label}: ${formatConfigEntryValue(field, rawVal, t, locale)}`);
          }
          return parts.length > 0 ? parts.join(', ') : '-';
        })
        .join('\n');
    }
    const scalarEntry: ConfigEntryModel = element
      ? { ...entry, fieldType: element.fieldType, arrayElement: null }
      : entry;
    return value.map((item) => formatConfigEntryValue(scalarEntry, item, t, locale)).join(', ');
  }

  const stringValue = String(value);
  const choices = modComments.options[entry.path];
  if (choices) {
    return choices.find((item) => item.value === stringValue)?.label ?? stringValue;
  }

  switch (entry.fieldType) {
    case 'System.Boolean':
      return value ? t('mod.on') : t('mod.off');
    case 'AquaMai.Config.Types.KeyCodeOrName':
      return optionsKeyCodeOrName(t).find((item) => item.value === stringValue)?.label ?? stringValue;
    case 'AquaMai.Config.Types.KeyCodeID':
      return Object.entries(KeyCodeID).find(([, itemValue]) => itemValue === stringValue)?.[0] ?? stringValue;
    case 'AquaMai.Config.Types.IOKeyMap':
    case 'AquaMai.Config.Types.AdxKeyMap':
      return optionsIoKeyMap(t).find((item) => item.value === stringValue)?.label ?? stringValue;
    case 'AquaMai.Config.Types.VKCode':
      return optionsVKCode(t).find((item) => item.value === stringValue)?.label ?? stringValue;
    case 'AquaMai.Config.Types.SoundChannel':
      return optionsSoundChannel(t).find((item) => item.value === stringValue)?.label ?? stringValue;
    case 'AquaMai.Config.Types.DisplayOrientation':
      return optionsDisplayOrientation(t).find((item) => item.value === stringValue)?.label ?? stringValue;
    default:
      return stringValue;
  }
}

export const ConfigEntry = defineComponent({
  props: {
    entry: { type: Object as PropType<ConfigEntryModel>, required: true },
    entryState: { type: Object as PropType<EntryState>, required: true },
  },
  setup(props) {
    const { t, te, locale } = useI18n();
    const soundChannelOptions = optionsSoundChannel(t);

    const resolveComment = (entry: ConfigEntryModel) => {
      const localeKey = `mod.commentOverrides.${entry.path.replace(/\./g, '_')}`;
      if (te(localeKey)) {
        return t(localeKey);
      }
      if (locale.value.startsWith('zh')) {
        return entry.attribute.comment.commentZh;
      }
      return entry.attribute.comment.commentEn;
    };

    const comment = computed(() => resolveComment(props.entry));

    const renderScalarControl = (
      fieldType: string,
      path: string,
      getValue: () => ConfigScalarValue,
      setValue: (value: ConfigScalarValue) => void,
    ) => {
      const choices = modComments.options[path];
      if (choices) {
        return (
          <Select
            class="flex-1 min-w-0"
            value={typeof getValue() === 'string' || typeof getValue() === 'number' ? getValue() as string | number : undefined}
            onUpdate:value={(value: string | number | undefined) => setValue(value ?? '')}
            options={[...choices]}
          />
        );
      }

      const currentValue = getValue();
      switch (fieldType) {
        case 'System.Boolean':
          return (
            <CheckBox
              value={Boolean(currentValue)}
              onUpdate:value={(value: boolean) => setValue(value)}
            >
              {currentValue ? t('mod.on') : t('mod.off')}
            </CheckBox>
          );
        case 'System.String':
          return (
            <TextInput
              class="w-full flex-1 min-w-0"
              innerClass="h-42px!"
              value={String(currentValue ?? '')}
              onUpdate:value={(value: string) => setValue(value)}
              placeholder=""
            />
          );
        case 'System.Int32':
        case 'System.Int64':
          return (
            <NumberInput
              innerClass="h-42px!"
              value={typeof currentValue === 'number' ? currentValue : 0}
              onUpdate:value={(value: number | null) => setValue(value ?? 0)}
              decimal={0}
              step={1}
            />
          );
        case 'System.UInt32':
        case 'System.UInt64':
          return (
            <NumberInput
              innerClass="h-42px!"
              value={typeof currentValue === 'number' ? currentValue : 0}
              onUpdate:value={(value: number | null) => setValue(value ?? 0)}
              decimal={0}
              step={1}
              min={0}
            />
          );
        case 'System.Byte':
          return (
            <NumberInput
              innerClass="h-42px!"
              value={typeof currentValue === 'number' ? currentValue : 0}
              onUpdate:value={(value: number | null) => setValue(value ?? 0)}
              decimal={0}
              step={1}
              min={0}
              max={255}
            />
          );
        case 'System.UInt16':
          return (
            <NumberInput
              innerClass="h-42px!"
              value={typeof currentValue === 'number' ? currentValue : 0}
              onUpdate:value={(value: number | null) => setValue(value ?? 0)}
              decimal={0}
              step={1}
              min={0}
              max={65535}
            />
          );
        case 'System.Int16':
          return (
            <NumberInput
              innerClass="h-42px!"
              value={typeof currentValue === 'number' ? currentValue : 0}
              onUpdate:value={(value: number | null) => setValue(value ?? 0)}
              decimal={0}
              step={1}
              min={-32768}
              max={32767}
            />
          );
        case 'System.Double':
        case 'System.Single':
          return (
            <NumberInput
              innerClass="h-42px!"
              value={typeof currentValue === 'number' ? currentValue : 0}
              onUpdate:value={(value: number | null) => setValue(value ?? 0)}
              step={0.1}
              decimal={4}
            />
          );
        case 'AquaMai.Config.Types.KeyCodeOrName':
          return (
            <KeyCodeSelect
              value={currentValue}
              onUpdate:value={(value: ConfigScalarValue) => setValue(value)}
              options={optionsKeyCodeOrName(t)}
              kind="KeyCodeOrName"
            />
          );
        case 'AquaMai.Config.Types.KeyCodeID':
          return (
            <KeyCodeSelect
              value={currentValue}
              onUpdate:value={(value: ConfigScalarValue) => setValue(value)}
              options={Object.entries(KeyCodeID).map(([label, value]) => ({ label, value }))}
              kind="KeyCodeID"
            />
          );
        case 'AquaMai.Config.Types.IOKeyMap':
        case 'AquaMai.Config.Types.AdxKeyMap':
          return (
            <Select
              class="flex-1 min-w-0"
              value={typeof currentValue === 'string' ? currentValue : undefined}
              onUpdate:value={(value: string | undefined) => setValue(value ?? '')}
              options={optionsIoKeyMap(t)}
            />
          );
        case 'AquaMai.Config.Types.VKCode':
          return (
            <KeyCodeSelect
              value={currentValue}
              onUpdate:value={(value: ConfigScalarValue) => setValue(value)}
              options={optionsVKCode(t)}
              kind="VKCode"
            />
          );
        case 'AquaMai.Config.Types.SoundChannel':
          return (
            <Select
              class="flex-1 min-w-0"
              value={typeof currentValue === 'string' ? currentValue : undefined}
              onUpdate:value={(value: string | undefined) => setValue(value ?? '')}
              options={soundChannelOptions}
            />
          );
        case 'AquaMai.Config.Types.DisplayOrientation':
          return (
            <Select
              class="flex-1 min-w-0"
              value={typeof currentValue === 'string' ? currentValue : undefined}
              onUpdate:value={(value: string | undefined) => setValue(value ?? '')}
              options={optionsDisplayOrientation(t)}
            />
          );
        default:
          return t('mod.unsupportedType', { type: fieldType });
      }
    };

    const renderArrayEditor = () => {
      const element = props.entry.arrayElement!;
      const items = Array.isArray(props.entryState.value) ? props.entryState.value : [];

      const updateItems = (next: ConfigValue[]) => {
        props.entryState.value = next;
        props.entryState.isDefault = areConfigValuesEqual(next, props.entryState.defaultValue);
      };

      const addItem = () => {
        const next = items.map((item) => cloneConfigValue(item));
        next.push(cloneConfigValue(element.defaultValue));
        updateItems(next);
      };

      const removeItem = (index: number) => {
        const next = items.filter((_, i) => i !== index).map((item) => cloneConfigValue(item));
        updateItems(next);
      };

      const moveItem = (index: number, delta: -1 | 1) => {
        const target = index + delta;
        if (target < 0 || target >= items.length) {
          return;
        }
        const next = items.map((item) => cloneConfigValue(item));
        const temp = next[index]!;
        next[index] = next[target]!;
        next[target] = temp;
        updateItems(next);
      };

      const renderItemActions = (index: number, vertical: boolean) => (
        <div class={['flex gap-1 shrink-0', vertical ? 'flex-col' : 'flex-row items-center']}>
          <Button
            class="w-32px h-32px p-0!"
            disabled={index === 0}
            title={t('mod.array.moveUp')}
            onClick={() => moveItem(index, -1)}
          >
            <span class="i-material-symbols:arrow-upward-rounded text-base" />
          </Button>
          <Button
            class="w-32px h-32px p-0!"
            disabled={index === items.length - 1}
            title={t('mod.array.moveDown')}
            onClick={() => moveItem(index, 1)}
          >
            <span class="i-material-symbols:arrow-downward-rounded text-base" />
          </Button>
          <Button
            class="w-32px h-32px p-0!"
            title={t('mod.array.remove')}
            onClick={() => removeItem(index)}
          >
            <span class="i-material-symbols:delete-outline-rounded text-base" />
          </Button>
        </div>
      );

      if (element.fields?.length) {
        const defaultObj = (element.defaultValue && typeof element.defaultValue === 'object' && !Array.isArray(element.defaultValue))
          ? element.defaultValue as ConfigObjectValue
          : {};

        return (
          <div class="flex flex-col gap-2 w-full">
            {items.map((rawItem, index) => {
              const itemObj: ConfigObjectValue = (rawItem && typeof rawItem === 'object' && !Array.isArray(rawItem))
                ? rawItem as ConfigObjectValue
                : {};

              const updateField = (fieldKey: string, value: ConfigScalarValue) => {
                const next = items.map((it) => cloneConfigValue(it));
                const nextObj: ConfigObjectValue = (next[index] && typeof next[index] === 'object' && !Array.isArray(next[index]))
                  ? next[index] as ConfigObjectValue
                  : cloneConfigValue(defaultObj);
                nextObj[fieldKey] = value;
                next[index] = nextObj;
                updateItems(next);
              };

              return (
                <div
                  key={index}
                  class="flex gap-2 items-start p-2.5 rd border-1 border-solid border-neutral-500/25"
                >
                  <div class="flex flex-col gap-2 flex-1 min-w-0">
                    {element.fields!.map((field) => {
                      const fieldKey = toJsonFieldName(field.name);
                      const fieldComment = resolveComment(field);
                      return (
                        <div key={field.path} class="flex gap-2 items-start" title={field.path}>
                          <div class="w-6em shrink-0 leading-42px text-sm">
                            {getNameForPath(field.path, field.name, field.attribute.comment.nameZh, locale.value)}
                          </div>
                          <div class="flex flex-col gap-1 flex-1 min-w-0">
                            <div class="flex gap-2 min-h-42px items-center">
                              {renderScalarControl(
                                field.fieldType,
                                field.path,
                                () => (itemObj[fieldKey] ?? defaultObj[fieldKey] ?? null) as ConfigScalarValue,
                                (value) => updateField(fieldKey, value),
                              )}
                            </div>
                            {fieldComment && <div class="text-xs op-70 ws-pre-line">{fieldComment}</div>}
                          </div>
                        </div>
                      );
                    })}
                  </div>
                  {renderItemActions(index, true)}
                </div>
              );
            })}
            <div>
              <Button onClick={addItem}>
                <span class="i-material-symbols:add-rounded text-base mr-1" />
                {t('mod.array.add')}
              </Button>
            </div>
          </div>
        );
      }

      return (
        <div class="flex flex-col gap-2 w-full">
          {items.map((rawItem, index) => (
            <div key={index} class="flex gap-1.5 items-center w-full">
              <div class="flex-1 min-w-0 flex items-center min-h-42px">
                {renderScalarControl(
                  element.fieldType,
                  props.entry.path,
                  () => (rawItem ?? null) as ConfigScalarValue,
                  (value) => {
                    const next = items.map((it) => cloneConfigValue(it));
                    next[index] = value;
                    updateItems(next);
                  },
                )}
              </div>
              {renderItemActions(index, false)}
            </div>
          ))}
          <div>
            <Button onClick={addItem}>
              <span class="i-material-symbols:add-rounded text-base mr-1" />
              {t('mod.array.add')}
            </Button>
          </div>
        </div>
      );
    };

    return () => (
      <div class="flex gap-2 items-start" title={props.entry.path}>
        <div class={ENTRY_LABEL_CLASS}>
          {getNameForPath(props.entry.path, props.entry.name, props.entry.attribute.comment.nameZh, locale.value)}
        </div>
        <div class="flex flex-col gap-2 w-full ws-pre-line min-w-0">
          {props.entry.arrayElement ? (
            renderArrayEditor()
          ) : (
            <div class="flex gap-2 h-42px items-center">
              {renderScalarControl(
                props.entry.fieldType,
                props.entry.path,
                () => props.entryState.value as ConfigScalarValue,
                (value) => {
                  props.entryState.value = value;
                },
              )}
              {modComments.shouldEnableOptions[props.entry.path] && !props.entryState.value && (
                <ProblemsDisplay problems={[t('mod.needEnableOption')]} />
              )}
            </div>
          )}
          <div class="text-sm op-80">{comment.value}</div>
        </div>
      </div>
    );
  },
});
