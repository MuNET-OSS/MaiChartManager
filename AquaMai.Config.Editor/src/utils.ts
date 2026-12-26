import { capitalCase } from 'change-case';
import { parse as parseYaml } from 'yaml';
import { modComments } from './modComments';
import type { ConfigObjectValue, ConfigSort, ConfigValue } from './types';

const isRecord = (value: unknown): value is Record<string, unknown> =>
  typeof value === 'object' && value !== null && !Array.isArray(value);

const isStringArray = (value: unknown): value is string[] =>
  Array.isArray(value) && value.every((item) => typeof item === 'string');

export const normalizeConfigSort = (value: unknown): ConfigSort | null => {
  if (!isRecord(value)) {
    return null;
  }

  const result: ConfigSort = {};
  for (const [key, entryValue] of Object.entries(value)) {
    if (isStringArray(entryValue)) {
      result[key] = entryValue;
    }
  }
  return result;
};

export const parseConfigSort = (yamlText: string | null): ConfigSort | null => {
  if (!yamlText) {
    return null;
  }
  return normalizeConfigSort(parseYaml(yamlText));
};

/**
 * 配置项的显示名：中文界面优先用 [ConfigEntry] 自带的 zh 名称，其它语言用字段名的 CapitalCase。
 * 抽取成独立组件时这里丢过 locale 判断，结果英文界面会显示中文名。
 */
export const getNameForPath = (
  path: string,
  name: string,
  nameBuiltin: string | null | undefined,
  locale: string,
) => {
  void path;
  if (locale.startsWith('zh')) {
    return nameBuiltin || capitalCase(name);
  }
  return capitalCase(name);
};

export const getBigSectionName = (originalKey: string, locale: string) => {
  if (locale.startsWith('zh')) {
    return originalKey;
  }
  return modComments.sectionNameEn[originalKey] || originalKey;
};

// 兼容 Vue 3 reactive Proxy（structuredClone 对 Proxy 会抛 DataCloneError）
export const cloneConfigValue = <T extends ConfigValue>(value: T): T => {
  if (Array.isArray(value)) {
    return value.map((item) => cloneConfigValue(item)) as T;
  }
  if (value !== null && typeof value === 'object') {
    const result: ConfigObjectValue = {};
    for (const [k, v] of Object.entries(value)) {
      result[k] = cloneConfigValue(v);
    }
    return result as T;
  }
  return value;
};

export const areConfigValuesEqual = (a: ConfigValue, b: ConfigValue): boolean => {
  if (a === b) {
    return true;
  }
  if (Array.isArray(a) && Array.isArray(b)) {
    if (a.length !== b.length) {
      return false;
    }
    return a.every((item, index) => areConfigValuesEqual(item, b[index] ?? null));
  }
  if (a !== null && b !== null && typeof a === 'object' && typeof b === 'object' && !Array.isArray(a) && !Array.isArray(b)) {
    const keysA = Object.keys(a);
    const keysB = Object.keys(b);
    if (keysA.length !== keysB.length) {
      return false;
    }
    return keysA.every((key) => Object.prototype.hasOwnProperty.call(b, key) && areConfigValuesEqual(a[key] ?? null, b[key] ?? null));
  }
  return false;
};

// 复刻 .NET JsonNamingPolicy.CamelCase 的连续大写缩写规则（如 URLValue → urlValue）
export const toJsonFieldName = (pascalName: string): string => {
  const isUpper = (char: string) => char !== char.toLowerCase() && char === char.toUpperCase();
  if (pascalName.length === 0 || !isUpper(pascalName[0]!)) {
    return pascalName;
  }
  const chars = pascalName.split('');
  for (let i = 0; i < chars.length; i += 1) {
    if (i === 1 && !isUpper(chars[i]!)) {
      break;
    }
    const hasNext = i + 1 < chars.length;
    if (i > 0 && hasNext && !isUpper(chars[i + 1]!)) {
      if (chars[i + 1] === ' ') {
        chars[i] = chars[i]!.toLowerCase();
      }
      break;
    }
    chars[i] = chars[i]!.toLowerCase();
  }
  return chars.join('');
};
