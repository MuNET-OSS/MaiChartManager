import { defineComponent } from 'vue';
import { useI18n } from 'vue-i18n';
import { Button, Popover } from '@munet/ui';
import { sidebarActive, version } from '@/store/refs';
import { systemStatus } from '@/store/systemStatus';

export default defineComponent({
  setup() {
    const { t } = useI18n();

    return () => (
      <Popover trigger="hover" offset={6}>
        {{
          trigger: () => (
            <div
              class="inline-flex items-center gap-1 px-1.5 h-5 rounded cursor-pointer hover:bg-black/5 transition-colors shrink-0"
              onClick={() => (sidebarActive.value = 'settings')}
            >
              <span class="font-medium">
                {version.value?.gameVersion ? `1.${version.value.gameVersion}` : '—'}
              </span>
            </div>
          ),
          default: () => (
            <div class="flex flex-col gap-2 min-w-60 max-w-90 p-1 text-xs">
              <div class="flex items-center gap-2">
                <span class="op-60 shrink-0">{t('about.gameVersion')}</span>
                <span class="font-medium">
                  {version.value?.gameVersion ? `1.${version.value.gameVersion}` : '—'}
                </span>
              </div>
              <div class="flex items-start gap-2">
                <span class="op-60 shrink-0">{t('settings.gameDirectory')}</span>
                <span class="break-all">{systemStatus.value?.gamePath || '—'}</span>
              </div>
              <div class="flex items-center gap-1.5 pt-1">
                <Button variant="ghost" onClick={() => (sidebarActive.value = 'settings')}>
                  {t('statusBar.switchGameDir')}
                </Button>
              </div>
            </div>
          ),
        }}
      </Popover>
    );
  },
});
