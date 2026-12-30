import { defineComponent } from "vue";
import AppearanceSection from "./AppearanceSection";
import GameDirectorySection from "./GameDirectorySection";
import ImportOptionsSection from "./ImportOptionsSection";
import AquaMaiSection from "./AquaMaiSection";
import { isStandaloneMode } from "@/store/refs";

export default defineComponent({
  setup() {
    return () => (
      <div class="p-xy h-full of-y-auto cst">
        <AppearanceSection />
        <GameDirectorySection />
        <ImportOptionsSection />
        {!isStandaloneMode.value && <AquaMaiSection />}
      </div>
    );
  },
});
