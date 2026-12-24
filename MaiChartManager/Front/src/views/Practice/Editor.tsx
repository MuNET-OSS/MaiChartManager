import {computed, defineComponent, onMounted, onUnmounted, reactive, ref, shallowRef, watch, type PropType} from 'vue';
import {useElementSize} from '@vueuse/core';
import {createPractice, getPracticeAudio, getPracticeChart} from '@/client/api';
import {t} from '@/locales';
import {ensureBackendUrl} from '@/utils/ensureBackendUrl';
import {addVersionList, genreList} from '@/store/refs';
import GenreInput from '@/components/GenreInput';
import {parseDraft} from './draft';
import {headFill, rollNotes, starPoints} from './rollNotes';
import {cutIssue, formatTime, timing, type Margins, type Timeline} from './timing';
import {installUnityClock} from './unityClock';
import {createUnityControls} from './unityControls';

type PracticeInfo = Timeline & {optName: string; baseTitle: string; audioId: number; genreId: number; addVersionId: number};
type Update = {stage: string; message?: string; optName?: string; ids?: number[]; part?: number};
type Send = (object: string, method: string, value?: number) => void;
const defaults: Margins = {preBeats: 2, postBeats: 2, fadeInBeats: 1, fadeOutBeats: 1};
const marginKeys = Object.keys(defaults) as (keyof Margins)[];

async function updates(response: Response, apply: (update: Update) => void) {
  if (!response.ok || !response.body) throw Error((await response.text()).slice(0, 600) || `HTTP ${response.status}`);
  const reader = response.body.getReader(), utf8 = new TextDecoder();
  let pending = '', latest: Update | undefined;
  function parse(line: string) {
    if (line.trim()) {
      latest = JSON.parse(line) as Update;
      apply(latest);
    }
  }
  try {
    while (true) {
      const {value, done} = await reader.read();
      pending += utf8.decode(value, {stream: !done});
      const lines = pending.split('\n');
      pending = lines.pop()!;
      lines.forEach(parse);
      if (done) { parse(pending); return latest; }
    }
  } finally { reader.releaseLock(); }
}

