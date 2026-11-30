import test from 'node:test';
import assert from 'node:assert/strict';
import {OutputTracker,createOperation,validOperation,parseSnapshot,progressBar,elapsedLabel,messageKey,canRelease} from '../src/views/ChartSplit/outputProgress.ts';
const snap=(stage,fields={})=>({stage,part:0,parts:2,completed:0,total:0,outcome:null,...fields});
test('UUID is per operation; session recovery validates IDs and bounded metadata',()=>{
 const a=createOperation('install',2,'X:/game/option/A981'),b=createOperation('zip',2);
 assert.notEqual(a.id,b.id);assert.ok(validOperation(a));assert.ok(!validOperation({...a,parts:40}));assert.ok(!validOperation({...a,id:'bad'}));assert.equal(elapsedLabel(125999),'2:05');
});
test('only true stage file/frame work is determinate; bogus totals, stages and completion are rejected',()=>{
 const op=createOperation('install',2);
 for(const stage of ['validating','decoding','publishing','rechecking','cropPing'.toLowerCase()])assert.deepEqual(progressBar(parseSnapshot(snap(stage),op)),{});
 assert.deepEqual(progressBar(parseSnapshot(snap('encoding',{part:2}),op)),{});
 for(const stage of ['encoding','packing','unpacking'])assert.deepEqual(progressBar(parseSnapshot(snap(stage,{completed:3,total:19,part:2}),op)),{value:3,max:19});
 assert.throws(()=>parseSnapshot(snap('done',{outcome:'exported'}),op));assert.throws(()=>parseSnapshot(snap('publishing',{outcome:'installed'}),op));
 assert.throws(()=>parseSnapshot(snap('packing',{completed:6,total:4}),op));assert.throws(()=>parseSnapshot(snap('encoding',{part:3}),op));
});
test('lost install response recovers only by GET, 404/error do not mean success or failure',async()=>{
 let next=null;const calls=[];const op=createOperation('install',2);
 const t=new OutputTracker(async(id,s)=>{calls.push(id);assert.ok(s instanceof AbortSignal);if(next instanceof Error)throw next;return next;},()=>{});
 try { t.start(op);t.responseFailure(false);await t.query();assert.equal(t.view.phase,'unknown');assert.equal(t.view.connection,'missing');assert.ok(canRelease(t.view));
 next=new Error('offline');await t.query();assert.equal(t.view.connection,'offline');assert.equal(t.view.phase,'unknown');
 next=snap('encoding',{part:1,completed:100,total:1040});await t.query();assert.equal(t.view.phase,'unknown');assert.ok(!canRelease(t.view));
 next=snap('done',{outcome:'installed'});await t.query();assert.equal(t.view.phase,'installed');assert.deepEqual(calls,[op.id,op.id,op.id,op.id]);
 } finally{t.dispose();}
});
test('progress-only restored view can record failed/cancelled but never causes a second write',async()=>{
 for(const end of ['failed','cancelled']){const t=new OutputTracker(async()=>snap(end,{outcome:end}),()=>{});try{t.start(createOperation('install',2),true);assert.equal(t.view.phase,'unknown');await t.query();assert.equal(t.view.phase,end);}finally{t.dispose();}}
});
test('terminal GET unlocks a hanging installation POST without replaying or awaiting it',async()=>{
  for(const end of ['installed','failed','cancelled']) {
    const op=createOperation('install',2),requests=[];
    const t=new OutputTracker(async id=>{requests.push(id);return snap(end==='installed'?'done':end,{outcome:end});},()=>{});
    try{ t.start(op); const wait=t.installationReceipt(new Promise(()=>{}),{destination:'mock'},5000);
      const outcome=end==='installed'?assert.doesNotReject(wait):assert.rejects(wait);
      await t.query();await outcome;assert.equal(t.view.phase,end);assert.deepEqual(requests,[op.id]);
      t.responseFailure(false);assert.equal(t.view.phase,end);
    }finally{t.dispose();}
  }
});
test('receipt deadline records uncertainty, not a successful installation',async()=>{
  const t=new OutputTracker(async()=>null,()=>{});try{t.start(createOperation('install',2));
    await assert.rejects(t.installationReceipt(new Promise(()=>{}),{},5),/timed out/);t.responseFailure(false);
    await t.query();assert.equal(t.view.phase,'unknown');assert.equal(t.view.connection,'missing');
  }finally{t.dispose();}
});
test('ZIP server completion is not browser download success; counters from old request ignored',async()=>{
 const op=createOperation('zip',2);let resolve;
 const t=new OutputTracker(()=>new Promise(r=>resolve=r),()=>{});
 try{t.start(op);let running=t.query();resolve(snap('done',{outcome:'exported'}));await running;assert.equal(messageKey(t.view),'receiving');assert.equal(t.view.phase,'working');t.responseFailure(false);assert.equal(t.view.phase,'exported');
 t.start(createOperation('install',2));running=t.query();t.start(createOperation('zip',2));resolve(snap('done',{outcome:'installed'}));await running;assert.equal(t.view.snapshot,undefined);assert.equal(t.view.phase,'working');t.responseSuccess();assert.equal(t.view.phase,'downloaded');}finally{t.dispose();}
});
