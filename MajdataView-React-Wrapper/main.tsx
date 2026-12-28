import { StrictMode } from 'react';
import { createRoot } from 'react-dom/client';
import MajView from '@majdata/majview';
import './index.css';

declare global {
  var backendUrl: string | undefined;
}

function getApiUrl(path: string) {
  const base = globalThis.backendUrl ?? location.origin;
  return new URL(`/MaiChartManagerServlet/${path}`, base).toString();
}

const skinBase = import.meta.env.BASE_URL;
const previewTitle = new URLSearchParams(location.search).get('_mcmTitle');
if (previewTitle) document.title = previewTitle;

function readPreview() {
  const query = new URLSearchParams(location.search);
  const assetDir = query.get('assetDir') ?? '';
  const songId = query.get('songId') ?? '';
  const level = query.get('level') ?? '';
  if (!assetDir || !/^\d+$/.test(songId) || !/^\d+$/.test(level)) return null;

  const chartUrl = new URL(getApiUrl(`ChartPreviewApi/${assetDir}/${songId}/${level}`));
  const side = query.get('side');
  if (side === 'L' || side === 'R') chartUrl.searchParams.set('side', side);

  return {
    songId,
    chartUrl: chartUrl.toString(),
    trackUrl: getApiUrl(`GetMusicWavApi/${songId}`),
    jacketUrl: getApiUrl(`GetJacketApi/${assetDir}/${songId}`),
    videoUrl: getApiUrl(`GetPreviewMovieApi/${songId}`),
  };
}

const preview = readPreview();

function App() {
  if (!preview) {
    return <main className="grid h-dvh place-items-center text-white">缺少谱面参数。</main>;
  }

  return (
    <main className="h-dvh w-screen">
      <MajView
        chartUrl={preview.chartUrl}
        trackUrl={preview.trackUrl}
        videoUrl={preview.videoUrl}
        cover={preview.jacketUrl}
        skinBase={skinBase}
        level={0}
        showJudgementText={false}
        gestures
        shortcuts
      />
    </main>
  );
}

createRoot(document.getElementById('root')!).render(
  <StrictMode>
    <App />
  </StrictMode>,
);
