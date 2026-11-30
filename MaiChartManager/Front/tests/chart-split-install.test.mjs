import test from 'node:test';
import assert from 'node:assert/strict';
import {InstallGate,titlesFor,rangeKey,validOpt,validTitle,validSettings,settingsFrom} from '../src/views/ChartSplit/installPlan.ts';
const part=(from,to)=>({from,to,empty:false});
const original={optName:'A998',baseTitle:'Original',ids:[18003,18004],genreId:777,versionId:778,
  segmentTitles:['Original [01]','Original [02]'],genres:[{id:777,name:'练习分区'}],versions:[{id:778,name:'练习分区'}],
  targetRoot:'Sinmai_Data/StreamingAssets',destination:'X:\\Synthetic\\Sinmai_Data\\StreamingAssets\\A998',canInstall:true,loaderNotice:'Fixture only'};
const request=()=>({cuts:[128],preBeats:1,postBeats:2,fadeInBeats:0,fadeOutBeats:1,...settingsFrom(original)});

test('suggested titles can be renamed together or overridden for an unchanged interval',()=>{
  const ranges=[part(0,128),part(128,250)],override={[rangeKey(ranges[1])]:'Ending'};
  assert.deepEqual(titlesFor(ranges,'Original',original,{}),original.segmentTitles);
  assert.deepEqual(titlesFor(ranges,'Practice',original,override),['Practice [01]','Ending']);
  assert.deepEqual(titlesFor([part(0,100),part(100,250)],'Practice',original,override),['Practice [01]','Practice [02]']);
});
test('UI rejects traversal, reserved OPT names, invalid titles and duplicate song IDs',()=>{
  assert.ok(validSettings(original,2));
  for(const s of ['A000','A12','../A998','A001/test','A1234'])assert.equal(validOpt(s),false);
  for(const s of ['  ','a\nb','a'.repeat(129)])assert.equal(validTitle(s),false);
  assert.equal(validSettings({...original,ids:[1,1]},2),false);
  assert.equal(validSettings({...original,segmentTitles:[' Practice','practice ']},2),false);
});
test('explicit preflight then confirmation freezes normalized settings and binds actual destination; cannot replay',async()=>{
  const gate=new InstallGate(), payload=request(); assert.equal(gate.take(payload),undefined);
  let checks=0;
  await gate.inspect(payload,async received=>{checks++;assert.deepEqual(received,payload);return original;});
  assert.equal(checks,1);const body=gate.take(payload);assert.deepEqual(body,{...payload,expectedDestination:original.destination});
  assert.equal(gate.take(payload),undefined);
});
test('editing any cut, margin, Opt, label or ID revokes confirmation',async()=>{
  for(const update of [{cuts:[64]},{preBeats:4},{optName:'A888'},{baseTitle:'Something else'},{segmentTitles:['new','Ending']},{ids:[2,3]}]){
    const gate=new InstallGate();await gate.inspect(request(),async()=>original);
    assert.equal(gate.take({...request(),...update}),undefined);assert.equal(gate.take(request()),undefined);
  }
});
test('late, canceled, unsafe and malformed preflight responses cannot arm an install',async()=>{
  const gate=new InstallGate();let resolve;
  const late=gate.inspect(request(),()=>new Promise(r=>resolve=r));gate.clear();resolve(original);
  assert.equal(await late,undefined);assert.equal(gate.take(request()),undefined);
  for(const change of [{canInstall:false},{destination:''},{ids:[]}]){
    await assert.rejects(gate.inspect(request(),async()=>({...original,...change})));assert.equal(gate.take(request()),undefined);
  }
});
