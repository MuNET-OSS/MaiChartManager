export interface UnitySongState { time: number; playing: boolean }

type UnitySource = AudioBufferSourceNode & {
  // Attached by this Unity WebGL build. Its pitch setter also resets the clock origin.
  estimatePlaybackPosition?: () => number;
};

/** 仅在拆谱面板打开时观察同一 Unity 播放器的歌曲音轨。
 * 停播时拖动 Unity 内置滑块不会发出音频事件，下一次播放才会报告新位置。 */
export function installUnityClock(duration: number, onState: (state: UnitySongState) => void): () => void {
  if (!Number.isFinite(duration) || duration <= 0 || typeof AudioBufferSourceNode === 'undefined') return () => {};
  const proto = AudioBufferSourceNode.prototype, nativeStart = proto.start, nativeStop = proto.stop;
  type Track = { node: UnitySource; when: number; offset: number; stopAt: number; end: () => void };
  let active: Track | undefined, alive = true, frame = 0, frozen = 0;
  let previousTime = -1, previousPlaying = false;
  const clamp = (t: number) => Math.max(0, Math.min(duration, t));
  const position = (t: Track, now: number) => {
    if (now <= t.when) return clamp(t.offset);
    const estimate = t.node.estimatePlaybackPosition?.();
    // For a scheduled stop observed on a later frame, subtract the overshoot at current rate.
    const rate = t.node.playbackRate.value;
    if (estimate !== undefined && Number.isFinite(estimate))
      return clamp(estimate - Math.max(0, t.node.context.currentTime - now) * rate);
    return clamp(t.offset + (now - t.when) * rate);
  };
  const clear = () => {
    if (active) active.node.removeEventListener('ended', active.end);
    active = undefined;
  };
  const flush = () => {
    frame = 0;
    if (!alive) return;
    let playing = false;
    if (active) {
      const t = active, now = t.node.context.currentTime;
      frozen = position(t, Math.min(t.stopAt, now));
      if (now >= t.stopAt) clear();
      else playing = now >= t.when && t.node.context.state === 'running';
    }
    if (playing !== previousPlaying || previousTime !== frozen) {
      previousTime = frozen; previousPlaying = playing;
      onState({time: frozen, playing});
    }
    if (active) schedule();
  };
  function schedule() { if (alive && !frame) frame = requestAnimationFrame(flush); }
  const start: typeof nativeStart = function(this: UnitySource, ...args) {
    const result = nativeStart.apply(this, args);
    // Unity 给音源挂载估计函数；排除试听音源及短打击音。
    if (!alive || typeof this.estimatePlaybackPosition !== 'function' || !this.buffer || Math.abs(this.buffer.duration - duration) > .025) return result;
    clear();
    const when = Math.max(this.context.currentTime, args[0] || 0), offset = args[1] || 0;
    const t: Track = { node:this, when, offset, stopAt:Infinity, end:() => {
      if (active !== t) return; // stale ended from a preceding stop/seek
      frozen = Number.isFinite(t.stopAt) ? position(t, Math.min(this.context.currentTime, t.stopAt)) : duration;
      clear(); schedule();
    } };
    this.addEventListener('ended', t.end); active = t; schedule();
    return result;
  };
  const stop: typeof nativeStop = function(this: UnitySource, ...args) {
    const result = nativeStop.apply(this, args);
    if (active?.node === this) {
      const now = this.context.currentTime;
      active.stopAt = Math.max(now, args[0] || 0);
      if (active.stopAt <= now) { frozen = position(active, now); clear(); }
      schedule();
    }
    return result;
  };
  proto.start = start; proto.stop = stop; schedule();
  return () => {
    alive = false; cancelAnimationFrame(frame); clear();
    if (proto.start === start) proto.start = nativeStart;
    if (proto.stop === stop) proto.stop = nativeStop;
  };
}
