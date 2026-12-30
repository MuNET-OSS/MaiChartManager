import { computed, defineComponent, onBeforeUnmount, ref, watch, type PropType } from 'vue';
import { useI18n } from 'vue-i18n';
import { PresentModeCategory, type DisplayLatencyPointDto } from '@/client/apiGen';
import { formatEventTime } from '@/store/presentMonitor';

const MAX_SLOTS = 60;
const SVG_HEIGHT = 56;
const PAD_TOP = 6;
const PAD_BOTTOM = 6;
const PAD_LEFT = 2;
const PAD_RIGHT = 38;
const GAP_BREAK_MS = 2500;
const REF_FRAME_MS = 16.7;

const getCategoryColor = (category: PresentModeCategory | undefined) => {
  switch (category) {
    case PresentModeCategory.HardwareDirect:
      return '#10b981';
    case PresentModeCategory.DwmComposed:
      return '#f59e0b';
    default:
      return '#9ca3af';
  }
};

interface NormalizedPoint {
  timestampMs: number;
  avgMs: number;
  p95Ms: number;
  category: PresentModeCategory | undefined;
  x: number;
  yAvg: number;
  yP95: number;
}

export default defineComponent({
  name: 'LatencySparkline',
  props: {
    history: {
      type: Array as PropType<DisplayLatencyPointDto[]>,
      required: true,
    },
    running: {
      type: Boolean,
      required: true,
    },
  },
  setup(props) {
    const { t } = useI18n();
    const containerRef = ref<HTMLElement | null>(null);
    const width = ref(600);
    const hoverIndex = ref<number | null>(null);

    let resizeObserver: ResizeObserver | null = null;

    const cleanupObserver = () => {
      resizeObserver?.disconnect();
      resizeObserver = null;
    };

    watch(containerRef, (el) => {
      cleanupObserver();
      if (!el) return;
      const updateWidth = () => {
        const next = Math.floor(el.clientWidth);
        if (next > 0) width.value = next;
      };
      updateWidth();
      resizeObserver = new ResizeObserver(updateWidth);
      resizeObserver.observe(el);
    });

    onBeforeUnmount(cleanupObserver);

    const chart = computed(() => {
      const raw = props.history;
      const n = raw.length;
      const chartWidth = Math.max(100, width.value - PAD_LEFT - PAD_RIGHT);
      const chartHeight = SVG_HEIGHT - PAD_TOP - PAD_BOTTOM;
      const stepX = chartWidth / Math.max(1, MAX_SLOTS - 1);

      let maxVal = 0;
      for (const p of raw) {
        const avg = p.avgMs ?? 0;
        const p95 = p.p95Ms ?? 0;
        if (avg > maxVal) maxVal = avg;
        if (p95 > maxVal) maxVal = p95;
      }

      const yMax = Math.max(33.3, Math.ceil((maxVal * 1.15) / 10) * 10);
      const toY = (val: number) => {
        const clamped = Math.max(0, Math.min(yMax, val));
        return PAD_TOP + chartHeight - (clamped / yMax) * chartHeight;
      };

      const points: NormalizedPoint[] = raw.map((p, i) => {
        const slot = MAX_SLOTS - n + i;
        const avgMs = p.avgMs ?? 0;
        const p95Ms = p.p95Ms ?? 0;
        return {
          timestampMs: p.timestampMs ?? 0,
          avgMs,
          p95Ms,
          category: p.category,
          x: PAD_LEFT + slot * stepX,
          yAvg: toY(avgMs),
          yP95: toY(p95Ms),
        };
      });

      const avgSegments: Array<{ x1: number; y1: number; x2: number; y2: number; color: string }> = [];
      const isolatedPoints: NormalizedPoint[] = [];
      const p95Paths: string[] = [];

      let currentP95Run: string[] = [];
      for (let i = 0; i < points.length; i++) {
        const curr = points[i];
        const prev = i > 0 ? points[i - 1] : null;
        const next = i < points.length - 1 ? points[i + 1] : null;

        const connectedToPrev = prev != null && curr.timestampMs - prev.timestampMs <= GAP_BREAK_MS;
        const connectedToNext = next != null && next.timestampMs - curr.timestampMs <= GAP_BREAK_MS;

        if (connectedToPrev && prev != null) {
          avgSegments.push({
            x1: prev.x,
            y1: prev.yAvg,
            x2: curr.x,
            y2: curr.yAvg,
            color: getCategoryColor(curr.category),
          });
          currentP95Run.push(`L ${curr.x.toFixed(1)} ${curr.yP95.toFixed(1)}`);
        } else {
          if (currentP95Run.length > 1) {
            p95Paths.push(currentP95Run.join(' '));
          }
          currentP95Run = [`M ${curr.x.toFixed(1)} ${curr.yP95.toFixed(1)}`];
        }

        if (!connectedToPrev && !connectedToNext) {
          isolatedPoints.push(curr);
        }
      }
      if (currentP95Run.length > 1) {
        p95Paths.push(currentP95Run.join(' '));
      }

      const refY = toY(REF_FRAME_MS);
      const showRefLabel = refY - PAD_TOP >= 12;

      return {
        yMax,
        refY,
        showRefLabel,
        stepX,
        points,
        avgSegments,
        isolatedPoints,
        p95Paths,
      };
    });

    const hoveredPoint = computed(() => {
      const idx = hoverIndex.value;
      if (idx == null) return null;
      return chart.value.points[idx] ?? null;
    });

    const handleMouseMove = (ev: MouseEvent) => {
      const el = containerRef.value;
      const pts = chart.value.points;
      if (!el || pts.length === 0) {
        hoverIndex.value = null;
        return;
      }

      const rect = el.getBoundingClientRect();
      const x = ev.clientX - rect.left;
      let nearestIdx = -1;
      let nearestDist = Infinity;

      for (let i = 0; i < pts.length; i++) {
        const dist = Math.abs(pts[i].x - x);
        if (dist < nearestDist) {
          nearestDist = dist;
          nearestIdx = i;
        }
      }

      // 容差控制在 1 个槽位宽度内，避免鼠标停在空白历史区仍吸附到远处点
      hoverIndex.value = nearestIdx >= 0 && nearestDist <= Math.max(8, chart.value.stepX)
        ? nearestIdx
        : null;
    };

    const handleMouseLeave = () => {
      hoverIndex.value = null;
    };

    return () => {
      if (props.history.length === 0 && !props.running) return null;

      const c = chart.value;
      const hovered = hoveredPoint.value;
      const yMaxLabel = Number.isInteger(c.yMax) ? `${c.yMax}ms` : `${c.yMax.toFixed(0)}ms`;

      return (
        <div class="px-4 py-2 border-b border-b-solid border-b-[oklch(0.9_0.02_var(--hue))] shrink-0">
          <div class="flex items-center justify-between gap-2 mb-1 text-xs">
            <div class="flex items-center gap-3 min-w-0">
              <span class="op-60 shrink-0">{t('presentMonitor.latencyTrend')}</span>
              <span class="inline-flex items-center gap-1 op-60 shrink-0">
                <span class="w-1.5 h-1.5 rounded-full bg-emerald-500" />
                <span>{t('presentMonitor.stateHardwareDirect')}</span>
              </span>
              <span class="inline-flex items-center gap-1 op-60 shrink-0">
                <span class="w-1.5 h-1.5 rounded-full bg-amber-500" />
                <span>{t('presentMonitor.stateDwmComposed')}</span>
              </span>
            </div>
            {hovered && (
              <span class="font-mono text-11px tabular-nums op-75 shrink-0">
                {formatEventTime(hovered.timestampMs)} · {hovered.avgMs.toFixed(1)} ms (P95 {hovered.p95Ms.toFixed(1)} ms)
              </span>
            )}
          </div>

          <div
            ref={containerRef}
            class="relative h-56px w-full select-none"
            onMousemove={handleMouseMove}
            onMouseleave={handleMouseLeave}
          >
            {c.points.length === 0 ? (
              <div class="h-full flex items-center justify-center text-xs op-45">
                {t('presentMonitor.waitingLatency')}
              </div>
            ) : (
              <svg width={width.value} height={SVG_HEIGHT} class="block overflow-visible">
                {/* 顶部上限与 16.7ms 参考线 */}
                <line
                  x1={PAD_LEFT}
                  y1={PAD_TOP}
                  x2={width.value - PAD_RIGHT}
                  y2={PAD_TOP}
                  stroke="#94a3b8"
                  stroke-opacity="0.2"
                  stroke-dasharray="2 3"
                  stroke-width="1"
                />
                <text
                  x={width.value - PAD_RIGHT + 4}
                  y={PAD_TOP + 3}
                  font-size="9"
                  fill="#64748b"
                  fill-opacity="0.7"
                >
                  {yMaxLabel}
                </text>

                <line
                  x1={PAD_LEFT}
                  y1={c.refY}
                  x2={width.value - PAD_RIGHT}
                  y2={c.refY}
                  stroke="#94a3b8"
                  stroke-opacity="0.35"
                  stroke-dasharray="3 3"
                  stroke-width="1"
                />
                {c.showRefLabel && (
                  <text
                    x={width.value - PAD_RIGHT + 4}
                    y={c.refY + 3}
                    font-size="9"
                    fill="#64748b"
                    fill-opacity="0.7"
                  >
                    16.7ms
                  </text>
                )}

                {/* P95 虚线 */}
                {c.p95Paths.map((d, i) => (
                  <path
                    key={`p95-${i}`}
                    d={d}
                    fill="none"
                    stroke="#64748b"
                    stroke-opacity="0.35"
                    stroke-dasharray="2 2"
                    stroke-width="1"
                    stroke-linejoin="round"
                    stroke-linecap="round"
                  />
                ))}

                {/* 平均显示延迟折线，按直出/合成着色 */}
                {c.avgSegments.map((seg, i) => (
                  <line
                    key={`avg-${i}`}
                    x1={seg.x1}
                    y1={seg.y1}
                    x2={seg.x2}
                    y2={seg.y2}
                    stroke={seg.color}
                    stroke-width="1.75"
                    stroke-linecap="round"
                  />
                ))}

                {/* 孤立单点 */}
                {c.isolatedPoints.map((pt, i) => (
                  <circle
                    key={`iso-${i}`}
                    cx={pt.x}
                    cy={pt.yAvg}
                    r="2.5"
                    fill={getCategoryColor(pt.category)}
                  />
                ))}

                {/* Hover 引导线与高亮圆点 */}
                {hovered && (
                  <>
                    <line
                      x1={hovered.x}
                      y1={PAD_TOP}
                      x2={hovered.x}
                      y2={SVG_HEIGHT - PAD_BOTTOM}
                      stroke="#475569"
                      stroke-opacity="0.3"
                      stroke-width="1"
                    />
                    <circle
                      cx={hovered.x}
                      cy={hovered.yAvg}
                      r="3"
                      fill={getCategoryColor(hovered.category)}
                      stroke="#ffffff"
                      stroke-width="1"
                    />
                  </>
                )}
              </svg>
            )}
          </div>
        </div>
      );
    };
  },
});
