import { KeyCodeID } from './types/KeyCodeID';
import { KeyCodeName } from './types/KeyCodeName';
import { VKCode } from './types/VKCode';

export type KeyBindingKind = 'KeyCodeID' | 'KeyCodeOrName' | 'VKCode';

/**
 * 浏览器 KeyboardEvent.code（物理扫描码）到 AquaMai KeyCodeID 的映射表。
 * 刻意不包含 Escape，因为 Escape 在录制态用于取消录制。
 */
export const CODE_TO_KEY_CODE_ID: Record<string, KeyCodeID> = {
  // 字母键
  KeyA: KeyCodeID.A,
  KeyB: KeyCodeID.B,
  KeyC: KeyCodeID.C,
  KeyD: KeyCodeID.D,
  KeyE: KeyCodeID.E,
  KeyF: KeyCodeID.F,
  KeyG: KeyCodeID.G,
  KeyH: KeyCodeID.H,
  KeyI: KeyCodeID.I,
  KeyJ: KeyCodeID.J,
  KeyK: KeyCodeID.K,
  KeyL: KeyCodeID.L,
  KeyM: KeyCodeID.M,
  KeyN: KeyCodeID.N,
  KeyO: KeyCodeID.O,
  KeyP: KeyCodeID.P,
  KeyQ: KeyCodeID.Q,
  KeyR: KeyCodeID.R,
  KeyS: KeyCodeID.S,
  KeyT: KeyCodeID.T,
  KeyU: KeyCodeID.U,
  KeyV: KeyCodeID.V,
  KeyW: KeyCodeID.W,
  KeyX: KeyCodeID.X,
  KeyY: KeyCodeID.Y,
  KeyZ: KeyCodeID.Z,

  // 主键盘数字键
  Digit0: KeyCodeID.Alpha0,
  Digit1: KeyCodeID.Alpha1,
  Digit2: KeyCodeID.Alpha2,
  Digit3: KeyCodeID.Alpha3,
  Digit4: KeyCodeID.Alpha4,
  Digit5: KeyCodeID.Alpha5,
  Digit6: KeyCodeID.Alpha6,
  Digit7: KeyCodeID.Alpha7,
  Digit8: KeyCodeID.Alpha8,
  Digit9: KeyCodeID.Alpha9,

  // 小键盘
  Numpad0: KeyCodeID.Keypad0,
  Numpad1: KeyCodeID.Keypad1,
  Numpad2: KeyCodeID.Keypad2,
  Numpad3: KeyCodeID.Keypad3,
  Numpad4: KeyCodeID.Keypad4,
  Numpad5: KeyCodeID.Keypad5,
  Numpad6: KeyCodeID.Keypad6,
  Numpad7: KeyCodeID.Keypad7,
  Numpad8: KeyCodeID.Keypad8,
  Numpad9: KeyCodeID.Keypad9,
  NumpadDecimal: KeyCodeID.KeypadPeriod,
  NumpadDivide: KeyCodeID.KeypadDivide,
  NumpadMultiply: KeyCodeID.KeypadMultiply,
  NumpadSubtract: KeyCodeID.KeypadMinus,
  NumpadAdd: KeyCodeID.KeypadPlus,
  NumpadEnter: KeyCodeID.KeypadEnter,
  NumpadEqual: KeyCodeID.KeypadEquals,

  // 功能键
  F1: KeyCodeID.F1,
  F2: KeyCodeID.F2,
  F3: KeyCodeID.F3,
  F4: KeyCodeID.F4,
  F5: KeyCodeID.F5,
  F6: KeyCodeID.F6,
  F7: KeyCodeID.F7,
  F8: KeyCodeID.F8,
  F9: KeyCodeID.F9,
  F10: KeyCodeID.F10,
  F11: KeyCodeID.F11,
  F12: KeyCodeID.F12,
  F13: KeyCodeID.F13,
  F14: KeyCodeID.F14,
  F15: KeyCodeID.F15,

  // 方向键
  ArrowUp: KeyCodeID.UpArrow,
  ArrowDown: KeyCodeID.DownArrow,
  ArrowLeft: KeyCodeID.LeftArrow,
  ArrowRight: KeyCodeID.RightArrow,

  // 编辑与控制键
  Backspace: KeyCodeID.Backspace,
  Tab: KeyCodeID.Tab,
  Enter: KeyCodeID.Return,
  Pause: KeyCodeID.Pause,
  Space: KeyCodeID.Space,
  Insert: KeyCodeID.Insert,
  Delete: KeyCodeID.Delete,
  Home: KeyCodeID.Home,
  End: KeyCodeID.End,
  PageUp: KeyCodeID.PageUp,
  PageDown: KeyCodeID.PageDown,

  // 锁定与系统键
  CapsLock: KeyCodeID.CapsLock,
  NumLock: KeyCodeID.Numlock,
  ScrollLock: KeyCodeID.ScrollLock,
  PrintScreen: KeyCodeID.Print,
  ContextMenu: KeyCodeID.Menu,
  Help: KeyCodeID.Help,

  // 符号键
  Comma: KeyCodeID.Comma,
  Period: KeyCodeID.Period,
  Slash: KeyCodeID.Slash,
  Semicolon: KeyCodeID.Semicolon,
  Quote: KeyCodeID.Quote,
  BracketLeft: KeyCodeID.LeftBracket,
  BracketRight: KeyCodeID.RightBracket,
  Backslash: KeyCodeID.Backslash,
  IntlBackslash: KeyCodeID.Backslash,
  Minus: KeyCodeID.Minus,
  Equal: KeyCodeID.Equals,
  Backquote: KeyCodeID.BackQuote,

  // 左右修饰键
  ShiftLeft: KeyCodeID.LeftShift,
  ShiftRight: KeyCodeID.RightShift,
  ControlLeft: KeyCodeID.LeftControl,
  ControlRight: KeyCodeID.RightControl,
  AltLeft: KeyCodeID.LeftAlt,
  AltRight: KeyCodeID.RightAlt,
  MetaLeft: KeyCodeID.LeftWindows,
  MetaRight: KeyCodeID.RightWindows,
};

