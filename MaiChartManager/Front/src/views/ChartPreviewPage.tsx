import { defineAsyncComponent, defineComponent, onUnmounted, ref } from "vue";
import UnityWebgl from "unity-webgl";
import dataUrl from './Charts/MusicEdit/majdata-wasm/Build.bin?url';
import frameworkUrl from './Charts/MusicEdit/majdata-wasm/Build.framework.js?url';
import codeUrl from './Charts/MusicEdit/majdata-wasm/Build.wasm?url';
import loaderUrl from './Charts/MusicEdit/majdata-wasm/Build.loader.js?url';
import UnityVue from 'unity-webgl/vue';
import { getUrl, isLocalHost } from "@/client/api";
import { ensureBackendUrl } from '@/utils/ensureBackendUrl';
import { useRoute } from 'vue-router';
import { useTitle } from '@vueuse/core';
import { t } from '@/locales';

const PracticeEditor = defineAsyncComponent(() => import('./Practice/Editor'));

export default defineComponent({
  setup() {
    const route = useRoute();
    useTitle(t('music.edit.previewChart'));
    const assetDir = route.query.assetDir as string ?? '';
    const songId = route.query.songId as string ?? '';
    const level = route.query.level as string ?? '';
    const side = route.query.side === 'L' || route.query.side === 'R' ? route.query.side : undefined;

    const unityContext = new UnityWebgl({
      dataUrl,
      frameworkUrl,
      loaderUrl,
      codeUrl,
    });

    const canPractice = isLocalHost && !side && /^[A-Z]\d{3}$/.test(assetDir) && /^\d+$/.test(songId) && Number(songId) > 0 && Number(songId) < 20000 && /^[0-4]$/.test(level);
    const ready = ref(false), editing = ref(false), preparing = ref(false), audition = ref(false), busy = ref(false);
    let audioId = Number(songId), timer: ReturnType<typeof setTimeout> | undefined, disposed = false;
    const send = (object: string, method: string, value?: number) => { unityContext.sendMessage(object, method, value); };
    function loadPreview() {
      const chartUrl = new URL(getUrl(`ChartPreviewApi/${assetDir}/${songId}/${level}`));
      if (side) chartUrl.searchParams.set('side', side);
      unityContext.sendMessage('HandleJSMessages', 'ReceiveMessage', [
        chartUrl.toString(), getUrl(`GetMusicWavApi/${assetDir}/${audioId}`),
        getUrl(`GetJacketApi/${assetDir}/${songId}`), getUrl(`GetPreviewMovieApi/${assetDir}/${songId}`), 'lv0',
      ].join('\n'));
    }
    unityContext.on('mounted', () => {
      timer = setTimeout(async () => {
        await ensureBackendUrl();
        if (!disposed) { loadPreview(); ready.value = true; }
      }, 500);
    });
    onUnmounted(() => { disposed = true; clearTimeout(timer); });

    return () => (
      <div style={{ width: '100vw', height: '100vh', display: 'flex', flexDirection: 'column' }}>
        {canPractice && <button class="self-start mx-4 my-2 rounded border border-gray-400/50 px-3 py-1" disabled={!ready.value || busy.value} onClick={() => {
          preparing.value = !editing.value;
          if (preparing.value) send('GameMain', 'OnStopButtonClick');
          editing.value = !editing.value;
        }}>{t(editing.value ? 'practice.back' : 'practice.open')}</button>}
        <div style={{ flex: 1, minHeight: 0 }} inert={preparing.value || audition.value || busy.value}>
          <UnityVue unity={unityContext} height="100%" width="100%" />
        </div>
        {editing.value && <PracticeEditor assetDir={assetDir} songId={songId} level={level} ready={ready.value} send={send}
          onAudioId={id => { if (audioId % 10000 !== id) { audioId = id; if (ready.value) loadPreview(); } }}
          onPreparing={active => preparing.value = active}
          onAudition={active => audition.value = active} onBusy={active => busy.value = active}/>}
      </div>
    );
  },
});
