import { defineComponent, ref, Transition } from 'vue';
import { useI18n } from 'vue-i18n';
import { useRouter } from 'vue-router';
import api, { isPhotino, isWebView } from '@/client/api';
import { Button, TransitionVertical } from '@munet/ui';

export default defineComponent({
  props: {
    gamePath: { type: String, default: '' },
    pathValid: { type: Boolean, default: false },
    initializing: { type: Boolean, default: false },
  },
  emits: ['update:gamePath', 'update:pathValid', 'update:initializing'],
  setup(props, { emit }) {
    const { t } = useI18n();
    const router = useRouter();
    const pathError = ref('');
    const initializingText = ref('');

    const browseFolder = async () => {
      if (props.initializing) return;
      pathError.value = '';
      emit('update:pathValid', false);
      try {
        const res = await api.OpenFolderDialog();
        if (!res.data) return;
        emit('update:gamePath', res.data);
        await api.SetGamePath(res.data, { save: false });
        emit('update:pathValid', true);
      } catch {
        pathError.value = t('oobe.pathNotValid');
      }
    };

    const startStandalone = async () => {
      if (props.initializing) return;
      pathError.value = '';
      emit('update:pathValid', false);
      try {
        const res = await api.OpenFolderDialog();
        if (!res.data) return;
        emit('update:gamePath', res.data);
        await api.SetStandaloneOptPath(res.data, { save: false });
      } catch {
        pathError.value = t('oobe.pathNotValid');
        return;
      }
      initializingText.value = t('oobe.initializingStandalone');
      emit('update:initializing', true);
      try {
        await api.InitializeGameData();
        // 独立模式强制本机运行，跳过局域网模式页；桌面宿主由后端壳切入主界面，普通/开发浏览器由前端直接导航
        await api.CompleteStandaloneSetup();
        if (!isWebView && !isPhotino) {
          initializingText.value = '';
          emit('update:initializing', false);
          await router.replace('/');
        }
      } catch {
        initializingText.value = '';
        emit('update:initializing', false);
        pathError.value = t('error.initFailed');
      }
    };

    return () => (
      <div class="absolute inset-0 overflow-y-auto">
        <div class="relative flex flex-col items-center justify-center min-h-full gap-6 px-6 py-6 pb-24 box-border">
          <div class="i-mdi-folder-open text-5xl op-40" />
          <div class="text-5 font-bold op-90">{t('oobe.selectGameDir')}</div>
          <div class="text-sm op-60 text-center">{t('oobe.selectGameDirDesc')}</div>
          <div class="flex flex-wrap items-center justify-center gap-3">
            <Button
              onClick={browseFolder}
              disabled={props.initializing}
            >
              {t('oobe.browse')}
            </Button>
            <Button
              variant="secondary"
              onClick={startStandalone}
              disabled={props.initializing}
            >
              {t('oobe.standaloneMode')}
            </Button>
          </div>
          <div>
            <TransitionVertical>
              {props.gamePath && (props.pathValid || pathError.value) && (
                <div class="flex flex-col items-center gap-2">
                  <div class={['text-sm px-4 py-2 rounded-lg', props.pathValid ? 'bg-green-100 text-green-800' : 'bg-red-100 text-red-800']}>
                    {props.pathValid ? t('oobe.selectedPath') : pathError.value}: {props.gamePath}
                  </div>
                </div>
              )}
            </TransitionVertical>
          </div>
          <Transition
            duration={500}
            leaveActiveClass="transition-opacity duration-500 transition-ease-in-out"
            enterActiveClass="transition-opacity duration-500 transition-ease-in-out"
            enterFromClass="opacity-0"
            enterToClass="opacity-100"
            leaveFromClass="opacity-100"
            leaveToClass="opacity-0"
          >
            {props.initializing && <div class="absolute-full flex items-center justify-center bg-[oklch(0.97_0.01_var(--hue)/0.9)] backdrop-blur-sm">
              <div class="flex items-center justify-center h-full text-sm op-60 animate-pulse">{initializingText.value || t('oobe.initializingData')}</div>
            </div>}
          </Transition>
        </div>
      </div>
    );
  },
});