const KEY_CODE_NAME_SET = new Set<string>(Object.values(KeyCodeName));
const VK_CODE_SET = new Set<string>(Object.values(VKCode));

export function mapKeyboardCode(code: string, kind: KeyBindingKind): string | null {
  if (kind === 'VKCode') {
    if (code === 'Enter' || code === 'NumpadEnter') {
      return VKCode.Enter;
    }
    const keyCodeId = CODE_TO_KEY_CODE_ID[code];
    return keyCodeId && VK_CODE_SET.has(keyCodeId) ? keyCodeId : null;
  }

  const keyCodeId = CODE_TO_KEY_CODE_ID[code];
  if (!keyCodeId) {
    return null;
  }
  if (kind === 'KeyCodeID') {
    return keyCodeId;
  }
  return KEY_CODE_NAME_SET.has(keyCodeId) ? keyCodeId : null;
}

export function formatUnsupportedKey(event: KeyboardEvent): string {
  if (event.code) {
    return event.code;
  }
  return event.key || '?';
}

export interface KeyRecordingSessionOptions {
  kind: KeyBindingKind;
  // 返回 true 表示继续录制（如顺次连录下一槽位），返回 false 表示结束会话
  onKey: (value: string) => boolean;
  onUnsupported: (event: KeyboardEvent) => void;
  onCancel: () => void;
}

interface ActiveKeyRecordingSession extends KeyRecordingSessionOptions {
  token: symbol;
}

let activeSession: ActiveKeyRecordingSession | null = null;
let sessionListenersAttached = false;
let keyListenersAttached = false;
// 记录已被 keydown 消费的物理键码，用来吞掉紧随其后的 repeat keydown 和 keyup，防止录制结束后误触发点击或热键
const swallowedKeyupCodes = new Set<string>();

