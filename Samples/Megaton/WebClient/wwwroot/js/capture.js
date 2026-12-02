// TEST CODE. Steps a page that shows a recorded match (?megaton-replay) through it one video frame at a time, for
// the video scenario (ClientTesting/Autoplay/VideoScenario.cs): the test process imports this module and takes a
// screenshot after each showFrame (WebClient.Tests/Autoplay/WebClientLauncher.cs). Nothing imports it in normal play.
// See docs/video-capture.md.
//
// Every part of the page that moves with time follows the capture's clock, frame / 60 seconds: the match, through
// the client's playback of the recording (ClientCore's MatchReplay); the globe, through globe.js's manual time; and
// the CSS animations of the screens, which this module pauses and sets to the clock.

import * as globe from './globe.js';

const framesPerSecond = 60;

// The capture's time at which each CSS animation started: the frame it was first seen in.
const animationStarts = new WeakMap();

const nextAnimationFrame = () => new Promise(resolve => requestAnimationFrame(() => resolve()));

/** How many frames the recorded match has. */
export function getFrameCount() {
  return DotNet.invokeMethodAsync('WebClient', 'GetReplayFrameCount');
}

/**
 * Whether the page is ready for the first frame: it shows the match screen and its globe has had a scene. Before
 * that, the recording, the globe or the screens are still loading.
 */
export async function isReady() {
  const shownFrame = await DotNet.invokeMethodAsync('WebClient', 'GetShownReplayFrame');
  return shownFrame >= 0 && document.querySelector('.match') !== null && globe.isShowingScene();
}

/**
 * Shows frame `frame` of the recorded match, and resolves when the page shows it: the screens rendered, the globe
 * drawn and every CSS animation set to the frame's time.
 */
export async function showFrame(frame) {
  const timeMs = frame * 1000 / framesPerSecond;
  // The globe reads each scene's tick against its clock when the scene arrives, so the clock is set first.
  globe.setTime(timeMs);
  await DotNet.invokeMethodAsync('WebClient', 'ShowReplayFrame', frame);
  // The client shows the frame in its next frame, which runs on an animation frame: the presenter, the globe's
  // scene and the screens' render.
  while (await DotNet.invokeMethodAsync('WebClient', 'GetShownReplayFrame') !== frame)
    await nextAnimationFrame();
  setAnimations(timeMs);
  globe.renderFrame();
}

/** Pauses every CSS animation and transition on the page, and sets each to how long it has run at `timeMs`. */
function setAnimations(timeMs) {
  for (const animation of document.getAnimations()) {
    if (!animationStarts.has(animation)) {
      animationStarts.set(animation, timeMs);
      animation.pause();
    }
    animation.currentTime = timeMs - animationStarts.get(animation);
  }
}
