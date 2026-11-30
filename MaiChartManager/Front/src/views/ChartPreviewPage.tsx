import { defineComponent, onUnmounted } from "vue";
import { installUnityClock } from './ChartSplit/unityClock';
import { createUnityControls } from './ChartSplit/unityControls';
import { tellEditor, type PreviewWindow } from './ChartSplit/embed';
import UnityWebgl from "unity-webgl";
import dataUrl from './Charts/MusicEdit/majdata-wasm/Build.bin?url';
import frameworkUrl from './Charts/MusicEdit/majdata-wasm/Build.framework.js?url';
import codeUrl from './Charts/MusicEdit/majdata-wasm/Build.wasm?url';
import loaderUrl from './Charts/MusicEdit/majdata-wasm/Build.loader.js?url';
import UnityVue from 'unity-webgl/vue';
import { getUrl } from "@/client/api";
import { useRoute } from 'vue-router';
import { useTitle } from '@vueuse/core';
import { locale, t } from '@/locales';
import { splitText } from './ChartSplit/labels';

export default defineComponent({
  setup() {
    const route = useRoute();
    useTitle(t('music.edit.previewChart'));
    const assetDir = route.query.assetDir as string ?? '';
    const songId = route.query.songId as string ?? '';
    const level = route.query.level as string ?? '';
    const side = route.query.side === 'L' || route.query.side === 'R' ? route.query.side : undefined;

    const embedded = route.query.embed === 'split' && window.parent !== window && window.parent.origin === location.origin;
    const host = window as PreviewWindow;
    if (embedded && location.hostname === 'mcm.invalid' && !globalThis.backendUrl) {
      globalThis.backendUrl = (parent as Window & {backendUrl?:string}).backendUrl;
    }
    const audioId = embedded && /^\d+$/.test(String(route.query.audioId)) ? String(route.query.audioId) : songId;
    let lastPlaying = false;
    const disposeClock = embedded ? installUnityClock(Number(route.query.duration), state => {
      lastPlaying = state.playing; tellEditor({kind:'clock',state});
    }) : undefined;
    const onKey = (e:KeyboardEvent) => { if(e.code === 'KeyM' && !e.repeat && !e.ctrlKey && !e.metaKey && !e.altKey) { e.preventDefault(); tellEditor({kind:'mark'}); } };
    const onPointer = () => { if (!lastPlaying) tellEditor({kind:'position-unknown'}); };
    if (embedded) { window.addEventListener('keydown', onKey, true); window.addEventListener('pointerdown', onPointer, true); }
    onUnmounted(() => { disposeClock?.(); delete host.mcmSplitActions; window.removeEventListener('keydown',onKey,true); window.removeEventListener('pointerdown',onPointer,true); });
    const unityContext = new UnityWebgl({
      dataUrl,
      frameworkUrl,
      loaderUrl,
      codeUrl,
    });

    unityContext.on("mounted", () => {
      setTimeout(() => {
        const chartUrl = new URL(getUrl(`ChartPreviewApi/${assetDir}/${songId}/${level}`));
        if (side) chartUrl.searchParams.set('side', side);
        unityContext.send("HandleJSMessages", "ReceiveMessage", [
          chartUrl.toString(),
          getUrl(`GetMusicWavApi/${assetDir}/${audioId}`),
          getUrl(`GetJacketApi/${assetDir}/${songId}`),
          '',
          'lv0'
        ].join('\n'));
        if (embedded) { host.mcmSplitActions = createUnityControls((o:string,m:string,v?:number)=>unityContext.sendMessage(o,m,v)); tellEditor({kind:'ready'}); }
      }, 500);
    });

    return () => (
      <div style={{ width: '100vw', height: '100vh', display: 'flex', flexDirection: 'column' }}>
        {route.query.canSplit === '1' && !side && <button style={{padding:'0.4rem',flex:'none'}} onClick={() => {
          // 整页切换，让 Unity 的音频系统先随旧文档退出，绝不与编辑器并行播放。
          history.replaceState(history.state, '', `#/chart-split?${new URLSearchParams({assetDir,songId,level})}`);
          location.reload();
        }}>{splitText(locale.value).title}</button>}
        <div style={{flex:1,minHeight:0}}><UnityVue unity={unityContext} height="100%" width="100%" /></div>
      </div>
    );
  },
});