function detachSessionListeners() {
  if (!sessionListenersAttached) {
    return;
  }
  window.removeEventListener('pointerdown', onPointerDown, true);
  sessionListenersAttached = false;
}

function maybeDetachKeyListeners() {
  if (!keyListenersAttached) {
    return;
  }
  if (!activeSession && swallowedKeyupCodes.size === 0) {
    window.removeEventListener('keydown', onKeyDown, true);
    window.removeEventListener('keyup', onKeyUp, true);
    window.removeEventListener('blur', onWindowBlur);
    keyListenersAttached = false;
  }
}

function ensureKeyListeners() {
  if (keyListenersAttached) {
    return;
  }
  window.addEventListener('keydown', onKeyDown, true);
  window.addEventListener('keyup', onKeyUp, true);
  window.addEventListener('blur', onWindowBlur);
  keyListenersAttached = true;
}

function endActiveSession(): ActiveKeyRecordingSession | null {
  const session = activeSession;
  activeSession = null;
  detachSessionListeners();
  maybeDetachKeyListeners();
  return session;
}

function handleCapturedKey(session: ActiveKeyRecordingSession, event: KeyboardEvent) {
  if (event.code === 'Escape') {
    endActiveSession();
    session.onCancel();
    return;
  }

  const mapped = mapKeyboardCode(event.code, session.kind);
  if (!mapped) {
    endActiveSession();
    session.onUnsupported(event);
    return;
  }

  const keepGoing = session.onKey(mapped);
  if (!keepGoing && activeSession?.token === session.token) {
    endActiveSession();
  }
}

function onKeyDown(event: KeyboardEvent) {
  const session = activeSession;
  if (!session) {
    if (event.code && swallowedKeyupCodes.has(event.code)) {
      if (event.repeat) {
        event.preventDefault();
        event.stopImmediatePropagation();
        return;
      }
      // 非重复的新按下说明此前可能丢失了 keyup，清理残留记录并放行
      swallowedKeyupCodes.delete(event.code);
      maybeDetachKeyListeners();
    }
    return;
  }
  event.preventDefault();
  event.stopImmediatePropagation();

  // 长按重复事件直接吞掉，避免顺次连录时连续跳过多个槽位
  if (event.repeat) {
    return;
  }

  if (event.code) {
    swallowedKeyupCodes.add(event.code);
    ensureKeyListeners();
  }
  handleCapturedKey(session, event);
}

function onKeyUp(event: KeyboardEvent) {
  if (event.code && swallowedKeyupCodes.has(event.code)) {
    swallowedKeyupCodes.delete(event.code);
    event.preventDefault();
    event.stopImmediatePropagation();
    maybeDetachKeyListeners();
    return;
  }

  const session = activeSession;
  // Windows 上 PrintScreen 经常只派发 keyup 而没有 keydown
  if (session && event.code === 'PrintScreen') {
    event.preventDefault();
    event.stopImmediatePropagation();
    handleCapturedKey(session, event);
  }
}

function onWindowBlur() {
  swallowedKeyupCodes.clear();
  const session = endActiveSession();
  session?.onCancel();
}

function onPointerDown(event: PointerEvent) {
  if (event.target instanceof Element && event.target.closest('[data-key-recorder-keep]')) {
    return;
  }
  const session = endActiveSession();
  session?.onCancel();
}

export function startKeyRecording(options: KeyRecordingSessionOptions): symbol {
  const previous = endActiveSession();
  previous?.onCancel();

  // 清除按钮焦点，避免后续按下 Space/Enter 在异常路径上触发点击
  if (document.activeElement instanceof HTMLElement) {
    document.activeElement.blur();
  }

  const token = Symbol('key-recording');
  activeSession = { ...options, token };

  window.addEventListener('pointerdown', onPointerDown, true);
  sessionListenersAttached = true;
  ensureKeyListeners();

  return token;
}

export function stopKeyRecording(token?: symbol) {
  if (!activeSession) {
    return;
  }
  if (token !== undefined && activeSession.token !== token) {
    return;
  }
  const session = endActiveSession();
  session?.onCancel();
}
