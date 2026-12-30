import api, { isPhotino } from '@/client/api';
import { openWindow } from '@/utils/openWindow';

export function openTouchTest(title: string) {
  if (isPhotino) {
    void api.OpenExternalUrl({ url: new URL('/touch-test/', location.origin).toString() });
    return;
  }
  openWindow({
    urlPath: '/touch-test/index.html',
    title,
    width: 1120,
    height: 820,
    maximized: true,
  });
}
