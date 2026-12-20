/** 使用新版预览器的秒数定位接口，让播放器同时更新谱面、音轨与 PV。 */
export function createUnityControls(send: (objectName: string, methodName: string, value?: number) => void) {
  return {
    toggle: () => { send('GameMain', 'OnPlayPauseButtonClick'); },
    stop: () => { send('GameMain', 'OnStopButtonClick'); },
    /** 乐曲加载后调用，传入实际时长范围内的秒数。 */
    seek: (seconds: number, resume = false): boolean => {
      if (!Number.isFinite(seconds) || seconds < 0) return false;
      // WebSeek 会保持原播放状态；点选切点时才需要先暂停。
      if (!resume) send('GameMain', 'OnStopButtonClick');
      send('GameMain', 'WebSeek', seconds);
      return true;
    },
  };
}
