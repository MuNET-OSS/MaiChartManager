import { defineComponent, ref } from "vue";
import { Button } from "@munet/ui";
import SelectFileTypeTip from "./SelectFileTypeTip";
import { LicenseStatus, MessageLevel } from "@/client/apiGen";
import CheckingModal from "./CheckingModal";
import api, { getUrl } from "@/client/api";
import { addVersionList, genreList, globalCapture, isReadOnlyDir, selectedADir, selectMusicId, updateMusicList, version as appVersion } from "@/store/refs";
import { appSettings } from "@/store/settings";
import ErrorDisplayIdInput from "./ErrorDisplayIdInput";
import ImportStepDisplay from "./ImportStepDisplay";
import { useStorage } from "@vueuse/core";
import { captureException } from "@sentry/vue";
import { fetchEventSource } from "@microsoft/fetch-event-source";
import { handleSseOpen } from "@/utils/sseOpen";
import { defaultSavedOptions, defaultTempOptions, dummyMeta, IMPORT_STEP, ImportChartMessageEx, ImportMeta, STEP } from "./types";
import getNextUnusedMusicId from "@/utils/getNextUnusedMusicId";
import { useI18n } from 'vue-i18n';
import { createImportFatal, createVideoConvertWarning, getCaptureTarget, isAbortError } from "./importErrors";
import tryGetFile, { tryGetFileHandle } from "@/utils/tryGetFile";
import { ImportDirectory } from "@/utils/importDirectory";
import { pickDirectory } from "@/utils/pickDirectory";
import { pickFiles } from "@/utils/pickFile";
import { OpenedZipCharts, openZipImportCharts, ZIP_IMPORT_ACCEPT, ZipEncryptedError } from "@/utils/zipImportDirectory";

export type ImportSource = ImportDirectory | File;

export let startProcess = (_source?: ImportSource | ImportSource[]) => { }
export let startProcessZip = async () => { }

