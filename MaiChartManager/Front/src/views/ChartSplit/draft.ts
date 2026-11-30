import {cutIssue,type Margins,type Timeline} from './timing';
export interface DraftSource {assetDir:string; songId:number; levelIndex:number; resolution:number; endTick:number}
const keys=['preBeats','postBeats','fadeInBeats','fadeOutBeats'] as const;
export function makeDraft(source:DraftSource,cuts:readonly number[],m:Margins){return {format:'mcm-practice-split-preset/v1',source,cuts:[...cuts],preBeats:m.preBeats,postBeats:m.postBeats,fadeInBeats:m.fadeInBeats,fadeOutBeats:m.fadeOutBeats};}
export function parseDraft(value:unknown,source:DraftSource,t:Timeline){
  const v=value as ReturnType<typeof makeDraft> | null;
  if(!v||v.format!=='mcm-practice-split-preset/v1'||!v.source||Object.entries(source).some(([k,x])=>v.source[k as keyof DraftSource]!==x))throw Error('切点备份与当前谱面不匹配。');
  if(!Array.isArray(v.cuts)||v.cuts.length>31||keys.some(k=>!Number.isFinite(v[k])||v[k]<0||v[k]>32))throw Error('切点备份的分段或拍数无效。');
  const verified:number[]=[];
  for(const tick of v.cuts){if(!Number.isSafeInteger(tick)||tick<=(verified.at(-1)??0)||cutIssue(t,tick,verified))throw Error('备份切点无效或会切断长音符。');verified.push(tick);}
  return makeDraft(source,verified,v);
}
