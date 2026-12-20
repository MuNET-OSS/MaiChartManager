import { Api, type Request } from "@/client/apiGen";
import { Api as AquaMaiVersionConfigApi } from "@/client/aquaMaiVersionConfigApiGen";

declare global {
  // 必须用 var：只有 var 声明的全局变量才会出现在 typeof globalThis 上，
  // 用 const 的话 globalThis.backendUrl 取不到
  var backendUrl: string | undefined;
}
// 在 WebView2 环境中，域名是 mcm.invalid，backendUrl 会通过 PostWebMessageAsString 注入
// 在远程浏览器（export 模式）中，直接用相对路径（当前 origin）
export const isWebView = location.hostname === 'mcm.invalid';
// 本地桌面宿主：Windows WebView2(mcm.invalid) 或 Photino/本机浏览器(loopback)。
// 这些情况下后端在同机，文件/目录操作走后端原生对话框，而不是浏览器的 File System Access API
//（WebKitGTK 不支持后者）。远程浏览器（局域网 IP 访问 export 模式）则为 false。
export const isLocalHost = isWebView || ['127.0.0.1', 'localhost', '[::1]'].includes(location.hostname);
const getBaseUrl = () => globalThis.backendUrl ?? (isWebView ? undefined : '');

export const apiClient = new Api({
  baseUrl: getBaseUrl(),
  baseApiParams: {
    headers: {
      accept: 'application/json',
    },
  },
})

export default apiClient.maiChartManagerServlet

export const aquaMaiVersionConfig = new AquaMaiVersionConfigApi({
  baseUrl: 'https://aquamai-version-config.mumur.net',
  baseApiParams: {
    headers: {
      accept: 'application/json',
    },
  },
}).api

export const getUrl = (suffix: string) => {
  // 必须返回绝对地址：部分代码（如 fetchEventSource）内部会 new URL(getUrl(...))，
  // 相对地址在 WebKitGTK 上会抛 "The string did not match the expected pattern"。
  // WebView2 下 backendUrl 已注入为绝对地址；Photino/远程浏览器/export 下回退到当前 origin（同源）。
  const base = globalThis.backendUrl ?? location.origin;
  return `${base}/MaiChartManagerServlet/${suffix}`;
}

export const getPracticeChart = (assetDir: string, id: number, level: number, signal: AbortSignal) =>
  apiClient.maiChartManagerServlet.PracticeChart(encodeURIComponent(assetDir), id, level, {signal});

// 生成响应是 NDJSON；不指定 format，避免客户端先缓冲完整响应。
export const createPractice = (assetDir: string, id: number, level: number, request: Request) =>
  apiClient.maiChartManagerServlet.CreatePractice(encodeURIComponent(assetDir), id, level, request, {
    headers: {"X-MCM-Local-Action": "practice", accept: "application/x-ndjson"},
  });

export const getPracticeAudio = (assetDir: string, id: number, signal: AbortSignal) =>
  apiClient.maiChartManagerServlet.GetMusicWav(id, encodeURIComponent(assetDir), {signal, format: undefined});

// 是否运行在 Photino(WebKitGTK) 宿主。
// 不能仅用 isLocalHost && !isWebView：因为Export 模式下用本机浏览器访问 localhost 也满足该条件。
// Photino 暴露 window.external.sendMessage（见 PreviewChartButton），普通浏览器没有。
export const isPhotino =
  isLocalHost && !isWebView &&
  typeof (window as any).external?.sendMessage === 'function';