export default defineComponent({
  setup() {
    const savedOptions = useStorage('importMusicOptions', defaultSavedOptions, undefined, { mergeDefaults: true });
    const tempOptions = ref({ ...defaultTempOptions });
    const step = ref(STEP.none);
    const errors = ref<ImportChartMessageEx[]>([]);
    const modalResolve = ref<(qwq?: any) => any>(() => {
    });
    const modalReject = ref<Function>();
    const meta = ref<ImportMeta[]>([]);
    const currentProcessing = ref<ImportMeta>(dummyMeta);
    const currentMovieProgress = ref(0);
    const { t } = useI18n();

    const closeModal = () => {
      step.value = STEP.none;
      modalReject.value && modalReject.value({ name: 'AbortError' });
    }

    const prepareFolder = async (dir: ImportDirectory, id: number) => {
      try {
        let reject = false;

        const maidata = await tryGetFile(dir, 'maidata.txt');
        if (!maidata) {
          reject = true;
          errors.value.push({ level: MessageLevel.Fatal, message: t('chart.import.error.noMaidata'), name: dir.name });
        }
        const track = await tryGetFileHandle(dir, 'track.mp3') || await tryGetFileHandle(dir, 'track.wav') || await tryGetFileHandle(dir, 'track.ogg');
        if (!track) {
          reject = true;
          errors.value.push({ level: MessageLevel.Fatal, message: t('chart.import.error.noAudio'), name: dir.name });
        }
        const bg = await tryGetFile(dir, 'bg.jpg') || await tryGetFile(dir, 'bg.png') || await tryGetFile(dir, 'bg.jpeg');
        if (!bg) {
          errors.value.push({ level: MessageLevel.Warning, message: t('chart.import.error.noBackground'), name: dir.name });
        }
        let movie = await tryGetFileHandle(dir, 'pv.mp4') || await tryGetFileHandle(dir, 'mv.mp4') || await tryGetFileHandle(dir, 'bg.mp4');
        if (movie && appVersion.value?.license !== LicenseStatus.Active) {
          movie = undefined;
          errors.value.push({ level: MessageLevel.Warning, message: t('chart.import.error.convertPaidFeature'), name: dir.name, isPaid: true });
        }

        let first = 0, chartPaddings, name = dir.name, isDx = false, previewTime = undefined;
        let maidataLevels: number[] = [];
        if (maidata) {
          const checkRet = (await api.ImportChartCheck({ file: maidata })).data;
          reject = reject || !checkRet.accept;
          errors.value.push(...(checkRet.errors || []).map(it => ({ ...it, name: dir.name })));
          first = checkRet.first!;
          chartPaddings = checkRet.chartPaddings!;
          errors.value.push({ first, chartPaddings, name: dir.name });
          // 为了本地的错误和远程的错误都显示本地的名称，这里在修改 name
          name = checkRet.title!;
          if (checkRet.isDx) id += 1e4;
          isDx = checkRet.isDx!;
          if (checkRet.previewTime) previewTime = checkRet.previewTime
          maidataLevels = checkRet.maidataLevels ?? [];
        }

        if (!reject) {
          const utageMapping = maidataLevels.length >= 2 ? {
            isDoublePlayer: false,
            basicLevel: maidataLevels[0],
            leftLevel: maidataLevels[0],
            rightLevel: maidataLevels[1],
          } : undefined;
          meta.value.push({
            id, maidata, bg, track, chartPaddings, name, first, movie, isDx, previewTime,
            maidataLevels, utageMapping,
            importStep: IMPORT_STEP.start,
          })
        }
        return !reject;
      } catch (e) {
        if (isAbortError(e)) throw e;
        errors.value.push(createImportFatal(e, dir.name));
        return false;
      }
    }

    // 导入一旦开始就把目标目录固定下来：中途切目录（尤其是切到只读的 A000）
    // 也不能把写操作带偏，所有写入都用这个快照
    let importDir = selectedADir.value;
    // 覆盖选文件与检查/导入全流程，阻止点击或拖拽并发重入
    let isImporting = false;

    const uploadMovie = (id: number, movie: File, offset: number) => new Promise<void>((resolve, reject) => {
      currentMovieProgress.value = 0;
      const body = new FormData();
      body.append('padding', offset.toString());
      body.append('file', movie);
      body.append('file', movie);
      const controller = new AbortController();
      fetchEventSource(getUrl(`SetMovieApi/${importDir}/${id}`), {
        signal: controller.signal,
        method: 'PUT',
        body,
        onopen: handleSseOpen,
        onerror(e) {
          reject(e);
          controller.abort();
          throw new Error("disable retry onerror");
        },
        onclose() {
          reject(new Error("EventSource Close"));
          controller.abort();
          throw new Error("disable retry onclose");
        },
        openWhenHidden: true,
        onmessage: (e) => {
          switch (e.event) {
            case 'Progress':
              currentMovieProgress.value = parseInt(e.data);
              break;
            case 'Success':
              resolve();
              controller.abort();
              currentMovieProgress.value = 0;
              break;
            case 'Error':
              reject(new Error(e.data));
              controller.abort();
              currentMovieProgress.value = 0;
              break;
          }
        }
      });
    })

    const processMusic = async (music: ImportMeta) => {
      try {
        music.importStep = IMPORT_STEP.create;

        const createRet = (await api.AddMusic(music.id, importDir)).data;
        if (createRet) throw new Error(createRet);

        music.importStep = IMPORT_STEP.chart;
        const res = (await api.ImportChart({
          file: music.maidata,
          id: music.id,
          ignoreLevelNum: tempOptions.value.ignoreLevel,
          genreId: savedOptions.value.genreId,
          addVersionId: savedOptions.value.addVersionId,
          version: savedOptions.value.version,
          shift: tempOptions.value.shift,
          ...(music.utageMapping ? {
            utageDoublePlayer: music.utageMapping.isDoublePlayer,
            utageBasicLevel: music.utageMapping.basicLevel,
            utageLeftLevel: music.utageMapping.leftLevel,
            utageRightLevel: music.utageMapping.rightLevel,
          } : {}),
          debug: import.meta.env.DEV,
          assetDir: importDir,
        })).data;

        errors.value.push(...res.errors!.map(it => ({ ...it, name: music.name })));
        if (res.fatal) {
          try {
            await api.DeleteMusic(music.id, importDir);
          } catch {
          }
          return;
        }

        music.importStep = IMPORT_STEP.music;
        let chartPadding = music.chartPaddings?.[tempOptions.value.shift]!;
        // 参见Services/MaidataImportService.cs:CalcChartPadding 中的注释，
        // 音频上应该应用的延迟audioPadding = 谱面上应用的延迟chartPadding - &first
        let audioPadding = chartPadding - music.first;

        const trackFile = await music.track!.getFile();
        await api.SetAudio(music.id, importDir, { file: trackFile, padding: audioPadding, ignoreGapless: !!tempOptions.value.ignoreGapless });
        if (music.previewTime) {
          // 因为&demo_seek和&demo_len都是相对于原始音源的，所以这里的时间必须要扣掉上面SetAudio时应用的padding。
          // 根据SetAudioApi的定义，padding为正表示歌曲前面被加了空白，因此原本的预览段在新的裁剪后的音频中的位置也要相应后移；padding为负反之。
          // 因此，直接给startTime和endTime都加上audioPadding即可。
          music.previewTime.startTime! += audioPadding;
          music.previewTime.endTime! += audioPadding
          await api.SetAudioPreview(music.id, music.previewTime);
        }

        if (music.movie && !tempOptions.value.disableBga) {
          currentMovieProgress.value = 0;
          music.importStep = IMPORT_STEP.movie;
          try {
            const movieFile = await music.movie.getFile();
            await uploadMovie(music.id, movieFile, audioPadding);
          } catch (e) {
            errors.value.push(createVideoConvertWarning(e, music.name, t('chart.import.error.videoConvertFailed'), t('error.unknown')));
          }
        }

        music.importStep = IMPORT_STEP.jacket;
        if (music.bg) await api.SetMusicJacket(music.id, importDir, { file: music.bg });

        music.importStep = IMPORT_STEP.finish;
      } catch (e) {
        console.log(music, e)
        captureException(getCaptureTarget(e), {
          tags: {
            context: t('chart.import.error.importError'),
            step: music.importStep,
          }
        })
        errors.value.push(createImportFatal(e, music.name));
        if (music.importStep !== IMPORT_STEP.create) {
          // 如果是在创建乐曲这步就挂了，说明乐曲XML没有创建成功，则不需要删除乐曲。
          // 否则，在ID冲突的情况下，会把原本的乐曲给删除掉，见 https://github.com/MuNET-OSS/MaiChartManager/issues/34
          try {
            await api.DeleteMusic(music.id, importDir);
          } catch {
          }
        }
      }
    }

    startProcessZip = async () => {
      if (isReadOnlyDir.value || isImporting || step.value !== STEP.none) return;
      isImporting = true;
      let files: File[];
      try {
        files = await pickFiles(ZIP_IMPORT_ACCEPT);
      } catch {
        isImporting = false;
        return;
      }
      if (!files.length) {
        isImporting = false;
        return;
      }
      await runProcess(files);
    }

    startProcess = async (source?: ImportSource | ImportSource[]) => {
      // A000 只读或已有导入流程进行中：拖拽和按钮都要挡住
      if (isReadOnlyDir.value || isImporting || step.value !== STEP.none) return;
      isImporting = true;
      await runProcess(source);
    }

    const runProcess = async (source?: ImportSource | ImportSource[]) => {
      importDir = selectedADir.value;
      let id = getNextUnusedMusicId();
      const usedIds = [] as number[];
      const openedZips: OpenedZipCharts[] = [];
      const closeOpenedZips = async () => {
        const list = openedZips.splice(0);
        await Promise.allSettled(list.map(zip => zip.close()));
      };
      errors.value = [];
      tempOptions.value = { ...defaultTempOptions, ignoreLevel: appSettings.value.ignoreLevel, disableBga: appSettings.value.disableBga };
      step.value = source ? STEP.checking : STEP.selectFile;
      meta.value = [];
      currentProcessing.value = dummyMeta;
      try {
        let resolvedSource = source;
        if (!resolvedSource) {
          // pickDirectory：支持 showDirectoryPicker 时返回真实 handle，否则用 webkitdirectory 适配器
          resolvedSource = await pickDirectory({
            id: 'maidata-dir',
            startIn: 'downloads',
          });
        }
        step.value = STEP.checking;

        const sources = Array.isArray(resolvedSource) ? resolvedSource : [resolvedSource];
        const singleDirectory = !Array.isArray(resolvedSource) && !(resolvedSource instanceof File)
          ? resolvedSource
          : undefined;
        const chartDirs: ImportDirectory[] = [];

        // 不再依赖 instanceof FileSystemDirectoryHandle（适配器不是它）。
        // 统一逻辑：单个目录句柄时，先看根目录有没有 maidata.txt，有就当作单首谱面导入；
        // 没有就遍历子目录。ZIP 文件则由 zipImportDirectory 递归查找所有谱面目录。
        if (singleDirectory && await tryGetFileHandle(singleDirectory, 'maidata.txt')) {
          chartDirs.push(singleDirectory);
        } else {
          for (const item of sources) {
            if (item instanceof File) {
              try {
                const opened = await openZipImportCharts(item);
                openedZips.push(opened);
                if (opened.dirs.length) {
                  chartDirs.push(...opened.dirs);
                } else if (sources.length > 1) {
                  errors.value.push({ level: MessageLevel.Warning, message: t('chart.import.error.notFoundImportable'), name: item.name });
                }
              } catch (e) {
                if (e instanceof ZipEncryptedError) {
                  errors.value.push({ level: MessageLevel.Fatal, message: t('chart.import.error.zipEncrypted'), name: item.name });
                } else {
                  errors.value.push(createImportFatal(e, item.name));
                }
              }
            } else if (singleDirectory) {
              for await (const entry of item.values()) {
                if (entry.kind === 'directory') chartDirs.push(entry);
              }
            } else if (item.kind === 'directory') {
              chartDirs.push(item);
            }
          }
        }

        for (const entry of chartDirs) {
          if (await prepareFolder(entry, id)) {
            usedIds.push(id);
            id = getNextUnusedMusicId(usedIds);
          }
        }

        if (!meta.value.length && !errors.value.length)
          throw new Error(t('chart.import.error.notFoundImportable'));

        // 独立模式内置分类从 101 起，默认 savedOptions.genreId=1 不会命中，弹窗前兜底到列表首项
        if (genreList.value.length > 0 && !genreList.value.some(g => g.id === savedOptions.value.genreId)) {
          savedOptions.value.genreId = genreList.value[0].id!;
        }
        if (addVersionList.value.length > 0 && !addVersionList.value.some(v => v.id === savedOptions.value.addVersionId)) {
          savedOptions.value.addVersionId = addVersionList.value[0].id!;
        }

        step.value = STEP.showWarning;

        await new Promise((resolve, reject) => {
          modalResolve.value = resolve;
          modalReject.value = reject;
        });

        step.value = STEP.importing;
        errors.value = [];

        for (const music of meta.value) {
          currentProcessing.value = music;
          // 自带 try 了
          await processMusic(music);
        }

        await updateMusicList();
        selectMusicId.value = meta.value[0].id;

        if (errors.value.length) {
          step.value = STEP.showResultError
        }
      } catch (e) {
        if (isAbortError(e)) return
        // WebKit 的 console 直接 log 异常对象时无法正确转文本，这里显式打印字符串便于定位
        const err = e as any;
        console.log('[imp] FAILED step=' + step.value + ' message=' + String(err?.message ?? err) + ' stack=' + String(err?.stack ?? '(无栈)'));
        globalCapture(e, t('chart.import.error.importErrorGlobal'))
      } finally {
        // 延迟读取的音视频在导入阶段才解压，统一在流程结束时释放 ZipReader 与文件引用
        await closeOpenedZips();
        meta.value = [];
        currentProcessing.value = dummyMeta;
        isImporting = false;
        if (step.value !== STEP.showResultError)
          step.value = STEP.none
      }
    }

    return () => <Button onClick={() => startProcess()} disabled={isReadOnlyDir.value} variant="secondary">
      {t('chart.import.title')}
      <SelectFileTypeTip show={step.value === STEP.selectFile} closeModal={closeModal} />
      <CheckingModal title={t('chart.import.checkingTitle')} show={step.value === STEP.checking} closeModal={closeModal} />
      <ErrorDisplayIdInput show={step.value === STEP.showWarning} closeModal={closeModal} proceed={modalResolve.value!} meta={meta.value} errors={errors.value}
        savedOptions={savedOptions.value} tempOptions={tempOptions.value} />
      <ImportStepDisplay show={step.value === STEP.importing} closeModal={closeModal} current={currentProcessing.value} movieProgress={currentMovieProgress.value} />
      <ErrorDisplayIdInput show={step.value === STEP.showResultError} closeModal={closeModal} proceed={() => {
      }} meta={[]} savedOptions={savedOptions.value} tempOptions={tempOptions.value} errors={errors.value} />
    </Button>;
  }
})
