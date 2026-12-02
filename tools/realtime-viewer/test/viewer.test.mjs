import assert from "node:assert/strict";
import { readFile } from "node:fs/promises";
import { test } from "node:test";
import { createContext, SourceTextModule, SyntheticModule } from "node:vm";

const source = await readFile(new URL("../src/viewer.js", import.meta.url), "utf8");

async function harness() {
  const reports = [];
  const rooms = [];
  let receive, frame, interval;
  let now = 100;
  let connectResult = Promise.resolve();
  const video = { videoWidth: 0, srcObject: null, play: async () => {}, requestVideoFrameCallback: callback => { frame = callback; } };
  const status = { textContent: "" };
  class Room {
    handlers = new Map();
    remoteParticipants = new Map();
    disconnects = 0;
    constructor() { rooms.push(this); }
    on(event, callback) { this.handlers.set(event, callback); }
    connect() { return connectResult; }
    async disconnect() { this.disconnects++; }
    emit(event, value) { this.handlers.get(event)?.(value); }
  }
  const events = Object.fromEntries(["SignalConnected", "TrackPublished", "TrackSubscribed", "TrackUnsubscribed", "Reconnecting", "Disconnected", "TrackSubscriptionFailed"].map(name => [name, name]));
  const context = createContext({
    window: { addEventListener: () => {}, chrome: { webview: { postMessage: message => reports.push({ ...message }), addEventListener: (_, callback) => { receive = callback; } } } },
    document: { querySelector: selector => selector === "video" ? video : status },
    performance: { now: () => now },
    setInterval: callback => { interval = callback; },
  });
  const dependency = new SyntheticModule(["Room", "RoomEvent", "Track", "setLogLevel"], function () {
    this.setExport("Room", Room);
    this.setExport("RoomEvent", events);
    this.setExport("Track", { Kind: { Video: "video" } });
    this.setExport("setLogLevel", level => assert.equal(level, "silent"));
  }, { context });
  const module = new SourceTextModule(source, { context });
  await module.link(() => dependency);
  await module.evaluate();
  return {
    reports, rooms, video, status,
    send: data => receive({ data }),
    frame: () => frame(),
    stall: () => { now += 16_000; interval(); },
    pendingConnect: value => { connectResult = value; },
  };
}
const connect = generation => ({ type: "connect", generation, serverUrl: "wss://livekit.test", token: "test-grant" });

test("room connection is not reported as live until a decoded frame arrives", async () => {
  const h = await harness();
  await h.send(connect(1));
  assert.equal(h.status.textContent, "Waiting for the device video track...");
  assert.equal(h.reports.some(message => message.state === "live"), false);
  h.video.videoWidth = 1280;
  h.frame();
  assert.equal(h.reports.at(-1).state, "live");
  assert.equal(h.reports.at(-1).generation, 1);
  h.stall();
  assert.equal(h.reports.at(-1).type, "stalled");
});

test("closing viewer disconnects the media room and ignores stale events", async () => {
  const h = await harness();
  await h.send(connect(1));
  const room = h.rooms[0];
  await h.send({ type: "disconnect" });
  assert.equal(room.disconnects, 1);
  assert.equal(h.video.srcObject, null);
  const count = h.reports.length;
  room.emit("Disconnected");
  room.emit("Reconnecting");
  assert.equal(h.reports.length, count);
  assert.equal(h.rooms.length, 1);
});

test("host-requested disconnect does not overwrite terminal or paused native status", async () => {
  const h = await harness();
  await h.send(connect(1));
  h.video.videoWidth = 1280;
  h.frame();
  const before = h.reports.length;
  await h.send({ type: "disconnect" });
  assert.equal(h.status.textContent, "Viewer closed");
  assert.equal(h.reports.length, before);
  h.rooms[0].emit("Disconnected");
  h.rooms[0].emit("TrackUnsubscribed", { detach: () => {} });
  assert.equal(h.reports.length, before);
});

test("existing video is subscribed when signaling connects before the peer connection resolves", async () => {
  const h = await harness();
  let resolve;
  h.pendingConnect(new Promise(done => { resolve = done; }));
  const pending = h.send(connect(1));
  let subscribed = false;
  h.rooms[0].remoteParticipants.set("publisher", { videoTrackPublications: new Map([["video", {
    kind: "video", setSubscribed: value => { subscribed = value; resolve(); },
  }]]) });
  h.rooms[0].emit("SignalConnected");
  assert.equal(subscribed, true);
  await pending;
});

test("reconnection uses a new room and ignores late completion of the old grant", async () => {
  const h = await harness();
  let resolve;
  h.pendingConnect(new Promise(done => { resolve = done; }));
  const first = h.send(connect(1));
  h.pendingConnect(Promise.resolve());
  await h.send(connect(2));
  resolve();
  await first;
  assert.equal(h.rooms.length, 2);
  assert.ok(h.rooms[0].disconnects >= 1);
  h.rooms[0].emit("TrackSubscriptionFailed");
  assert.equal(h.reports.at(-1).generation, 2);
  h.rooms[1].emit("Disconnected");
  assert.equal(h.reports.at(-1).type, "disconnected");
  assert.equal(h.reports.at(-1).generation, 2);
});

test("only video publications are subscribed and removal clears live state", async () => {
  const h = await harness();
  await h.send(connect(1));
  const subscribed = [];
  h.rooms[0].emit("TrackPublished", { kind: "audio", setSubscribed: value => subscribed.push(value) });
  h.rooms[0].emit("TrackPublished", { kind: "video", setSubscribed: value => subscribed.push(value) });
  assert.deepEqual(subscribed, [true]);
  h.video.videoWidth = 1280;
  h.frame();
  h.rooms[0].emit("TrackUnsubscribed", { detach: () => { h.video.videoWidth = 0; } });
  assert.equal(h.reports.at(-1).state, "waiting");
});

test("failed grant connection requests bounded host recovery without logging secrets", async () => {
  const h = await harness();
  h.pendingConnect(Promise.reject(new Error("internal token should not be surfaced")));
  await h.send(connect(1));
  assert.equal(h.reports.at(-1).type, "disconnected");
  assert.equal(JSON.stringify(h.reports).includes("token"), false);
});
