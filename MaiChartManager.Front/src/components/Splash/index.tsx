import { defineComponent, computed, ref, Transition, onMounted } from 'vue';
import rei from './mcm.png'

export default defineComponent({
  props: {
    show: { type: Boolean, required: true },
  },
  setup(props) {
    const hardShow = ref(true);
    setTimeout(() => hardShow.value = false, 100);
    const show = computed(() => hardShow.value || props.show);
    const fontLoaded = ref(false);
    onMounted(() => {
      document.fonts.ready.then(() => fontLoaded.value = true);
    });

    return () => <Transition
      duration={{ enter: 200, leave: 500 }}
      enterActiveClass="transition-opacity duration-200 transition-ease-in-out"
      enterFromClass="opacity-0"
      enterToClass="opacity-100"
      leaveActiveClass="transition-opacity duration-500 transition-ease-in-out"
      leaveFromClass="opacity-100"
      leaveToClass="opacity-0"
    >
      {/* z-55：覆盖窄屏底部导航栏（z-50），同时低于 @munet/ui Modal（z-58 起）以免遮挡错误弹窗；并拦截拖拽防止穿透到 DragDropDispatcher */}
      {show.value && <div
        class="fixed inset-0 bg-[oklch(0.95_0.01_var(--hue))] flex flex-col items-center justify-center gap-14 z-55"
        onDragover={(e: DragEvent) => { e.preventDefault(); e.stopPropagation(); }}
        onDrop={(e: DragEvent) => { e.preventDefault(); e.stopPropagation(); }}
      >
        <img src={rei} alt="Rei" class="h-65" />
        <div class="flex items-center gap-3 op-90">
          <span class="i-mdi-loading animate-spin text-2xl" />
          Loading Data...
        </div>
      </div>}
    </Transition>;
  },
});
