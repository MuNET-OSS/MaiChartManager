import type { WindowSpec } from './timing';

/** 全曲和分段共用一个 Web Audio 时钟。增益和停止均在音频线程调度，不依赖 RAF。 */
export class SplitPlayer {
  private source?: AudioBufferSourceNode;
  private gain?: GainNode;
  private started = 0;
  private offset = 0;
  private end = 0;
  constructor(readonly context: AudioContext, readonly buffer: AudioBuffer) {}
  get playing() { return !!this.source; }
  get position() { return this.source ? Math.min(this.end, this.offset + Math.max(0, this.context.currentTime - this.started)) : this.offset; }
  stop() {
    this.offset = this.position;
    if (this.source) { this.source.onended = null; this.source.stop(); this.source.disconnect(); }
    this.gain?.disconnect(); this.source = undefined; this.gain = undefined;
  }
  seek(seconds: number) { this.stop(); this.offset = Math.min(this.buffer.duration, Math.max(0, seconds)); }
  play(w: WindowSpec) {
    this.stop();
    if (w.end <= w.start) return;
    const s = this.context.createBufferSource(), gain = this.context.createGain(), now = this.context.currentTime;
    s.buffer = this.buffer; s.connect(gain); gain.connect(this.context.destination);
    gain.gain.setValueAtTime(w.fadeIn > 0 ? 0 : 1, now);
    if (w.fadeIn > 0) gain.gain.linearRampToValueAtTime(1, now+w.fadeIn);
    if (w.fadeOut > 0) { gain.gain.setValueAtTime(1, now+w.end-w.start-w.fadeOut); gain.gain.linearRampToValueAtTime(0, now+w.end-w.start); }
    this.started = now; this.offset = w.start; this.end = w.end; this.gain = gain; this.source = s;
    s.onended = () => { if (this.source !== s) return; this.offset = w.end; this.source = undefined; this.gain = undefined; s.disconnect(); gain.disconnect(); };
    s.start(now, w.start, w.end-w.start);
  }
}
