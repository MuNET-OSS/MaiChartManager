export interface Timeline {
  resolution: number; endTick: number;
  tempos: {tick: number; bpm: number}[];
  meters: {tick: number; numerator: number; denominator: number}[];
  notes: {tick: number; endTick: number; lane: number; kind: string; slideStartTick?: number}[];
}
export interface Margins {preBeats: number; postBeats: number; fadeInBeats: number; fadeOutBeats: number}
export interface WindowSpec {start: number; end: number; fadeIn: number; fadeOut: number}

/** MA2 的 resolution 是全音符长度；节拍设置统一按四分音符计数。 */
export function timing(t: Timeline) {
  if (!(t.resolution > 0 && t.endTick > 0 && t.tempos[0]?.tick === 0)) throw Error('Invalid chart timing');
  const quarter = t.resolution / 4;
  let seconds = 0;
  const tempos = t.tempos.map(({tick, bpm}, i, all) => {
    if (!Number.isFinite(bpm) || bpm <= 0 || (i && tick <= all[i-1].tick)) throw Error('Invalid tempo map');
    if (i) seconds += (tick - all[i-1].tick) / quarter * 60 / all[i-1].bpm;
    return {tick, bpm, seconds};
  });
  const at = (value: number, key: 'tick' | 'seconds') => {
    let lo = 0, hi = tempos.length;
    while (lo + 1 < hi) { const m = (lo + hi) >>> 1; if (tempos[m][key] <= value) lo = m; else hi = m; }
    return tempos[lo];
  };
  const atTick = (tick: number) => { const p = at(tick, 'tick'); return p.seconds + (tick-p.tick)/quarter*60/p.bpm; };
  const atSecond = (s: number) => { const p = at(s, 'seconds'); return p.tick + (s-p.seconds)*quarter*p.bpm/60; };
  const snap = (tick: number, division: number) => {
    const anchor = t.meters.filter(m => m.tick <= tick).at(-1)?.tick ?? 0;
    const step = quarter / division;
    return Math.round(anchor + Math.round((tick-anchor)/step)*step);
  };
  const windowFor = (from: number, to: number, duration: number, m: Margins): WindowSpec => {
    const a = Math.min(duration, atTick(from)), b = Math.min(duration, atTick(to));
    const beatIn = 60/at(from, 'tick').bpm, beatOut = 60/at(to, 'tick').bpm;
    const start = Math.max(0, a-m.preBeats*beatIn), end = Math.min(duration, b+m.postBeats*beatOut);
    return {start, end, fadeIn: Math.min(a-start, m.fadeInBeats*beatIn), fadeOut: Math.min(end-b, m.fadeOutBeats*beatOut)};
  };
  return {quarter, atTick, atSecond, snap, windowFor};
}
export function cutIssue(t: Timeline, tick: number, cuts: number[]) {
  if (tick <= 0 || tick >= t.endTick) return 'edge';
  if (cuts.includes(tick)) return 'duplicate';
  if (cuts.length >= 31) return 'limit';
  if (t.notes.some(n => n.tick < tick && n.endTick > tick)) return 'crossing';
  return null;
}
export function formatTime(s: number) {
  const ms = Math.round(s * 1000);
  return `${Math.floor(ms / 60000)}:${String(Math.floor(ms / 1000) % 60).padStart(2, '0')}.${String(ms % 1000).padStart(3, '0')}`;
}
