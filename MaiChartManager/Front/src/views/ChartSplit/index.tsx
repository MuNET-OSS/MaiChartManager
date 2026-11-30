import { computed, defineComponent, nextTick, onMounted, onUnmounted, reactive, ref, shallowRef, watch } from 'vue';
import { useRoute } from 'vue-router';
import { getUrl, isWebView } from '@/client/api';
import { locale } from '@/locales';
import { splitText } from './labels';
import { cutIssue, formatTime, timing, type Timeline, type Margins, type WindowSpec } from './timing';
import { SplitPlayer } from './player';
import { splitPreviewChannel, type PreviewNotice, type PreviewWindow } from './embed';
import { useElementSize } from '@vueuse/core';
import { headFill, rollNotes, starPoints } from './rollNotes';
import OutputPanel from './OutputPanel';
import {makeDraft,parseDraft,type DraftSource} from './draft';
import './style.css';

async function checked(url: string, init: RequestInit) {
  const r = await fetch(getUrl(url), init);
  if (!r.ok) throw Error((await r.text()).slice(0, 600) || `HTTP ${r.status}`);
  return r;
}
const message = (e: unknown) => e instanceof Error ? e.message : String(e);
export default defineComponent({setup() {
  const route = useRoute(), l = computed(() => splitText(locale.value));
  const asset = encodeURIComponent(String(route.query.assetDir ?? '')), song = String(route.query.songId ?? ''), level = String(route.query.level ?? '');
  const path = `${asset}/${encodeURIComponent(song)}/${encodeURIComponent(level)}`;
  const data = shallowRef<Timeline>(), duration = ref(0), time = ref(0), playing = ref(false), loading = ref(true), error = ref('');
  const frameEl = ref<HTMLIFrameElement>(), audioId = ref(song), nativeReady = ref(false), nativeView = ref(true), positionKnown = ref(true);
  const nativeActions = () => (frameEl.value?.contentWindow as PreviewWindow | null)?.mcmSplitActions;
  const frameUrl = computed(() => `#/chart-preview?${new URLSearchParams({assetDir:String(route.query.assetDir ?? ''),songId:song,level,embed:'split',audioId:audioId.value,duration:String(duration.value)})}`);
  const nativeLabel = computed(() => locale.value.startsWith('zh') ? '原版谱面预览' : 'Original chart preview');
  const nativeTip = computed(() => locale.value.startsWith('zh') ? '拖动下方长进度条，松开后原版播放器会跳到同一位置。播放时按 M 标记。' : 'Drag the long seek bar below and release to move the original player. Press M to mark.');
  const syncTip = computed(() => locale.value.startsWith('zh') ? '上方拖动后请播放一下以同步，或点下方时间线指定切点。' : 'Play once after scrubbing to sync, or select a cut on the timeline.');
  const cuts = ref<number[]>([]), division = ref(1), busy = ref(false), preview = ref<number | null>(null);
  const margins = reactive<Margins>({preBeats:2,postBeats:2,fadeInBeats:1,fadeOutBeats:1});
  const marginsKeys = Object.keys(margins) as (keyof Margins)[];
  const draftKey=`mcm.chartSplit.draft.v1:${path}`, restored=ref('');
  let draftSource:DraftSource|undefined;
  function saveDraft(){if(!draftSource)return;try{localStorage.setItem(draftKey,JSON.stringify(makeDraft(draftSource,cuts.value,margins)));}catch{/* storage is optional */}}
  watch([cuts,margins],saveDraft,{deep:true,flush:'sync'});
  async function restoreDraft(t:Timeline){
    const source={assetDir:String(route.query.assetDir),songId:Number(song),levelIndex:Number(level),resolution:t.resolution,endTick:t.endTick};
    const preset=route.query.preset;let json:unknown;
    try {
      if(preset!==undefined){
        if(typeof preset!=='string'||!/^[a-z0-9][a-z0-9-]{0,79}$/.test(preset))throw Error('切点备份名称无效。');
        const r=await fetch(`./split-presets/${preset}.json`,{signal:abort.signal,cache:'no-store'});
        if(!r.ok)throw Error('未找到切点备份。'); json=await r.json();
      }else{const raw=localStorage.getItem(draftKey);if(raw)json=JSON.parse(raw);}
      if(json){const v=parseDraft(json,source,t);if(abort.signal.aborted)return;cuts.value=v.cuts;for(const k of marginsKeys)margins[k]=v[k];restored.value=locale.value.startsWith('zh')?'已恢复切点配置':'Split settings restored';}
      draftSource=source;if(json)saveDraft();
    }catch(e){if(!abort.signal.aborted){error.value=message(e);draftSource=source;}}
  }
  const clock = computed(() => data.value && timing(data.value));
  const ticks = computed(() => [0,...cuts.value,data.value?.endTick ?? 0]);
  const sections = computed(() => ticks.value.slice(1).map((to,i) => ({from:ticks.value[i],to, empty: !data.value?.notes.some(n => n.tick >= ticks.value[i] && n.tick < to)})));
  const abort = new AbortController(); let ctx: AudioContext | undefined, player: SplitPlayer | undefined, frame = 0, attempt = 0;
  const update = () => { time.value = player?.position ?? 0; playing.value = !!player?.playing; if (!playing.value) preview.value = null; };
  const animate = () => {update(); if (playing.value) frame = requestAnimationFrame(animate);};
  const pause = () => { attempt++; cancelAnimationFrame(frame); player?.stop(); update(); };
  const scrub = ref<number | null>(null), seeking = ref(false);
  const shownTime = computed(() => scrub.value ?? time.value);
  let manualCursor = false, queuedSeek: number | null = null;
  async function seek(sec:number) {
    const target = Math.max(0, Math.min(duration.value, sec));
    if (!Number.isFinite(target)) return;
    if (!nativeView.value) { scrub.value=null; pause(); player?.seek(target); update(); positionKnown.value=true; return; }
    const actions=nativeActions();
    if (!actions?.seek) { scrub.value=null; error.value=syncTip.value; return; }
    scrub.value=queuedSeek=target;
    if (seeking.value) return;
    const resume = playing.value;
    seeking.value=true;
    try {
      while (queuedSeek !== null && !abort.signal.aborted && nativeView.value) {
        const requested:number=queuedSeek; queuedSeek=null;
        if (!await actions.seek(requested,resume)) throw Error(locale.value.startsWith('zh')?'原播放器未能定位，请稍后重试。':'The original preview could not seek.');
        time.value=requested; positionKnown.value=true; manualCursor=!resume; error.value='';
      }
    } catch(e) { error.value=message(e); }
    finally { seeking.value=false; scrub.value=null; }
  }
  function receive(e:MessageEvent) {
    if (!nativeView.value || e.origin !== location.origin || !frameEl.value || e.source !== frameEl.value.contentWindow || e.data?.channel !== splitPreviewChannel) return;
    const v = e.data as PreviewNotice;
    if (v.kind === 'mark') mark();
    if (v.kind === 'ready') nativeReady.value = true;
    if (v.kind === 'error') error.value = v.text;
    if (v.kind === 'position-unknown') { positionKnown.value=false; manualCursor=false; }
    if (v.kind === 'clock' && Number.isFinite(v.state.time)) {
      if (v.state.playing) { manualCursor = false; positionKnown.value=true; }
      if (!seeking.value && !manualCursor && (v.state.playing || playing.value)) time.value=Math.max(0,Math.min(duration.value,v.state.time));
      playing.value=v.state.playing;
    }
  }
  function returnToPreview() { pause(); manualCursor=false; time.value=0; positionKnown.value=true; nativeReady.value=false; nativeView.value=true; }

  async function play(w: WindowSpec, index: number | null = null) {
    if (!ctx || !player) return;
    // Segment audition renders the exported audio envelope, not a second simultaneous music track.
    // Stop and discard the native document before starting Web Audio (also stops all Unity hit sounds).
    if (nativeView.value) { nativeActions()?.stop?.(); nativeView.value=false; nativeReady.value=false; await nextTick(); }
    pause(); const token = attempt;
    try {await ctx.resume(); if (token !== attempt || abort.signal.aborted) return;
      player.play(w); preview.value = index; animate();
    } catch(e) {error.value = message(e);}
  }
  function toggle() {
    if (nativeView.value) nativeActions()?.toggle?.();
    else if (playing.value) pause();
    else returnToPreview();
  }
  const cursor = computed(() => clock.value?.atSecond(shownTime.value) ?? 0);
  function mark() {
    const c = clock.value, d = data.value; if (!player || !c || !d || busy.value || seeking.value || scrub.value !== null) return;
    if (nativeView.value && !positionKnown.value) {error.value=syncTip.value; return;}
    const tick = c.snap(c.atSecond(nativeView.value ? time.value : player.position),division.value), issue = cutIssue(d,tick,cuts.value);
    if (issue) {error.value = l.value[issue]; return;}
    cuts.value = [...cuts.value,tick].sort((a,b) => a-b); error.value = '';
  }
  function step(direction: number) {
    const c = clock.value; if (!c) return;
    const tick = c.snap(cursor.value,division.value) + direction*c.quarter/division.value;
    seek(c.atTick(Math.max(0, Math.round(tick))));
  }
  function keyboard(e: KeyboardEvent) {
    if (!player || e.repeat || e.ctrlKey || e.metaKey || e.altKey || (e.target instanceof HTMLElement && e.target.closest('input,select,textarea,[contenteditable=true]'))) return;
    if (e.code === 'KeyM') mark(); else if (e.code === 'ArrowLeft') step(-1); else if (e.code === 'ArrowRight') step(1); else if (e.code === 'Space' && !(e.target instanceof HTMLButtonElement)) toggle(); else return;
    e.preventDefault();
  }
  watch([cuts,margins], () => {if (preview.value !== null) pause();}, {deep:true});
  async function load() {
    loading.value = true; error.value = '';
    try {
      if (!asset || !/^\d+$/.test(song) || !/^[0-4]$/.test(level)) throw Error('Invalid chart selection');
      // 子窗口创建时 WebView2 的后端地址是异步送达的。
      for (let i = 0; isWebView && !globalThis.backendUrl && i < 100 && !abort.signal.aborted; i++) await new Promise(r => setTimeout(r,50));
      const opts = {signal:abort.signal};
      const d: Timeline & {audioId?: number} = await (await checked(`ChartSplitTimelineApi/${path}`,opts)).json();
      timing(d); audioId.value = String(d.audioId ?? song);
      const raw = await (await checked(`GetMusicWavApi/${asset}/${encodeURIComponent(d.audioId ?? song)}`,opts)).arrayBuffer();
      if (abort.signal.aborted) return;
      ctx ??= new AudioContext(); const buf = await ctx.decodeAudioData(raw); if (abort.signal.aborted) return;
      player = new SplitPlayer(ctx,buf); duration.value = buf.duration; await restoreDraft(d); if (!abort.signal.aborted) data.value = d;
    } catch(e) {if (!abort.signal.aborted) error.value = message(e);} finally {loading.value = false;}
  }
  onMounted(() => {document.title = l.value.title; window.addEventListener('keydown',keyboard); window.addEventListener('message',receive); void load();});
  onUnmounted(() => {abort.abort(); pause(); void ctx?.close(); window.removeEventListener('keydown',keyboard); window.removeEventListener('message',receive);});
  const glyphs = computed(() => rollNotes(data.value?.notes ?? []));
  const rollBox = ref<HTMLDivElement>();
  const {width: rollWidth} = useElementSize(rollBox);
  function roll() {
    const c = clock.value!;
    // SVG is displayed 160px high with 128 logical units. Match the X scale so stars stay regular.
    const viewWidth = rollWidth.value > 0 ? rollWidth.value*128/160 : 960;
    const width = c.quarter * 12, left = Math.max(0,cursor.value-width/3), right = left+width;
    const x = (tick:number) => (tick-left)/width*viewWidth;
    const y = (lane:number) => lane*16+8;
    const selected = preview.value === null ? undefined : sections.value[preview.value];
    const visible = glyphs.value.filter(n => n.tick <= right && n.endTick >= left && (!selected || (n.tick >= selected.from && n.tick < selected.to)));
    const lines = [];
    for (let n = Math.ceil(left/c.quarter); n*c.quarter <= right; n++) lines.push(<line x1={x(n*c.quarter)} x2={x(n*c.quarter)} y1="0" y2="128" stroke="#43596b"/>);
    return <div ref={rollBox}><svg viewBox={`0 0 ${viewWidth} 128`} preserveAspectRatio="none" role="img" aria-label={l.value.notes} onClick={e => {
      const rect = (e.currentTarget as SVGSVGElement).getBoundingClientRect(); seek(c.atTick(c.snap(left+(e.clientX-rect.left)/rect.width*width,division.value)));
    }}>
      {lines}{Array.from({length:8},(_,i) => <line x1="0" x2={viewWidth} y1={16*i} y2={16*i} stroke="#2d3944"/>)}
      {visible.map(n=>n.moveTick !== null && <g data-note-body="slide" stroke="#55c9c2">
        {n.moveTick>n.tick && n.moveTick>left && <line x1={x(n.tick)} x2={x(n.moveTick)} y1={y(n.lane)} y2={y(n.lane)} stroke-opacity="0.38" stroke-width="3"/>}
        {n.moveTick<=right && <line x1={x(n.moveTick)} x2={x(n.endTick)} y1={y(n.lane)} y2={y(n.lane)} stroke-width="5"/>}
      </g>)}
      {visible.map(n=>n.hold && n.marker && <rect data-note-body="hold" x={x(n.tick)} y={y(n.lane)-4.2} width={Math.max(1,x(n.endTick)-x(n.tick))} height="8.4" rx="3" fill={headFill[n.marker]}><title>{n.kind} · {n.lane+1}</title></rect>)}
      {visible.map(n=>!n.hold && n.marker && <g transform={`translate(${x(n.tick)} ${y(n.lane)})`} fill={headFill[n.marker]} data-note-marker={n.marker}><title>{n.kind} · {n.lane+1}</title>{n.marker==='star' ? <polygon points={starPoints}/> : <circle r="4.2"/>}</g>)}
      {cuts.value.filter(t => t>=left && t<=right).map(t => <line x1={x(t)} x2={x(t)} y1="0" y2="128" stroke="#f6a7d0" stroke-width="3" stroke-dasharray="4 3"/>)}
      <line x1={x(cursor.value)} x2={x(cursor.value)} y1="0" y2="128" stroke="white" stroke-width="2"/>
    </svg></div>;
  }
  return () => { const s = l.value,c = clock.value; return <main class="split-workspace"><header><h1>{s.title}</h1><span>#{song}</span>{restored.value&&<small role="status">{restored.value}</small>}</header>
    {loading.value && <p role="status">{s.load}</p>}{error.value && <p role="alert">{error.value}</p>}{!c && !loading.value && <button onClick={load}>{s.retry}</button>}
    {c && <><section class="split-original"><h2>{nativeLabel.value}</h2>{nativeView.value ? <iframe ref={frameEl} key={frameUrl.value} src={frameUrl.value} title={nativeLabel.value} allow="autoplay; fullscreen" allowfullscreen /> : <button onClick={returnToPreview}>{nativeLabel.value} ↩</button>}<small>{nativeTip.value}</small></section><section><div class="split-toolbar"><button disabled={nativeView.value && !nativeReady.value} onClick={toggle}>{playing.value?s.pause:nativeView.value?s.play:nativeLabel.value}</button><output>{formatTime(shownTime.value)} / {formatTime(duration.value)}</output></div>
      <input type="range" class="split-seek" min="0" max={duration.value} step="0.001" value={shownTime.value} disabled={nativeView.value && !nativeReady.value} aria-label={s.seek} onInput={e => {scrub.value=(e.target as HTMLInputElement).valueAsNumber;}} onChange={e => void seek((e.target as HTMLInputElement).valueAsNumber)} onPointerup={() => { queueMicrotask(() => { if (scrub.value !== null && !seeking.value && Math.abs(scrub.value-time.value)<0.001) scrub.value=null; }); }} onPointercancel={() => { if (!seeking.value) scrub.value=null; }}/>{roll()}
      <div class="split-toolbar"><label>{s.snap} <select value={division.value} onChange={e => division.value=Number((e.target as HTMLSelectElement).value)}>{[1,2,4].map(n=><option value={n}>{n===1?'1':`1/${n}`}</option>)}</select></label><button onClick={()=>step(-1)}>{s.prev}</button><button onClick={()=>step(1)}>{s.next}</button><button disabled={busy.value} onClick={mark}>{s.mark}</button></div><small>{s.hint}</small></section>
      <section><h2>{s.cuts} · {cuts.value.length}</h2><div class="split-toolbar">{cuts.value.map((t,i)=><span class="split-chip"><button onClick={()=>seek(c.atTick(t))}>#{i+1} {formatTime(c.atTick(t))}</button><button disabled={busy.value} aria-label={`${s.remove} #${i+1}`} onClick={()=>cuts.value=cuts.value.filter(k=>k!==t)}>×</button></span>)}</div></section>
      <section><h2>{s.margins}</h2><div class="split-toolbar">{marginsKeys.map(k=><label>{s[k]} <input type="number" value={margins[k]} min="0" max="32" step="0.25" disabled={busy.value} onChange={e=>{const el=e.target as HTMLInputElement; margins[k]=Math.max(0,Math.min(32,el.valueAsNumber||0));el.value=String(margins[k]);}}/></label>)}</div></section>
      <section><h2>{s.segments} · {sections.value.length}</h2>{sections.value.map(({from,to,empty},i)=>{const w=c.windowFor(from,to,duration.value,margins);return <div class="split-row"><b>#{String(i+1).padStart(2,'0')}</b><span>{formatTime(c.atTick(from))} – {formatTime(c.atTick(to))}</span><small>{s.track}: {formatTime(w.start)} – {formatTime(w.end)}</small>{empty && <strong>{s.empty}</strong>}<button onClick={()=>preview.value===i?pause():void play(w,i)}>{preview.value===i?s.stop:s.listen}</button></div>;})}</section>
      <OutputPanel path={path} song={song} level={level} cuts={cuts.value} margins={margins} segments={sections.value} onBusy={v=>busy.value=v}/></>}
  </main>; };
}});
