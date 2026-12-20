import type { Timeline } from './timing';

type Note = Timeline['notes'][number];
const starHead = /^(?:STR|BST|XST|XBS|(?:NM|BR|EX|BX)STR)$/;
// 滑星路径与星头分开绘制，两者经常位于同一拍和轨道。
const slidePath = /^(?:NM|BR|CN)?(?:SI_|SV_|SCL|SCR|SUL|SUR|SXL|SXR|SLL|SLR|SSL|SSR|SF_)$/;
export const headFill = { single: '#ff79b0', each: '#ffda32', star: '#ff79b0' } as const;
export const starPoints = Array.from({length:10}, (_,i) => {
  const a = i*Math.PI/5-Math.PI/2, r = i%2 ? 2.7 : 6.6;
  return `${(r*Math.cos(a)).toFixed(2)},${(r*Math.sin(a)).toFixed(2)}`;
}).join(' ');

export function rollNotes(notes:readonly Note[]) {
  const counts = new Map<number,number>();
  for (const n of notes) if (!slidePath.test(n.kind)) counts.set(n.tick,(counts.get(n.tick) ?? 0)+1);
  return notes.map(n=>{
    const path = slidePath.test(n.kind);
    // 除滑星外，只有 HOLD 和 TOUCH HOLD 有持续时长。
    const hold = !path && n.endTick > n.tick;
    const marker = path ? null : starHead.test(n.kind) ? 'star' : (counts.get(n.tick) ?? 0)>1 ? 'each' : 'single';
    const moveTick = path ? Math.min(n.endTick,Math.max(n.tick,n.slideStartTick ?? n.tick)) : null;
    return {...n, marker, hold, moveTick} as const;
  });
}
