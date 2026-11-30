import test from 'node:test';
import assert from 'node:assert/strict';
import {timing,cutIssue,formatTime} from '../src/views/ChartSplit/timing.ts';
import {SplitPlayer} from '../src/views/ChartSplit/player.ts';
import {createUnityControls} from '../src/views/ChartSplit/unityControls.ts';
test('seek the real native thumb and song, resume only if already playing',()=>{
  const calls=[]; const ui=createUnityControls((...args)=>calls.push(args));
  assert.equal(ui.seek(NaN),false); assert.equal(calls.length,0);
  for(const resume of [false,true]) {
    calls.length=0; assert.equal(ui.seek(35.68,resume),true);
    assert.deepEqual(calls,[['GameMain','OnStopButtonClick'],['TargetFPSSlider','OnDragStart',35.68],['TargetFPSSlider','set_value',35.68],['TargetFPSSlider','OnDragStop',35.68],...(resume?[['GameMain','OnPlayPauseButtonClick']]:[])]);
  }
});
import {rollNotes,headFill,starPoints} from '../src/views/ChartSplit/rollNotes.ts';
test('roll colours use simultaneous playable heads, never slide bodies, tails or nearby ticks',()=>{
  const notes=[[0,0,0,'NMSTR'],[0,192,0,'NMSI_'],[48,48,1,'TAP'],[96,144,2,'NMHLD'],[96,96,3,'TAP'],[144,144,4,'TAP'],[145,145,5,'TAP'],[192,192,6,'BST'],[192,192,1,'TAP'],[192,240,6,'SCL']];
  assert.deepEqual(rollNotes(notes.map(([tick,endTick,lane,kind])=>({tick,endTick,lane,kind}))).map(n=>n.marker),['star',null,'single','each','each','single','single','star','each',null]);
  assert.equal(headFill.star,headFill.single); assert.notEqual(headFill.each,headFill.single); assert.equal(starPoints.split(' ').length,10);
});
test('hold variants use bars; only slide paths carry a launch tick',()=>{
  const kinds=['HLD','XHO','THO','NMHLD','EXHLD','BRHLD','BXHLD','NMTHO'];
  const make=(kind,start)=>({kind,lane:2,tick:20,endTick:92,slideStartTick:start});
  const holds=rollNotes(kinds.map(k=>make(k))); assert.ok(holds.every(n=>n.hold && n.moveTick===null));
  const tracks=rollNotes([make('SI_',44),make('BRSCR',20),make('NMSUL',undefined)]);
  assert.deepEqual(tracks.map(n=>[n.hold,n.moveTick]),[[false,44],[false,20],[false,20]]);
});
const chart={resolution:384,endTick:960,tempos:[{tick:0,bpm:120},{tick:384,bpm:60}],meters:[{tick:0,numerator:4,denominator:4}],notes:[{tick:96,endTick:240,lane:0,kind:'HLD'}]};
const clock=timing(chart), margins={preBeats:2,postBeats:2,fadeInBeats:4,fadeOutBeats:1};
test('tempo change: round trip, snap to quarter subdivisions',()=>{
  for(const tick of [0,96,383,384,385,960]) assert.ok(Math.abs(clock.atSecond(clock.atTick(tick))-tick)<1e-8);
  assert.equal(clock.atTick(480),3); assert.equal(clock.snap(452,4),456); assert.equal(clock.snap(452,1),480);
  assert.equal(formatTime(59.9999),'1:00.000');
});
test('boundary tempo, fades clipped to real retained media, not chart notes',()=>{
  assert.deepEqual(clock.windowFor(192,384,3.4,margins),{start:0,end:3.4,fadeIn:1,fadeOut:1});
  assert.deepEqual(clock.windowFor(0,480,2.5,margins),{start:0,end:2.5,fadeIn:0,fadeOut:0});
  assert.deepEqual(clock.windowFor(384,480,8,{...margins,preBeats:1}),{start:1,end:5,fadeIn:1,fadeOut:1});
});
test('cut edges, duplicate markers, sustained note interior vs endpoints',()=>{
  assert.equal(cutIssue(chart,0,[]),'edge');assert.equal(cutIssue(chart,960,[]),'edge');assert.equal(cutIssue(chart,96,[96]),'duplicate');assert.equal(cutIssue(chart,120,[]),'crossing');assert.equal(cutIssue(chart,96,[]),null);assert.equal(cutIssue(chart,240,[]),null);
});
test('switching previews never overlaps two sources; gain runs on the audio clock',()=>{
  const sources=[],events=[];
  const ctx={currentTime:10,destination:{},createGain:()=>({gain:{setValueAtTime:(...a)=>events.push(['set',...a]),linearRampToValueAtTime:(...a)=>events.push(['ramp',...a])},connect(){},disconnect(){}}),createBufferSource(){const s={connect(){},disconnect(){},stop(){this.stopped=true},start(...a){this.args=a}};sources.push(s);return s}};
  const p=new SplitPlayer(ctx,{duration:20});p.play({start:2,end:9,fadeIn:1,fadeOut:2});assert.deepEqual(events,[['set',0,10],['ramp',1,11],['set',1,15],['ramp',0,17]]);
  ctx.currentTime=12.5;assert.equal(p.position,4.5);p.play({start:7,end:10,fadeIn:0,fadeOut:0});assert.equal(sources[0].stopped,true);assert.equal(sources[0].onended,null);assert.deepEqual(sources[1].args,[12.5,7,3]);sources[1].onended();assert.equal(p.playing,false);assert.equal(p.position,10);p.seek(30);assert.equal(p.position,20);
});
