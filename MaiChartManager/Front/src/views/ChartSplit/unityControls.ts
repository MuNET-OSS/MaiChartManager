/** Commands wired to GameMain's buttons in the bundled Majdata Unity scene.
 * Bind sendMessage to the current, mounted instance. These are actions, not
 * state setters: observe the native player for time/playing state. In
 * particular, stopping does not guarantee that the next play starts at 0.
 * The bundled level0 scene names its song progress GameObject `TargetFPSSlider`.
 * Its TimelineSlider receives time in seconds (not a normalized 0–1 fraction).
 */
export function createUnityControls(send: (objectName: string, methodName: string, value?: number) => void) {
  return {
    toggle: () => { send('GameMain', 'OnPlayPauseButtonClick'); },
    stop: () => { send('GameMain', 'OnStopButtonClick'); },
    /** Call after the song has loaded, with seconds clamped to its actual duration. */
    seek: (seconds: number, resume = false): boolean => {
      if (!Number.isFinite(seconds) || seconds < 0) return false;
      send('GameMain', 'OnStopButtonClick');
      // Mirror the native drag lifecycle: value alone moves a thumb but not the song.
      send('TargetFPSSlider', 'OnDragStart', seconds);
      send('TargetFPSSlider', 'set_value', seconds);
      send('TargetFPSSlider', 'OnDragStop', seconds);
      if (resume) send('GameMain', 'OnPlayPauseButtonClick');
      return true;
    },
  };
}
