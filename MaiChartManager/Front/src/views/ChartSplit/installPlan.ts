import type { Margins } from './timing';

export type Group = {id:number; name:string};
export interface OutputSettings {optName:string; baseTitle:string; segmentTitles:string[]; genreId:number; versionId:number; ids:number[]}
export interface SplitPlan extends OutputSettings {targetRoot:string; destination:string; loaderNotice:string; canInstall:boolean}
export interface Recommendation extends SplitPlan {genres:Group[]; versions:Group[]}
export interface SegmentRange {from:number; to:number; empty:boolean}
export type OutputRequest = Margins & {cuts:number[]} & Partial<OutputSettings>;
export const rangeKey = ({from,to}:SegmentRange) => `${from}:${to}`;
export function titlesFor(ranges:readonly SegmentRange[],base:string,rec:Recommendation,overrides:Readonly<Record<string,string>>) {
  return ranges.map((r,i)=> overrides[rangeKey(r)] ?? (base.trim()===rec.baseTitle && rec.segmentTitles[i] ? rec.segmentTitles[i] : `${base.trim()} [${String(i+1).padStart(2,'0')}]`));
}
export function validTitle(s:string) {return !!s.trim() && s.trim().length<=128 && !/[\u0000-\u001f\u007f-\u009f]/u.test(s);}
export function validOpt(s:string) {return /^A(?!000$)\d{3}$/.test(s);}
export function validSettings(s:OutputSettings,count:number) {
  return count>=2 && validOpt(s.optName) && validTitle(s.baseTitle) && s.segmentTitles.length===count && s.segmentTitles.every(validTitle) && new Set(s.segmentTitles.map(n=>n.trim().normalize('NFKC').toUpperCase())).size===count &&
    Number.isInteger(s.genreId) && s.genreId!==107 && Number.isInteger(s.versionId) && s.ids.length===count && new Set(s.ids).size===count && s.ids.every(n=>Number.isSafeInteger(n)&&n>0);
}
export function settingsFrom(s:OutputSettings):OutputSettings {
  return {optName:s.optName,baseTitle:s.baseTitle.trim(),segmentTitles:s.segmentTitles.map(v=>v.trim()),genreId:s.genreId,versionId:s.versionId,ids:[...s.ids]};
}
/** One-shot confirmation; validation/download/typing cannot call the install endpoint. */
export class InstallGate {
  private generation=0;
  private approval?:{key:string, request:OutputRequest, plan:SplitPlan};
  clear() { this.generation++; this.approval=undefined; }
  async inspect(request:OutputRequest, preflight:(r:OutputRequest)=>Promise<SplitPlan>) {
    this.clear(); const generation=this.generation, key=JSON.stringify(request);
    const snapshot:OutputRequest=JSON.parse(key), plan=await preflight(snapshot);
    if (this.generation!==generation) return undefined;
    if (!plan.canInstall || !plan.destination || !validSettings(plan,snapshot.cuts.length+1)) throw Error(plan.loaderNotice || 'Invalid installation plan');
    this.approval={key,request:{...snapshot,...settingsFrom(plan)},plan}; return plan;
  }
  take(request:OutputRequest) {
    const approval=this.approval; this.clear();
    if (!approval || approval.key!==JSON.stringify(request)) return undefined;
    return {...approval.request,expectedDestination:approval.plan.destination};
  }
}
