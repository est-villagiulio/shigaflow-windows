// Shigaflow audio detection. Runs inside the page itself (manifest "world": "MAIN") because many music sites
// create their <audio> element in script and never add it to the page, so the normal extension world cannot see
// it. It only reports "something audible started playing" to audio_button.js; it changes nothing on the page.
(() => {
  "use strict";
  if (window.__shigaflowAudioHook) return;
  try { Object.defineProperty(window, "__shigaflowAudioHook", { value: true }); } catch { window.__shigaflowAudioHook = true; }
  if (typeof HTMLMediaElement === "undefined") return;

  const watched = new WeakSet();

  function report(el) {
    try {
      if (!(el instanceof HTMLMediaElement)) return;
      // Real video (with a picture) belongs to the video button.
      if (el instanceof HTMLVideoElement && el.videoWidth > 0) return;
      if (el.muted) return;
      const duration = el.duration;
      const live = duration === Infinity;
      // Interface sounds (clicks, notifications) are not tracks.
      if (!live && Number.isFinite(duration) && duration < 10) return;
      window.postMessage({
        source: "shigaflow-audio",
        type: "playing",
        src: el.currentSrc || el.src || "",
        live,
        duration: Number.isFinite(duration) ? duration : 0
      }, "*");
    } catch { /* never break the page */ }
  }

  function watch(el) {
    if (watched.has(el)) return;
    watched.add(el);
    el.addEventListener("playing", () => report(el), true);
  }

  try {
    const original = HTMLMediaElement.prototype.play;
    HTMLMediaElement.prototype.play = function (...args) {
      try { watch(this); } catch { }
      return original.apply(this, args);
    };
  } catch { /* leave play() alone if it cannot be wrapped */ }

  // Elements that are part of the page and started with their own controls never call play() from script.
  document.addEventListener("playing", (event) => {
    const el = event.target;
    if (el instanceof HTMLMediaElement) { watch(el); report(el); }
  }, true);
})();
