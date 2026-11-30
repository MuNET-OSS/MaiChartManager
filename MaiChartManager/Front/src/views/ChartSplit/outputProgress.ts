// Progress is observational: the tracker may only read a server operation. It never submits a POST.
export const stages = ['validating','decoding','chart','cropping','encoding','jacket','packing','unpacking','rechecking','publishing','done','failed','cancelled'] as const;
export type Stage=(typeof stages)[number];
export type Kind='zip'|'install';
export interface Operation {id:string;kind:Kind;started:number;parts:number;destination?:string}
export interface Snapshot {stage:Stage;part:number;parts:number;completed:number;total:number;outcome:null|'exported'|'installed'|'failed'|'cancelled'}
export type Phase='working'|'unknown'|'installed'|'downloaded'|'exported'|'failed'|'cancelled';
export interface ProgressView {op:Operation;phase:Phase;snapshot?:Snapshot;connection:'ok'|'missing'|'offline';elapsed:number}
const int=(v:unknown)=>typeof v==='number' && Number.isSafeInteger(v) && v>=0;
export function validOperation(v:unknown): v is Operation {
  if(!v || typeof v!=='object')return false;
  const o=v as Operation;
  return typeof o.id==='string' && /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i.test(o.id) && ['zip','install'].includes(o.kind) && int(o.started) && int(o.parts) && o.parts>=2 && o.parts<=32 && (o.destination===undefined || (typeof o.destination==='string' && o.destination.length<=4096));
}
export function createOperation(kind:Kind,parts:number,destination?:string):Operation {
  // getRandomValues is available on remote HTTP hosts even where randomUUID() is not.
  const bytes=crypto.getRandomValues(new Uint8Array(16));bytes[6]=bytes[6]&15|64;bytes[8]=bytes[8]&63|128;
  const hex=Array.from(bytes,b=>b.toString(16).padStart(2,'0')).join('');
  return {id:`${hex.slice(0,8)}-${hex.slice(8,12)}-${hex.slice(12,16)}-${hex.slice(16,20)}-${hex.slice(20)}`,kind,parts,destination,started:Date.now()};
}
export function parseSnapshot(raw:unknown,op:Operation):Snapshot {
  if(!raw || typeof raw!=='object')throw Error('Invalid progress');
  const s=raw as Snapshot;
  if(!stages.includes(s.stage) || ![s.part,s.parts,s.completed,s.total].every(int) || (s.parts!==op.parts && s.parts!==0) || s.part>s.parts || s.completed>s.total) throw Error('Invalid progress counters');
  const expected=s.stage==='done'?(op.kind==='install'?'installed':'exported'):s.stage==='failed'?'failed':s.stage==='cancelled'?'cancelled':null;
  if((s.outcome??null)!==expected)throw Error('Invalid progress outcome');
  return {stage:s.stage,part:s.part,parts:s.parts,completed:s.completed,total:s.total,outcome:expected};
}
export function progressBar(snapshot?:Snapshot) {
  // Only actual frame/file counts can produce a determinate bar; do not imply an overall percentage or ETA.
  return snapshot && (snapshot.stage==='packing'||snapshot.stage==='unpacking'||snapshot.stage==='encoding') && snapshot.total>0 ? {value:snapshot.completed,max:snapshot.total}:{};
}
export function elapsedLabel(ms:number){const sec=Math.floor(ms/1000);return `${Math.floor(sec/60)}:${String(sec%60).padStart(2,'0')}`;}
export function messageKey(s:ProgressView){return s.phase==='working'?(s.snapshot?.stage==='done'?(s.op.kind==='zip'?'receiving':'receipt'):(s.snapshot?.stage??'waiting')):s.phase;}
export function canRelease(s?:ProgressView){return !!s && s.phase==='unknown' && s.op.kind==='install' && s.connection!=='ok';}
export type FetchSnapshot=(id:string,signal:AbortSignal)=>Promise<unknown|null>;
export class OutputTracker {
  view?:ProgressView; private serial=0; private clock?:ReturnType<typeof setInterval>; private timer?:ReturnType<typeof setTimeout>;private request?:AbortController;
  private notifyInstall?:()=>void;
  constructor(private readonly read:FetchSnapshot,private readonly change:(v:ProgressView|undefined)=>void){}
  /** A stalled POST is not proof of failure. A terminal GET for this exact install can settle
   * the form; a deadline only switches the UI to read-only reconciliation, never replays a POST. */
  async installationReceipt<T>(response:Promise<T>, confirmedPlan:T, timeoutMs=120_000):Promise<T> {
    const op=this.view?.op;
    if (!op || op.kind!=='install') throw Error('No active installation');
    let timer:ReturnType<typeof setTimeout>|undefined;
    const observed=new Promise<T>((resolve,reject)=>{
      this.notifyInstall=()=>{
        if(this.view?.op.id!==op.id)return;
        switch(this.view.phase){
          case 'installed':resolve(confirmedPlan);break;
          case 'failed':case 'cancelled':reject(Error(this.view.phase));break;
        }
      };
      timer=setTimeout(()=>reject(Error('Installation receipt timed out')),timeoutMs);
      this.notifyInstall();
    });
    try{return await Promise.race([response,observed]);}
    finally{clearTimeout(timer);this.notifyInstall=undefined;}
  }
  private publish(){if(this.view){this.view={...this.view,elapsed:Math.max(0,Date.now()-this.view.op.started)};} this.change(this.view);}
  private halt(){++this.serial;clearTimeout(this.timer);clearInterval(this.clock);this.request?.abort();this.request=undefined;}
  start(op:Operation,restore=false){this.halt();this.view={op,phase:restore?'unknown':'working',connection:'ok',elapsed:0};this.publish();this.clock=setInterval(()=>this.publish(),1000);this.schedule(restore?0:250);}
  private schedule(delay:number){clearTimeout(this.timer);this.timer=setTimeout(()=>void this.query(),delay);}
  private terminal(phase:Phase){this.halt();if(!this.view)return;this.view={...this.view,phase};this.publish();this.notifyInstall?.();}
  responseSuccess(){if(this.view && ['working','unknown'].includes(this.view.phase))this.terminal(this.view.op.kind==='install'?'installed':'downloaded');}
  responseFailure(definite:boolean){if(!this.view || !['working','unknown'].includes(this.view.phase))return;
    if(definite){this.terminal('failed');return;}
    this.view={...this.view,phase:'unknown'};this.publish();
    if(!this.resolveUnknown() && !this.request)this.schedule(0);
  }
  private resolveUnknown(){const s=this.view;if(!s||s.phase!=='unknown'||!s.snapshot?.outcome)return false;
    const end=s.snapshot.outcome;this.terminal(end);return true;
  }
  async query(){
    const s=this.view;if(!s||this.request || (s.phase!=='working'&&s.phase!=='unknown'))return;
    const serial=this.serial, ctrl=new AbortController();this.request=ctrl;const timeout=setTimeout(()=>ctrl.abort(),5000);
    try{ const raw=await this.read(s.op.id,ctrl.signal);if(serial!==this.serial||!this.view)return;
      if(raw===null)this.view={...this.view,connection:'missing'};
      else this.view={...this.view,snapshot:parseSnapshot(raw,s.op),connection:'ok'};
    }catch{if(serial!==this.serial||!this.view)return;this.view={...this.view,connection:'offline'};}
    finally{clearTimeout(timeout);if(serial===this.serial)this.request=undefined;}
    this.publish();if(this.resolveUnknown())return;
    const outcome=this.view?.snapshot?.outcome;
    if(this.view?.op.kind==='install' && (outcome==='installed'||outcome==='failed'||outcome==='cancelled')){this.terminal(outcome);return;}
    if(outcome && this.view?.phase==='working')return; // An exported ZIP is not a downloaded blob.
    this.schedule(this.view?.connection==='ok'?850:3500);
  }
  clear(){this.halt();this.view=undefined;this.change(undefined);}
  dispose(){this.halt();}
}
