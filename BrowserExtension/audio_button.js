// Shigaflow audio button: a small pill at the bottom centre of the page that appears once audio has played.
// Click it to get a drop-up list of the tracks played on this page (and a Record button for a live radio stream).
// Only tracks the visitor actually started playing are listed. The toolbar icon switches this off together with
// the video button.
(() => {
  "use strict";
  if (window.__shigaflowAudioButtonInstalled) return;
  window.__shigaflowAudioButtonInstalled = true;
  if (location.protocol !== "http:" && location.protocol !== "https:") return;

  const ENABLED_KEY = "videoButtonEnabled";
  const FORMAT_KEY = "audioFormat";
  const POS_KEY = "audioButtonPos";
  const FORMATS = [["mp3", "MP3"], ["m4a", "M4A"], ["original", "Original"]];
  // A page address that stands for a whole playlist / album must not be used as the address of one track.
  const PLAYLIST_LIKE = /\/(sets|playlist|playlists|album|albums|charts)(\/|$|\?)|[?&]list=/i;

  let enabled = true;
  let format = "mp3";
  let pos = null;            // { left, bottom } in px, once the visitor has dragged the button
  const tracks = new Map();  // key -> { key, title, artist, album, urls, duration }
  let live = null;           // { url, title } when a live stream is playing
  let activeRecordId = "";
  let menuOpen = false;
  let toastTimer = 0;

  const sleep = (ms) => new Promise((resolve) => setTimeout(resolve, ms));

  function send(message) {
    return new Promise((resolve) => {
      try {
        chrome.runtime.sendMessage(message, (response) => {
          void chrome.runtime.lastError;
          resolve(response);
        });
      } catch { resolve(undefined); }
    });
  }

  try {
    chrome.storage.local.get([ENABLED_KEY, FORMAT_KEY, POS_KEY], (result) => {
      void chrome.runtime.lastError;
      enabled = result?.[ENABLED_KEY] !== false;
      if (FORMATS.some(([id]) => id === result?.[FORMAT_KEY])) format = result[FORMAT_KEY];
      const saved = result?.[POS_KEY];
      if (saved && Number.isFinite(saved.left) && Number.isFinite(saved.bottom)) pos = saved;
      refresh();
    });
    chrome.storage.onChanged.addListener((changes, area) => {
      if (area !== "local" || !changes[ENABLED_KEY]) return;
      enabled = changes[ENABLED_KEY].newValue !== false;
      refresh();
    });
  } catch { /* no extension context */ }

  // ----------------------------------------------------------------- tracks

  function cleanText(value) { return String(value || "").replace(/\s+/g, " ").trim(); }

  function cleanPageTitle(title) {
    let text = cleanText(title).replace(/^\(\d+\)\s*/, "").replace(/^[\u25b6\u23f8\u266a\u266b]\s*/, "");
    const base = location.hostname.replace(/^www\./, "").split(".")[0];
    if (base) {
      const escaped = base.replace(/[.*+?^${}()|[\]\\]/g, "\\$&");
      text = text.replace(new RegExp("\\s*[|\\-\\u2013\\u2014\\u00b7:]\\s*[^|\\-\\u2013\\u2014\\u00b7:]*" + escaped + "[^|\\-\\u2013\\u2014\\u00b7:]*$", "i"), "");
    }
    return text.trim();
  }

  function mediaMetadata() {
    try {
      const md = navigator.mediaSession && navigator.mediaSession.metadata;
      if (md) return { title: cleanText(md.title), artist: cleanText(md.artist), album: cleanText(md.album) };
    } catch { }
    return { title: "", artist: "", album: "" };
  }

  // The address of the track that is playing right now, on sites where the page address does not change per track.
  function findTrackPermalink() {
    try {
      if (/(^|\.)soundcloud\.com$/i.test(location.hostname)) {
        const link = document.querySelector("a.playbackSoundBadge__titleLink");
        if (link && link.href) return link.href;
      }
    } catch { }
    return "";
  }

  // Players that load audio through script (blob:) leave their real address in the network log.
  async function recentNetworkAudio(playedAt) {
    const reply = await send({ type: "SHIGAFLOW_GET_MEDIA" });
    const list = Array.isArray(reply?.media) ? reply.media : [];
    const recent = list.filter((m) => (m.kind === "audio" || m.kind === "hls") && Number(m.time) >= playedAt - 5000)
      .sort((a, b) => Number(b.time) - Number(a.time));
    return recent.length ? recent[0].url : "";
  }

  const isHttp = (value) => typeof value === "string" && /^https?:\/\//i.test(value);

  async function onPlaying(data) {
    const playedAt = Date.now();
    await sleep(700); // sites update their now-playing information a moment after playback starts
    if (data.live) await registerLive(isHttp(data.src) ? data.src : "", playedAt);
    else await registerTrack(isHttp(data.src) ? data.src : "", Number(data.duration) || 0, playedAt);
  }

  async function registerTrack(src, duration, playedAt) {
    const meta = mediaMetadata();
    const title = meta.title || cleanPageTitle(document.title);
    const urls = [];
    const permalink = findTrackPermalink();
    if (permalink) urls.push(permalink);
    if (src) urls.push(src);
    else {
      const networkUrl = await recentNetworkAudio(playedAt);
      if (networkUrl) urls.push(networkUrl);
    }
    if (!PLAYLIST_LIKE.test(location.href)) urls.push(location.href);
    const unique = [...new Set(urls.filter(isHttp))];
    if (unique.length === 0 || (!title && !src)) return;

    const key = title ? `t:${title}|${meta.artist}`.toLowerCase() : `u:${unique[0].split("?")[0]}`;
    const existing = tracks.get(key);
    if (existing) {
      // Keep the freshest addresses first (signed addresses expire).
      existing.urls = [...new Set([...unique.filter((u) => u !== location.href), ...existing.urls])].slice(0, 4);
    } else {
      tracks.set(key, { key, title: title || "Track", artist: meta.artist, album: meta.album, urls: unique.slice(0, 4), duration });
    }
    refresh();
  }

  async function registerLive(src, playedAt) {
    let url = src;
    if (!url) url = await recentNetworkAudio(playedAt);
    if (!url) return;
    const meta = mediaMetadata();
    live = { url, title: meta.title || cleanPageTitle(document.title) || "Radio" };
    refresh();
  }

  window.addEventListener("message", (event) => {
    if (event.source !== window) return;
    const data = event.data;
    if (!data || data.source !== "shigaflow-audio" || data.type !== "playing") return;
    void onPlaying(data);
  });

  // ----------------------------------------------------------------- UI (shadow root: page styles cannot touch it)

  const CSS = `
    :host { all: initial; }
    .wrap { position: fixed; display: none; font: 600 12px/1.25 system-ui, "Segoe UI", Roboto, sans-serif; color: #e8edf5; }
    .pill { all: unset; box-sizing: border-box; display: flex; align-items: center; gap: 7px; height: 32px; padding: 0 14px 0 10px;
            border-radius: 16px; background: #68d5c4; color: #101318; box-shadow: 0 2px 10px rgba(0,0,0,.45);
            cursor: pointer; white-space: nowrap; font-weight: 700; user-select: none; touch-action: none; }
    .pill:hover { background: #82e4d4; }
    .pill svg { width: 16px; height: 16px; fill: currentColor; flex: none; }
    .count { min-width: 18px; height: 18px; padding: 0 5px; box-sizing: border-box; border-radius: 9px; background: #101318; color: #68d5c4;
             font-size: 11px; line-height: 18px; text-align: center; }
    .dot { width: 8px; height: 8px; border-radius: 50%; background: #e5484d; flex: none; }
    .menu { position: absolute; left: 0; width: 340px; max-width: calc(100vw - 16px); overflow-y: auto; padding: 6px; border-radius: 12px;
            background: #1b2029; border: 1px solid #384152; box-shadow: 0 8px 24px rgba(0,0,0,.5); box-sizing: border-box; }
    .menu.up { bottom: calc(100% + 8px); }
    .menu.down { top: calc(100% + 8px); }
    .head { display: flex; align-items: center; gap: 8px; padding: 2px 2px 8px; border-bottom: 1px solid #384152; margin-bottom: 4px; }
    .all { all: unset; box-sizing: border-box; flex: 1; text-align: center; padding: 8px 10px; border-radius: 8px; background: #68d5c4;
           color: #101318; font-weight: 700; cursor: pointer; }
    .all:hover { background: #82e4d4; }
    .chips { display: flex; gap: 2px; padding: 2px; border-radius: 8px; background: #2b3445; }
    .chip { all: unset; box-sizing: border-box; padding: 5px 8px; border-radius: 6px; cursor: pointer; font-weight: 600; color: #c4cddb; }
    .chip.on { background: #68d5c4; color: #101318; }
    .row { all: unset; box-sizing: border-box; display: block; width: 100%; padding: 8px 10px; border-radius: 8px; cursor: pointer; }
    .row:hover { background: #2b3445; }
    .row .name { display: block; font-weight: 700; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
    .row .meta { display: block; margin-top: 3px; font-weight: 500; color: #9aa6b8; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
    .rec .name { color: #ff8a8f; }
    .foot { display: flex; align-items: center; justify-content: space-between; gap: 8px; padding: 8px 10px 4px; color: #7f8ba0; font-weight: 500; font-size: 11px; }
    .clear { all: unset; cursor: pointer; color: #9aa6b8; text-decoration: underline; }
    .toast { position: absolute; left: 0; max-width: 340px; padding: 9px 12px; border-radius: 9px; background: #1b2029; color: #e8edf5;
             border: 1px solid #384152; box-shadow: 0 6px 18px rgba(0,0,0,.5); font-weight: 600; line-height: 1.35; box-sizing: border-box; }
    .toast.up { bottom: calc(100% + 8px); }
    .toast.down { top: calc(100% + 8px); }
    .toast.error { border-color: #b4535a; }
  `;

  let host = null, root = null, wrap = null, pill = null, pillLabel = null, pillCount = null, pillDot = null, menuEl = null, toastEl = null;

  function ensureUi() {
    if (host) return;
    host = document.createElement("div");
    host.style.cssText = "all:initial;position:fixed;left:0;top:0;width:0;height:0;z-index:2147483646;";
    root = host.attachShadow({ mode: "closed" });
    try {
      const sheet = new CSSStyleSheet();
      sheet.replaceSync(CSS);
      root.adoptedStyleSheets = [sheet];
    } catch {
      const style = document.createElement("style");
      style.textContent = CSS;
      root.appendChild(style);
    }

    wrap = document.createElement("div");
    wrap.className = "wrap";
    pill = document.createElement("button");
    pill.className = "pill";
    pill.type = "button";
    pill.setAttribute("aria-label", "Shigaflow audio");
    const icon = document.createElementNS("http://www.w3.org/2000/svg", "svg");
    icon.setAttribute("viewBox", "0 0 24 24");
    const path = document.createElementNS("http://www.w3.org/2000/svg", "path");
    path.setAttribute("d", "M12 3v10.55A4 4 0 1 0 14 17V7h4V3z");
    icon.appendChild(path);
    pillDot = document.createElement("span");
    pillDot.className = "dot";
    pillLabel = document.createElement("span");
    pillCount = document.createElement("span");
    pillCount.className = "count";
    pill.append(icon, pillDot, pillLabel, pillCount);
    wrap.appendChild(pill);
    root.appendChild(wrap);

    // Keep clicks on our UI away from the page underneath.
    for (const type of ["click", "mousedown", "mouseup", "dblclick", "contextmenu", "touchstart"]) {
      host.addEventListener(type, (event) => event.stopPropagation());
    }

    // Click opens the list; dragging (more than a few pixels) moves the button and remembers where it was put.
    let drag = null;
    pill.addEventListener("pointerdown", (event) => {
      if (event.button !== 0) return;
      const rect = wrap.getBoundingClientRect();
      drag = { x: event.clientX, y: event.clientY, left: rect.left, bottom: window.innerHeight - rect.bottom, moved: false };
      try { pill.setPointerCapture(event.pointerId); } catch { }
    });
    pill.addEventListener("pointermove", (event) => {
      if (!drag) return;
      const dx = event.clientX - drag.x, dy = event.clientY - drag.y;
      if (!drag.moved && Math.hypot(dx, dy) < 5) return;
      if (!drag.moved) closeMenu();
      drag.moved = true;
      placeAt(drag.left + dx, drag.bottom - dy);
    });
    pill.addEventListener("pointerup", (event) => {
      if (!drag) return;
      const moved = drag.moved;
      drag = null;
      try { pill.releasePointerCapture(event.pointerId); } catch { }
      if (moved) {
        const rect = wrap.getBoundingClientRect();
        pos = { left: Math.round(rect.left), bottom: Math.round(window.innerHeight - rect.bottom) };
        try { chrome.storage.local.set({ [POS_KEY]: pos }); } catch { }
      } else toggleMenu();
    });

    document.addEventListener("pointerdown", (event) => {
      if (menuOpen && !event.composedPath().includes(host)) closeMenu();
    }, true);
    document.addEventListener("keydown", (event) => { if (event.key === "Escape") closeMenu(); }, true);
    window.addEventListener("resize", () => placeAt(null, null));
    window.addEventListener("pagehide", () => {
      // Reloading or leaving the page ends a recording started from it.
      if (activeRecordId) { try { chrome.runtime.sendMessage({ type: "SHIGAFLOW_RECORD_STOP", recordId: activeRecordId }); } catch { } }
    });
  }

  function canShow() {
    if (!enabled || (tracks.size === 0 && !live)) return false;
    // Tiny embedded players have no room for the button.
    if (window !== window.top && (window.innerWidth < 300 || window.innerHeight < 140)) return false;
    return true;
  }

  function placeAt(left, bottom) {
    if (!wrap) return;
    const width = wrap.offsetWidth || 110;
    const height = wrap.offsetHeight || 32;
    if (left === null || bottom === null) {
      if (pos) { left = pos.left; bottom = pos.bottom; }
      else { left = (window.innerWidth - width) / 2; bottom = 90; }
    }
    left = Math.max(4, Math.min(window.innerWidth - width - 4, left));
    bottom = Math.max(4, Math.min(window.innerHeight - height - 4, bottom));
    wrap.style.left = `${Math.round(left)}px`;
    wrap.style.bottom = `${Math.round(bottom)}px`;
    wrap.style.top = "auto";
  }

  function refresh() {
    if (!canShow()) {
      if (wrap) { closeMenu(); wrap.style.display = "none"; }
      return;
    }
    ensureUi();
    const parent = document.documentElement;
    if (host.parentNode !== parent) parent.appendChild(host);
    wrap.style.display = "block";
    pillLabel.textContent = tracks.size === 0 ? "Live radio" : "Audio";
    pillCount.style.display = tracks.size === 0 ? "none" : "";
    pillCount.textContent = String(tracks.size);
    pillDot.style.display = activeRecordId ? "" : "none";
    placeAt(null, null);
    if (menuOpen) renderMenu();
  }

  function closeMenu() {
    menuOpen = false;
    if (menuEl) { menuEl.remove(); menuEl = null; }
  }

  function toggleMenu() {
    if (menuOpen) { closeMenu(); return; }
    clearToast();
    menuOpen = true;
    renderMenu();
  }

  function clearToast() {
    if (toastTimer) { clearTimeout(toastTimer); toastTimer = 0; }
    if (toastEl) { toastEl.remove(); toastEl = null; }
  }

  function toast(text, isError = false) {
    if (!wrap) return;
    clearToast();
    closeMenu();
    const rect = wrap.getBoundingClientRect();
    toastEl = document.createElement("div");
    toastEl.className = `toast ${rect.top > window.innerHeight / 2 ? "up" : "down"}${isError ? " error" : ""}`;
    toastEl.textContent = text;
    wrap.appendChild(toastEl);
    toastTimer = setTimeout(clearToast, isError ? 6500 : 4500);
  }

  function formatDuration(seconds) {
    if (!Number.isFinite(seconds) || seconds <= 0) return "";
    const total = Math.round(seconds);
    const h = Math.floor(total / 3600), m = Math.floor((total % 3600) / 60), s = total % 60;
    return h > 0 ? `${h}:${String(m).padStart(2, "0")}:${String(s).padStart(2, "0")}` : `${m}:${String(s).padStart(2, "0")}`;
  }

  function row(className, nameText, metaText, onClick) {
    const el = document.createElement("button");
    el.className = `row ${className}`;
    el.type = "button";
    const name = document.createElement("span");
    name.className = "name";
    name.textContent = nameText;
    el.appendChild(name);
    if (metaText) {
      const meta = document.createElement("span");
      meta.className = "meta";
      meta.textContent = metaText;
      el.appendChild(meta);
    }
    el.addEventListener("click", (event) => { event.stopPropagation(); onClick(); });
    return el;
  }

  function renderMenu() {
    if (!wrap) return;
    if (menuEl) menuEl.remove();
    clearToast();
    const rect = wrap.getBoundingClientRect();
    const up = rect.top > window.innerHeight / 2;
    menuEl = document.createElement("div");
    menuEl.className = `menu ${up ? "up" : "down"}`;
    menuEl.style.maxHeight = `${Math.max(180, (up ? rect.top : window.innerHeight - rect.bottom) - 20)}px`;

    const list = [...tracks.values()];
    if (list.length > 0) {
      const head = document.createElement("div");
      head.className = "head";
      const all = document.createElement("button");
      all.className = "all";
      all.type = "button";
      all.textContent = `Download all (${list.length})`;
      all.addEventListener("click", (event) => { event.stopPropagation(); void downloadTracks(list); });
      const chips = document.createElement("div");
      chips.className = "chips";
      for (const [id, label] of FORMATS) {
        const chip = document.createElement("button");
        chip.className = `chip${id === format ? " on" : ""}`;
        chip.type = "button";
        chip.textContent = label;
        chip.title = id === "original" ? "Keep the audio exactly as the site serves it" : `Save as ${label}`;
        chip.addEventListener("click", (event) => {
          event.stopPropagation();
          format = id;
          try { chrome.storage.local.set({ [FORMAT_KEY]: id }); } catch { }
          renderMenu();
        });
        chips.appendChild(chip);
      }
      head.append(all, chips);
      menuEl.appendChild(head);
    }

    if (live) {
      menuEl.appendChild(activeRecordId
        ? row("rec", "\u25a0 Stop recording", "Saves what has been recorded so far", () => void toggleRecord())
        : row("rec", "\u25cf Record live stream", live.title, () => void toggleRecord()));
    }

    for (const track of list) {
      const meta = [track.artist, formatDuration(track.duration)].filter(Boolean).join(" \u00b7 ");
      menuEl.appendChild(row("track", track.title, meta, () => void downloadTracks([track])));
    }

    if (list.length > 0) {
      const foot = document.createElement("div");
      foot.className = "foot";
      const note = document.createElement("span");
      note.textContent = "Only tracks played on this page";
      const clear = document.createElement("button");
      clear.className = "clear";
      clear.type = "button";
      clear.textContent = "Clear list";
      clear.addEventListener("click", (event) => { event.stopPropagation(); tracks.clear(); refresh(); });
      foot.append(note, clear);
      menuEl.appendChild(foot);
    }
    wrap.appendChild(menuEl);

    // Keep the list inside the window horizontally.
    const menuRect = menuEl.getBoundingClientRect();
    let shift = 0;
    if (menuRect.right > window.innerWidth - 8) shift = window.innerWidth - 8 - menuRect.right;
    if (menuRect.left + shift < 8) shift = 8 - menuRect.left;
    menuEl.style.left = `${shift}px`;
  }

  // ----------------------------------------------------------------- actions

  async function downloadTracks(list) {
    if (list.length === 0) return;
    const payload = list.map((t) => ({ title: t.title, artist: t.artist, album: t.album, urls: t.urls.slice(0, 4) }));
    const reply = await send({ type: "SHIGAFLOW_AUDIO_DOWNLOAD", tracks: payload, format });
    if (reply?.ok) {
      toast(list.length === 1
        ? "Sent to Shigaflow. Choose where to save it."
        : `Sent ${list.length} tracks to Shigaflow. Choose a folder to save them in.`);
    } else toast(reply?.error || "Could not reach Shigaflow. Is it installed and running?", true);
  }

  async function toggleRecord() {
    if (activeRecordId) {
      const id = activeRecordId;
      activeRecordId = "";
      await send({ type: "SHIGAFLOW_RECORD_STOP", recordId: id });
      refresh();
      toast("Recording stopped. The file is in Shigaflow's list.");
      return;
    }
    if (!live) return;
    const reply = await send({ type: "SHIGAFLOW_RECORD_START", url: live.url, title: live.title });
    if (reply?.ok) {
      activeRecordId = reply.recordId || "";
      refresh();
      toast("Choose where to save the recording in Shigaflow. It starts as soon as you pick the location.");
    } else toast(reply?.error || "Could not reach Shigaflow. Is it installed and running?", true);
  }
})();
