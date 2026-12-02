import { Room, RoomEvent, Track, setLogLevel } from "livekit-client";

setLogLevel("silent");
const video = document.querySelector("video");
const status = document.querySelector("[data-status]");
let room;
let generation = 0;
let frameTime = 0;
let lastLiveGeneration = -1;
let lastFailure = "";
window.addEventListener("securitypolicyviolation", event => {
  if (["connect-src", "script-src", "worker-src", "media-src"].includes(event.effectiveDirective)) {
    lastFailure = `Viewer security policy blocked ${event.effectiveDirective}.`;
    status.textContent = lastFailure;
  }
});

function report(type, state) { window.chrome.webview.postMessage({ type, state, generation }); }
function setStatus(state, label) { status.textContent = label; report("state", state); }
function attach(track) {
  if (track.kind !== Track.Kind.Video) return;
  track.attach(video);
  frameTime = performance.now();
  video.play().catch(() => setStatus("waiting", "Waiting for video playback"));
}
function subscribe(publication) { if (publication.kind === Track.Kind.Video) publication.setSubscribed(true); }
function frame() {
  if (room && video.videoWidth > 0) {
    frameTime = performance.now();
    if (lastLiveGeneration !== generation) {
      lastLiveGeneration = generation;
      setStatus("live", "Live");
    }
  }
  video.requestVideoFrameCallback(frame);
}
if (video.requestVideoFrameCallback) video.requestVideoFrameCallback(frame);

setInterval(() => {
  if (room && frameTime && performance.now() - frameTime > 15_000) {
    frameTime = performance.now();
    setStatus("waiting", "Waiting for the device video track...");
    report("stalled");
  }
}, 5_000);

window.chrome.webview.addEventListener("message", async event => {
  const message = event.data;
  if (message?.type !== "connect" && message?.type !== "disconnect") return;
  const previous = room;
  room = undefined;
  lastLiveGeneration = -1;
  frameTime = 0;
  video.srcObject = null;
  if (previous) void previous.disconnect().catch(() => {});
  // The host owns the terminal/paused status; do not replace it with a waiting acknowledgement.
  if (message.type === "disconnect") { generation++; status.textContent = "Viewer closed"; return; }
  if (!Number.isInteger(message.generation) || typeof message.token !== "string" || typeof message.serverUrl !== "string") return;
  generation = message.generation;
  lastFailure = "";
  const currentGeneration = generation;
  const current = new Room({ adaptiveStream: true, dynacast: true });
  room = current;
  const active = () => current === room && currentGeneration === generation;
  const subscribeExisting = () => {
    if (!active()) return;
    for (const participant of current.remoteParticipants.values()) {
      for (const publication of participant.videoTrackPublications.values()) {
        subscribe(publication);
        if (publication.track) attach(publication.track);
      }
    }
  };
  // Subscribe before connect resolves: a receive-only room needs media to establish its peer connection.
  current.on(RoomEvent.SignalConnected, () => {
    if (!active()) return;
    setStatus("waiting", "Connecting video transport...");
    subscribeExisting();
  });
  current.on(RoomEvent.TrackPublished, publication => { if (active()) subscribe(publication); });
  current.on(RoomEvent.TrackSubscribed, track => { if (active()) attach(track); });
  current.on(RoomEvent.TrackUnsubscribed, track => {
    if (!active()) return;
    track.detach(video);
    lastLiveGeneration = -1;
    setStatus("waiting", "Waiting for the device video track...");
  });
  current.on(RoomEvent.Reconnecting, () => { if (active()) { lastLiveGeneration = -1; setStatus("reconnecting", "Reconnecting"); } });
  current.on(RoomEvent.Disconnected, () => { if (active()) report("disconnected"); });
  current.on(RoomEvent.TrackSubscriptionFailed, () => { if (active()) report("disconnected"); });
  setStatus("waiting", lastFailure || "Connecting to media service...");
  try {
    await current.connect(message.serverUrl, message.token, { autoSubscribe: false });
    if (!active()) { await current.disconnect(); return; }
    frameTime = performance.now();
    setStatus("waiting", "Waiting for the device video track...");
    subscribeExisting();
  } catch (error) {
    if (!active()) return;
    const reason = Number.isInteger(error?.reason) ? error.reason : "unknown";
    lastFailure = `Viewer connection failed (reason ${reason}).`;
    status.textContent = lastFailure;
    report("disconnected");
  }
});
