import {computed,defineComponent,onUnmounted,reactive,ref,shallowRef,watch,type PropType} from 'vue';
import {getUrl} from '@/client/api';
import {locale} from '@/locales';
import {outputText} from './outputText';
import ProgressStatus from './ProgressStatus';
import {canRelease,createOperation,OutputTracker,validOperation,type Kind,type ProgressView} from './outputProgress';
import {InstallGate,rangeKey,settingsFrom,titlesFor,validOpt,validSettings,type OutputRequest,type OutputSettings,type Recommendation,type SegmentRange,type SplitPlan} from './installPlan';
import type {Margins} from './timing';

// The in-game practice category and this badge share one asset. A source checkout
// without generated category artwork still provides the functional text badge.
const artwork=Object.values(import.meta.glob<string>('../../../../Resources/ChartSplitPractice/Practice.png',{eager:true,query:'?url',import:'default'}))[0];
class ApiError extends Error { constructor(readonly status:number,text:string) { super(text || `HTTP ${status}`); } }
const errorText=(e:unknown)=>e instanceof Error?e.message:String(e);
export default defineComponent({
  props:{path:{type:String,required:true},song:{type:String,required:true},level:{type:String,required:true},cuts:{type:Array as PropType<number[]>,required:true},segments:{type:Array as PropType<SegmentRange[]>,required:true},margins:{type:Object as PropType<Margins>,required:true}},
  emits:{busy:(_busy:boolean)=>true},
  setup(props,{emit}) {
    const s=computed(()=>outputText(locale.value));
    const rec=shallowRef<Recommendation>(), check=shallowRef<SplitPlan>(), receipt=shallowRef<SplitPlan>();
    const changedNames=reactive<Record<string,string>>({}), base=ref(''),opt=ref('');
    const pending=ref<''|'zip'|'check'|'install'>(''), recLoading=ref(false), recError=ref(''), error=ref(''), download=ref('');
    const needsNewIds=ref(false), abort=new AbortController(), gate=new InstallGate(); let lookup=0, recAbort:AbortController|undefined;
    let lastSuggestion:Recommendation|undefined;
    const tracking=shallowRef<ProgressView>(),storageKey=`mcm.chartSplit.pending.v1:${props.path}`;
    const unresolved=computed(()=>tracking.value?.phase==='unknown' && tracking.value.op.kind==='install');
    const forget=(id:string)=>{try{if(JSON.parse(sessionStorage.getItem(storageKey)||'null')?.id===id)sessionStorage.removeItem(storageKey);}catch{/* browser storage optional */}};
    const tracker=new OutputTracker(async(id,signal)=>{
      const r=await fetch(getUrl(`ChartSplitProgressApi/${props.path}?operationId=${encodeURIComponent(id)}`),{signal,cache:'no-store'});
      if(r.status===404)return null;if(!r.ok)throw Error(`HTTP ${r.status}`);return r.json();
    },v=>{
      tracking.value=v;
      if(v && v.op.kind==='install' && v.phase!=='working' && v.phase!=='unknown'){
        forget(v.op.id);needsNewIds.value=true;
        if(v.phase==='installed')error.value='';
      }
    });
    try {const saved:unknown=JSON.parse(sessionStorage.getItem(storageKey)||'null');
      if(validOperation(saved) && saved.kind==='install'){needsNewIds.value=true;tracker.start(saved,true);}
    }catch{/* no persisted operation */}
    function startTracking(kind:Kind,destination?:string){const op=createOperation(kind,props.segments.length,destination);
      if(kind==='install'){try{sessionStorage.setItem(storageKey,JSON.stringify(op));}catch{/* in-memory protection still applies */}}
      tracker.start(op);return `?operationId=${encodeURIComponent(op.id)}`;
    }
    function release(){const v=tracking.value;if(!canRelease(v)||!v)return;forget(v.op.id);tracker.clear();discardCheck();needsNewIds.value=true;error.value=s.value.uncertain;}

    const names=computed(()=>rec.value?titlesFor(props.segments,base.value,rec.value,changedNames):[]);
    const settings=computed<OutputSettings|undefined>(()=>rec.value?{optName:opt.value.trim(),baseTitle:base.value.trim(),segmentTitles:names.value,genreId:rec.value.genreId,versionId:rec.value.versionId,ids:rec.value.ids}:undefined);
    const valid=computed(()=>!!settings.value && validSettings(settings.value,props.segments.length));
    const usable=computed(()=>props.cuts.length>0 && !props.segments.some(part=>part.empty));
    const request=computed<OutputRequest>(()=>({cuts:[...props.cuts],...props.margins,...(settings.value?settingsFrom(settings.value):{})}));
    const nameFor=(list:{id:number;name:string}[],id:number)=>list.find(c=>c.id===id)?.name ?? `#${id}`;
    function discardCheck(){gate.clear();check.value=undefined;}
    function clearDownload(){if(download.value) URL.revokeObjectURL(download.value);download.value='';}
    function clearOutput(){discardCheck();clearDownload();error.value='';}
    const filename=()=>`practice-${props.song}-${props.level}.zip`;
    let locked=false;
    function lock(action:'zip'|'check'|'install') {if(locked || unresolved.value)return false;locked=true;pending.value=action;error.value='';emit('busy',true);return true;}
    function unlock(){locked=false;pending.value='';emit('busy',false);}
    async function api(action:string,body?:object,signal:AbortSignal|null=abort.signal,query=''){
      const init:RequestInit={signal};if(body){init.method='POST';init.headers={'Content-Type':'application/json'};init.body=JSON.stringify(body);}
      const r=await fetch(getUrl(`ChartSplit${action}Api/${props.path}${query}`),init);
      if(!r.ok) throw new ApiError(r.status,(await r.text()).slice(0,600)); return r;
    }
    async function recommend(manual=false){
      const old=lastSuggestion;const serial=++lookup;recAbort?.abort();recAbort=new AbortController();
      rec.value=undefined;recError.value='';recLoading.value=false;clearOutput();
      if(!props.cuts.length)return;
      recLoading.value=true;
      try {
        const next:Recommendation=await (await api('Recommend',undefined,recAbort.signal,`?parts=${props.segments.length}`)).json();
        if(serial!==lookup||abort.signal.aborted)return;
        if(!old || base.value===old.baseTitle) base.value=next.baseTitle;
        if(!old || manual || opt.value===old.optName) opt.value=next.optName;
        lastSuggestion=rec.value=next;needsNewIds.value=false;
      } catch(e) {if(serial===lookup&&!abort.signal.aborted)recError.value=errorText(e);}
      finally{if(serial===lookup)recLoading.value=false;}
    }
    // Marking rapidly must not launch a full catalogue scan for each intermediate cut.
    watch(()=>props.segments.length,(_n,_prev,cleanup)=>{
      ++lookup;recAbort?.abort();rec.value=undefined;recError.value='';recLoading.value=props.cuts.length>0;clearOutput();
      if(!props.cuts.length)return;
      const timer=setTimeout(()=>void recommend(),250);cleanup(()=>clearTimeout(timer));
    },{immediate:true});
    watch(()=>props.segments.map(rangeKey),keys=>{for(const k of Object.keys(changedNames))if(!keys.includes(k))delete changedNames[k];});
    watch(request,clearOutput,{flush:'sync'});
    onUnmounted(()=>{tracker.dispose();abort.abort();recAbort?.abort();discardCheck();clearDownload();});
    function report(e:unknown,installing=false){
      if(abort.signal.aborted)return;
      const reason=errorText(e); error.value=e instanceof ApiError&&e.status===409?`${s.value.changed} ${reason}`:installing&&!(e instanceof ApiError&&e.status<500)?`${s.value.uncertain} ${reason}`:reason;
      if((e instanceof ApiError&&e.status===409)||installing) needsNewIds.value=true;
    }
    async function zip(){
      if(!usable.value || recLoading.value || !rec.value || !valid.value || !lock('zip')) return;
      discardCheck();clearDownload();
      try{
        const query=startTracking('zip');const response=await api('Export',request.value,abort.signal,query);if (!response.headers.get('content-type')?.includes('application/zip'))throw Error('Invalid ZIP response');const blob=await response.blob();if(abort.signal.aborted)return;
        download.value=URL.createObjectURL(blob);const link=document.createElement('a');link.href=download.value;link.download=filename();link.click();tracker.responseSuccess();
      }catch(e){if(!abort.signal.aborted){report(e);tracker.responseFailure(e instanceof ApiError && [400,401,403,404,409,413,422,429].includes(e.status));}}finally{unlock();}
    }
    async function inspect(){
      if(!usable.value||!valid.value||!rec.value?.canInstall||needsNewIds.value||!lock('check'))return;
      discardCheck();
      try{check.value=await gate.inspect(request.value, async body=>(await api('Preflight',body)).json());}
      catch(e){report(e);}finally{unlock();}
    }
    async function install(){
      if(!check.value||!usable.value||!valid.value||!rec.value?.canInstall||needsNewIds.value||!lock('install'))return;
      const plan=check.value,body=gate.take(request.value);check.value=undefined;receipt.value=undefined;
      try{
        if(!body)throw Error(s.value.stale);
        const query=startTracking('install',plan.destination), id=tracker.view!.op.id;
        const transport=new AbortController();
        const response=api('Install',body,transport.signal,query).then(async r=>{
          const installed:SplitPlan=await r.json();
          if(!installed || installed.destination!==plan.destination || installed.optName!==plan.optName || JSON.stringify(installed.ids)!==JSON.stringify(plan.ids) || JSON.stringify(installed.segmentTitles)!==JSON.stringify(plan.segmentTitles))throw Error('Invalid installation receipt');
          // The original response may arrive after the UI has entered GET-only recovery.
          if(!abort.signal.aborted && tracker.view?.op.id===id && tracker.view.phase==='unknown'){receipt.value=installed;tracker.responseSuccess();}
          return installed;
        });
        try {const installed=await tracker.installationReceipt(response,plan);if(abort.signal.aborted)return;
          receipt.value=installed;needsNewIds.value=true;tracker.responseSuccess();
        } finally {if(tracker.view?.op.id===id && tracker.view.snapshot?.outcome)transport.abort();}
      }catch(e){if(!abort.signal.aborted){if(!['failed','cancelled'].includes(tracker.view?.phase??''))report(e,true);if(body)tracker.responseFailure(e instanceof ApiError && [400,401,403,404,409,413,422,429].includes(e.status));}}finally{unlock();}
    }
    const suggestedOpt=computed(()=>rec.value?.optName===opt.value.trim());
    const displayDestination=computed(()=>{const r=rec.value; if(!r)return ''; if(suggestedOpt.value)return r.destination;
      // Display only: the client never chooses a root. Confirmation uses the full path returned by preflight.
      if(!validOpt(opt.value.trim())||!r.destination.endsWith(r.optName))return '';
      return r.destination.slice(0,-r.optName.length)+opt.value.trim();
    });
    return ()=>{const t=s.value,r=rec.value,p=check.value,done=receipt.value,disabled=!!pending.value||unresolved.value;return <section class="split-output" aria-busy={disabled||recLoading.value}>
      <h2>{t.title}</h2><p>{t.desc}</p>
      {!props.cuts.length?<small>{t.needCuts}</small>:<>
        {recLoading.value&&<p role="status">{t.loading}</p>}
        {recError.value&&<p role="alert">{t.fallback} {recError.value}</p>}
        {r&&<fieldset disabled={disabled} class="split-output-fields"><div class="split-toolbar">
          <label>{t.opt}<input value={opt.value} spellcheck={false} maxlength={4} onInput={e=>opt.value=(e.target as HTMLInputElement).value.toUpperCase()}/></label>
          <label>{t.base}<input value={base.value} maxlength={128} onInput={e=>base.value=(e.target as HTMLInputElement).value}/></label>
          {artwork?<img class="split-practice-art" src={artwork} alt="Practice"/>:<span class="split-practice-tag">Practice</span>}<span>{t.genre}：<b>{nameFor(r.genres,r.genreId)}</b></span><span>{t.version}：<b>{nameFor(r.versions,r.versionId)}</b></span>
        </div><small>{t.default}</small>
        <h3>{t.names}</h3><small>{t.nameHint}</small><div class="split-output-grid">{props.segments.map((part,i)=>{
          const key=rangeKey(part),override=changedNames[key]!==undefined;
          return <label key={key}><span>#{String(i+1).padStart(2,'0')} · {t.id} {r.ids[i]}</span>
            <input aria-label={`${t.name} #${i+1}`} value={names.value[i]} maxlength={128} onFocus={e=>(e.target as HTMLInputElement).select()} onInput={e=>{const v=(e.target as HTMLInputElement).value;if(v)changedNames[key]=v;else delete changedNames[key];}}/>
            {override&&<button type="button" title={t.defaultTitle} aria-label={`${t.defaultTitle} #${i+1}`} onClick={()=>delete changedNames[key]}>↺</button>}</label>;
        })}</div></fieldset>}
        {!recLoading.value&&<button type="button" disabled={disabled} onClick={()=>void recommend(true)}>{t.retry}</button>}
        {r&&!valid.value&&<p role="alert">{t.invalid}</p>}
        {!usable.value&&<p role="status">{t.unsaved}</p>}
        {r&&<p><b>{t.where}：</b>{displayDestination.value&&<code>{displayDestination.value}</code>}{!suggestedOpt.value&&<small>{t.verifyWhere}</small>}<br/><small>{r.loaderNotice}</small></p>}
        {r&&!r.canInstall&&<p>{t.blocked}</p>}
        <footer><div><button type="button" disabled={disabled||!usable.value||recLoading.value||!valid.value} onClick={zip}>{pending.value==='zip'?t.exporting:t.zip}</button>{download.value&&<a href={download.value} download={filename()}>{t.save}</a>}<small>{t.zipHint}</small></div>
          <div><button type="button" class="split-generate" disabled={disabled||!usable.value||!r?.canInstall||!valid.value||needsNewIds.value||!!p} onClick={inspect}>{pending.value==='check'?t.check:pending.value==='install'?t.writing:t.install}</button><small>{t.checking}</small></div></footer>
        {p&&<div class="split-install-check" role="group" aria-label={t.confirmTitle}><h3>{t.confirmTitle}</h3><p>{t.previewOnly} {t.confirmHint}</p><p><b>{t.where}：</b><code>{p.destination}</code><br/>Opt: <b>{p.optName}</b> · {t.genre}: {nameFor(r?.genres??[],p.genreId)} · {t.version}: {nameFor(r?.versions??[],p.versionId)}</p><ol>{p.segmentTitles.map((v,i)=><li key={p.ids[i]}>{v} · #{p.ids[i]}</li>)}</ol><small>{p.loaderNotice}</small><div class="split-toolbar"><button type="button" disabled={disabled} onClick={discardCheck}>{t.cancel}</button><button type="button" disabled={disabled} class="split-generate" onClick={install}>{t.confirm}</button></div></div>}
      </>}
      {tracking.value&&<ProgressStatus state={tracking.value} onVerify={()=>void tracker.query()} onRelease={release}/>}
      {error.value&&<p role="alert">{error.value}</p>}
      {done&&<div role="status" class="split-install-receipt"><b>{t.done} · {done.optName}</b><p><code>{done.destination}</code></p><p>{done.segmentTitles.length} {t.names} · {t.id}: {done.ids.join(', ')}</p><p>{t.restart}</p><small>{done.loaderNotice}</small></div>}
    </section>;};
  },
});