export default defineComponent({
  props: {
    assetDir: {type: String, required: true}, songId: {type: String, required: true}, level: {type: String, required: true},
    send: {type: Function as PropType<Send>, required: true}, ready: Boolean,
  },
  emits: {audioId: (_id: number) => true, preparing: (_active: boolean) => true, audition: (_active: boolean) => true, busy: (_active: boolean) => true},
  setup(props, {emit}) {
    const id = Number(props.songId), level = Number(props.level);
    const controls = createUnityControls(props.send);
    const info = shallowRef<PracticeInfo>(), audio = shallowRef<AudioBuffer>();
    const loading = ref(false), busy = ref(false), error = ref(''), progress = shallowRef<Update>();
    const uncertain = ref(false), generated = ref(false), position = ref(0), playing = ref(false), known = ref(true);
    const drag = ref<number>(), grid = ref(1), cuts = ref<number[]>([]), opt = ref(''), title = ref('');
    const genreId = ref<number>(), addVersionId = ref<number>();
    const margins = reactive({...defaults}), titles = reactive(new Map<string, string>()), auditioning = ref<string>();
    const fileInput = ref<HTMLInputElement>(), roll = ref<SVGSVGElement>();
    const {width} = useElementSize(roll);
    const clock = computed(() => info.value ? timing(info.value) : undefined);
    const symbols = computed(() => info.value ? rollNotes(info.value.notes) : []);
    const parts = computed(() => info.value ? [...cuts.value, info.value.endTick].map((end, i) => {
      const start = i === 0 ? 0 : cuts.value[i - 1], key = `${start}:${end}`;
      return {start, end, key, name: titles.get(key) ?? `${title.value.trim()} [${String(i + 1).padStart(2, '0')}]`,
        empty: !info.value?.notes.some(note => note.tick >= start && note.tick < end)};
    }) : []);
    const canGenerate = computed(() => !busy.value && !generated.value && !uncertain.value && cuts.value.length > 0 &&
      /^A(?!000)\d{3}$/.test(opt.value) && genreId.value !== undefined && addVersionId.value !== undefined && !!title.value.trim() && parts.value.every(p => !p.empty && !!p.name.trim() && p.name.length <= 128));
    const abort = new AbortController();
    let context: AudioContext | undefined, source: AudioBufferSourceNode | undefined, gain: GainNode | undefined;
    let stopObserving: (() => void) | undefined, auditionToken = 0;
    const showError = (reason: unknown) => {
      if (reason instanceof Response) {
        error.value = `HTTP ${reason.status}`;
        void reason.text().then(text => { if (text && !abort.signal.aborted) error.value = text.slice(0, 600); }).catch(() => {});
      } else error.value = reason instanceof Error ? reason.message : String(reason);
    };

    function stopAudition() {
      ++auditionToken;
      if (source) {
        source.onended = null;
        source.stop();
        source.disconnect();
        source = undefined;
      }
      gain?.disconnect(); gain = undefined;
      auditioning.value = undefined;
      emit('audition', false);
    }
    async function load() {
      if (loading.value) return;
      error.value = ''; loading.value = true; emit('preparing', true);
      try {
        await ensureBackendUrl();
        if (abort.signal.aborted) return;
        // 生成客户端将 Swagger 属性标为可选；成功响应由后端完整构造。
        const {data} = await getPracticeChart(props.assetDir, id, level, abort.signal);
        const chart = data as PracticeInfo;
        const wav = await getPracticeAudio(props.assetDir, chart.audioId, abort.signal);
        if (!wav.ok) throw Error(`WAV: HTTP ${wav.status}`);
        const bytes = await wav.arrayBuffer();
        if (abort.signal.aborted) return;
        context ??= new AudioContext();
        const decoded = await context.decodeAudioData(bytes);
        if (abort.signal.aborted) return;
        // 只跟踪原播放器的整曲音源，试听开始前先停止原播放器。
        stopObserving?.();
        stopObserving = installUnityClock(decoded.duration, state => {
          if (state.playing && auditioning.value) stopAudition();
          // 观察器的初始空闲通知不是一次 seek。
          if (state.playing || playing.value || !known.value && state.time > 0) position.value = state.time;
          playing.value = state.playing;
          if (state.playing) known.value = true;
        });
        audio.value = decoded; info.value = chart; opt.value = chart.optName; title.value = chart.baseTitle;
        genreId.value = chart.genreId; addVersionId.value = chart.addVersionId;
        emit('audioId', chart.audioId);
      } catch (e) { if (!abort.signal.aborted) showError(e); }
      finally { loading.value = false; if (!abort.signal.aborted) emit('preparing', false); }
    }
    async function audition(part: typeof parts.value[number]) {
      if (!audio.value || !context || !clock.value || !props.ready) return;
      const wasPlaying = auditioning.value === part.key;
      stopAudition();
      if (wasPlaying) return;
      const w = clock.value.windowFor(part.start, part.end, audio.value.duration, margins);
      if (w.end <= w.start) return;
      const token = auditionToken;
      emit('audition', true);
      controls.stop();
      try {
        await context.resume();
        if (token !== auditionToken || abort.signal.aborted) return;
        const start = context.currentTime, length = w.end - w.start;
        const node = context.createBufferSource(), volume = context.createGain();
        node.buffer = audio.value; node.connect(volume); volume.connect(context.destination);
        volume.gain.setValueAtTime(w.fadeIn > 0 ? 0 : 1, start);
        if (w.fadeIn) volume.gain.linearRampToValueAtTime(1, start + w.fadeIn);
        if (w.fadeOut) {
          volume.gain.setValueAtTime(1, start + length - w.fadeOut);
          volume.gain.linearRampToValueAtTime(0, start + length);
        }
        source = node; gain = volume; auditioning.value = part.key; emit('audition', true);
        node.onended = () => {
          if (source !== node) return;
          node.disconnect(); volume.disconnect(); source = undefined; gain = undefined;
          auditioning.value = undefined; emit('audition', false);
        };
        node.start(start, w.start, length);
      } catch (e) { stopAudition(); showError(e); }
    }
    function seek(time: number, resume = false) {
      if (!props.ready || !audio.value || !Number.isFinite(time)) return;
      stopAudition();
      const seconds = Math.max(0, Math.min(audio.value.duration, time));
      controls.seek(seconds, resume);
      drag.value = undefined; position.value = seconds; known.value = true;
    }
    function step(direction: number) {
      const c = clock.value;
      if (c) seek(c.atTick(Math.max(0, c.snap(c.atSecond(position.value), grid.value) + direction * c.quarter / grid.value)));
    }
    function mark() {
      if (!info.value || !clock.value || busy.value || auditioning.value || drag.value !== undefined) return;
      const tick = clock.value.snap(clock.value.atSecond(position.value), grid.value);
      if (!known.value || cutIssue(info.value, tick, cuts.value)) { error.value = t('practice.invalidCut'); return; }
      cuts.value = [...cuts.value, tick].sort((a,b) => a-b); error.value = '';
    }
    function keyboard(event: KeyboardEvent) {
      if (event.repeat || event.ctrlKey || event.metaKey || event.altKey || (event.target instanceof HTMLElement && event.target.closest('input,select,textarea,button,[contenteditable]'))) return;
      if (event.code === 'KeyM') mark();
      else if (event.code === 'ArrowLeft') step(-1);
      else if (event.code === 'ArrowRight') step(1);
      else return;
      event.preventDefault();
    }
    function nativePointer(event: PointerEvent) {
      if (!playing.value && event.target instanceof HTMLCanvasElement) known.value = false;
    }
    async function restore(file?: File) {
      if (!file || busy.value || !info.value) return;
      try {
        if (file.size > 128 * 1024) throw Error('File too large');
        const chart = info.value;
        const backup = parseDraft(JSON.parse(await file.text()), {assetDir: props.assetDir, songId: Number(props.songId),
          levelIndex: Number(props.level), resolution: chart.resolution, endTick: chart.endTick}, chart);
        cuts.value = backup.cuts; titles.clear();
        for (const key of marginKeys) margins[key] = backup[key];
        error.value = '';
      } catch { error.value = t('practice.invalidBackup'); }
      finally { if (fileInput.value) fileInput.value.value = ''; }
    }
    async function generate() {
      if (!canGenerate.value || !window.confirm(t('practice.confirm', {count: parts.value.length, opt: opt.value}))) return;
      stopAudition(); if (props.ready) controls.stop();
      busy.value = true; emit('busy', true); error.value = ''; progress.value = undefined;
      let accepted = false;
      try {
        const response = await createPractice(props.assetDir, id, level, {
          cuts: cuts.value, optName: opt.value, baseTitle: title.value.trim(), segmentTitles: parts.value.map(p => p.name.trim()),
          genreId: genreId.value, addVersionId: addVersionId.value, ...margins,
        });
        accepted = response.ok || response.status >= 500;
        const final = await updates(response, update => {
          progress.value = update;
          if (update.stage === 'done' || update.stage === 'published') generated.value = true;
        });
        if (!generated.value && final?.stage !== 'error') throw Error(t('practice.unknown'));
        if (generated.value && typeof BroadcastChannel !== 'undefined') {
          const channel = new BroadcastChannel('mcm-practice-library');
          channel.postMessage('generated'); channel.close();
        }
      } catch (e) { showError(e); if (!generated.value) uncertain.value = accepted || e instanceof TypeError || e instanceof Response && e.status >= 500; }
      finally { busy.value = false; emit('busy', false); }
    }
    watch([cuts, margins], stopAudition, {deep: true});
    onMounted(() => {
      void load();
      window.addEventListener('keydown', keyboard, true);
      window.addEventListener('pointerdown', nativePointer, true);
    });
    onUnmounted(() => {
      abort.abort(); stopAudition(); stopObserving?.(); void context?.close();
      window.removeEventListener('keydown', keyboard, true);
      window.removeEventListener('pointerdown', nativePointer, true);
    });

    function timeline() {
      const c = clock.value!, beat = c.quarter, cursor = c.atSecond(drag.value ?? position.value);
      const left = Math.max(0, cursor - 4 * beat), right = left + 12 * beat;
      const w = width.value || 800, x = (n: number) => (n - left) * w / (right - left), y = (lane: number) => lane * 16 + 8;
      const shown = symbols.value.filter(n => n.tick <= right && n.endTick >= left);
      return <svg ref={roll} class="w-full rounded bg-[#1b2932] cursor-crosshair" height="128" viewBox={`0 0 ${w} 128`} preserveAspectRatio="none" role="img" aria-label={t('practice.timeline')} onClick={e => {
        const r = (e.currentTarget as SVGSVGElement).getBoundingClientRect();
        if (r.width) seek(c.atTick(c.snap(left + (e.clientX - r.left) / r.width * (right - left), grid.value)));
      }}>
        {Array.from({length:13}, (_,i) => { const at=x((Math.ceil(left/beat)+i)*beat); return <line x1={at} x2={at} y1="0" y2="128" stroke="#405361"/>; })}
        {Array.from({length:7}, (_,i) => <line x1="0" x2={w} y1={(i+1)*16} y2={(i+1)*16} stroke="#31424e"/>)}
        {shown.map(n => n.moveTick != null && <g stroke="#55c9c2"><line x1={x(n.tick)} x2={x(n.moveTick)} y1={y(n.lane)} y2={y(n.lane)} stroke-opacity=".38" stroke-width="3"/><line x1={x(n.moveTick)} x2={x(n.endTick)} y1={y(n.lane)} y2={y(n.lane)} stroke-width="5"/></g>)}
        {shown.map(n => n.marker && <g transform={`translate(${x(n.tick)} ${y(n.lane)})`} fill={headFill[n.marker]}><title>{n.kind} · {n.lane+1}</title>{n.marker==='star' ? <polygon points={starPoints}/> : n.hold ? <rect width={Math.max(1,x(n.endTick)-x(n.tick))} y="-4" height="8" rx="3"/> : <circle r="4.2"/>}</g>)}
        {cuts.value.filter(n => n >= left && n <= right).map(n => <line x1={x(n)} x2={x(n)} y1="0" y2="128" stroke="#ffabdc" stroke-dasharray="4 3"/>)}
        <line x1={x(cursor)} x2={x(cursor)} y1="0" y2="128" stroke="white"/>
      </svg>;
    }
    const input = 'border border-gray-400/50 rounded px-2 py-1 bg-transparent';
    const button = `${input} disabled:opacity-50`;
    return () => <section class="px-4 pb-4 pt-2 overflow-auto max-h-[56vh]" style="font-variant-numeric:tabular-nums">
      {loading.value && <p role="status">{t('common.loading')}</p>}
      {error.value && <p role="alert" class="text-red-600">{error.value}</p>}
      {!info.value && !loading.value && <button class={button} onClick={load}>{t('common.refresh')}</button>}
      {info.value && audio.value && <>
        <div class="flex flex-wrap items-center gap-3">
          <button class={button} disabled={!props.ready} onClick={() => { stopAudition(); controls.toggle(); }}>{t(playing.value ? 'practice.pause' : 'practice.play')}</button>
          <output>{formatTime(drag.value ?? position.value)} / {formatTime(audio.value.duration)}</output>
          <button class={button} disabled={busy.value} onClick={() => fileInput.value?.click()}>{t('practice.backup')}</button>
          <input hidden ref={fileInput} type="file" accept=".json" onChange={e => void restore((e.target as HTMLInputElement).files?.[0])}/>
        </div>
        <input type="range" class="w-full my-2" min="0" max={audio.value.duration} step="0.001" disabled={!props.ready} value={drag.value ?? position.value} aria-label={t('practice.timeline')} onInput={e => drag.value = (e.target as HTMLInputElement).valueAsNumber} onChange={e => seek((e.target as HTMLInputElement).valueAsNumber, playing.value)} onPointercancel={() => drag.value = undefined}/>
        {timeline()}
        <div class="flex items-center gap-2 flex-wrap">
          <label>{t('practice.grid')} <select class={input} value={grid.value} onChange={e => grid.value = Number((e.target as HTMLSelectElement).value)}>{[1,2,4].map(n => <option value={n}>{n===1?'1':`1/${n}`}</option>)}</select></label>
          <button class={button} aria-label={t('practice.previousBeat')} onClick={() => step(-1)}>←</button><button class={button} aria-label={t('practice.nextBeat')} onClick={() => step(1)}>→</button>
          <button class={button} disabled={busy.value} onClick={mark}>{t('practice.mark')}</button>
          {cuts.value.map((tick,i) => <span key={tick}><button class={button} onClick={() => seek(clock.value!.atTick(tick))}>#{i+1} {formatTime(clock.value!.atTick(tick))}</button> <button class={button} disabled={busy.value} aria-label={t('common.delete')} onClick={() => cuts.value = cuts.value.filter(v => v !== tick)}>×</button></span>)}
        </div>
        <fieldset disabled={busy.value} class="mt-3 flex flex-wrap gap-3">
          <label>Opt <input class={`w-16 ${input}`} maxlength={4} value={opt.value} onInput={e => opt.value = (e.target as HTMLInputElement).value.toUpperCase()}/></label>
          <label class="min-w-48">{t('music.edit.genre')} <GenreInput options={genreList.value} value={genreId.value} onUpdate:value={value => genreId.value = value}/></label>
          <label class="min-w-48">{t('music.edit.versionCategory')} <GenreInput options={addVersionList.value} value={addVersionId.value} onUpdate:value={value => addVersionId.value = value}/></label>
          <label>{t('practice.base')} <input class={input} maxlength={100} v-model={title.value}/></label>
          {marginKeys.map(key => <label key={key}>{t(`practice.${key}`)} <input class={`w-16 ${input}`} type="number" min="0" max="32" step="0.25" value={margins[key]} onChange={e => { const el = e.target as HTMLInputElement; margins[key] = Math.min(32, Math.max(0, el.valueAsNumber || 0)); el.value = String(margins[key]); }}/></label>)}
        </fieldset>
        {parts.value.map(part => <div key={part.key} class="flex flex-wrap items-center gap-3 my-1">
          <input class={input} maxlength={128} disabled={busy.value} value={part.name} aria-label={t('practice.title')} onInput={e => { const name = (e.target as HTMLInputElement).value; titles.set(part.key, name); }}/>
          <span>{formatTime(clock.value!.atTick(part.start))} – {formatTime(clock.value!.atTick(part.end))}</span>
          <button class={button} disabled={!props.ready || busy.value || part.empty} onClick={() => void audition(part)}>{t(auditioning.value===part.key?'practice.stopAudition':'practice.listen')}</button>
          {part.empty && <em>{t('practice.empty')}</em>}
        </div>)}
        <button class="px-3 py-1 rounded bg-teal-700 text-white disabled:opacity-50" disabled={!canGenerate.value} onClick={generate}>{t('practice.create',{n:parts.value.length})}</button>
        {busy.value && <progress class="ml-2" aria-label={t('common.processing')} max={parts.value.length} value={progress.value?.stage==='encoding' ? Math.max(0,(progress.value.part ?? 1)-1) : undefined}/>}
        {progress.value && <span class={['ml-2', ['error', 'published'].includes(progress.value.stage) && 'text-red-600']} role={['error', 'published'].includes(progress.value.stage)?'alert':'status'}>{progress.value.message} {progress.value.optName} {progress.value.ids?.join('、')}</span>}
      </>}
    </section>;
  },
});
