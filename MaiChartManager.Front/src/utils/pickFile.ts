// 通用文件选择：用 <input type=file>，WebKitGTK / Chromium / 远程浏览器都支持，
// 替代 WebKitGTK 不支持的 window.showOpenFilePicker。
function openFilePicker(accept: string | undefined, multiple: boolean): Promise<File[]> {
  return new Promise(resolve => {
    const input = document.createElement('input');
    input.type = 'file';
    input.multiple = multiple;
    if (accept) input.accept = accept;
    input.style.display = 'none';
    document.body.appendChild(input);

    let settled = false;
    let focusTimer: ReturnType<typeof setTimeout> | undefined;
    const finish = (files: File[]) => {
      if (settled) return;
      settled = true;
      if (focusTimer !== undefined) clearTimeout(focusTimer);
      window.removeEventListener('focus', onFocus);
      input.remove();
      resolve(files);
    };
    // 取消时多数内核不触发 change；用 window focus 兜底判定取消
    const onFocus = () => {
      focusTimer = setTimeout(() => finish([]), 500);
    };

    input.addEventListener('change', () => finish(input.files ? Array.from(input.files) : []));
    input.addEventListener('cancel', () => finish([]));
    window.addEventListener('focus', onFocus, { once: true });
    input.click();
  });
}

export async function pickFile(accept?: string): Promise<File | null> {
  const files = await openFilePicker(accept, false);
  return files[0] ?? null;
}

export function pickFiles(accept?: string): Promise<File[]> {
  return openFilePicker(accept, true);
}
