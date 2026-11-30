// Same-origin communication only between the existing preview page and its split editor.
// No audio is created here: song playback and all judgement sounds belong to Majdata.
export const splitPreviewChannel = 'mcm-split-preview-v1';
export interface PreviewTime {time: number; playing: boolean}
export type PreviewNotice = {kind:'clock'; state:PreviewTime} | {kind:'mark'} | {kind:'ready'} | {kind:'position-unknown'} | {kind:'error'; text:string};
export interface NativePreviewActions { toggle():void; stop():void; seek?(seconds:number, resume:boolean):boolean | Promise<boolean> }
export type PreviewWindow = Window & {mcmSplitActions?:NativePreviewActions};
export function tellEditor(event:PreviewNotice) {
  if (window.parent !== window) window.parent.postMessage({channel:splitPreviewChannel, ...event},location.origin);
}
