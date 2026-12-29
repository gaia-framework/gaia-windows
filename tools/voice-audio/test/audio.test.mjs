import assert from 'node:assert/strict';
import { test } from 'node:test';
import { readFile } from 'node:fs/promises';
import { createContext, SourceTextModule, SyntheticModule } from 'node:vm';
import { transform } from 'esbuild';
const source = (
    await transform(await readFile(new URL('../src/audio.ts', import.meta.url), 'utf8'), {
        loader: 'ts',
        format: 'esm'
    })
).code;
const tick = () => new Promise((resolve) => setImmediate(resolve));
async function harness() {
    const reports = [],
        rooms = [],
        tracks = [];
    let requestRevision = 0;
    let diagnosticSink = (value) => reports.push(value);
    let receive,
        interval,
        pending = Promise.resolve(),
        playback = Promise.resolve(),
        now = 0;
    const element = {
        muted: true,
        paused: false,
        srcObject: {},
        pause() {
            this.paused = true;
        },
        remove() {},
        play() {
            return playback;
        }
    };
    class Room {
        handlers = new Map();
        remoteParticipants = new Map();
        name = 'room';
        disconnects = 0;
        localParticipant = {
            identity: 'client',
            publication: undefined,
            publishTrack: async (track) => {
                assert.equal(track.mediaStreamTrack.enabled, false);
                this.localParticipant.publication = { track };
            },
            getTrackPublication: () => this.localParticipant.publication
        };
        constructor() {
            rooms.push(this);
        }
        on(name, callback) {
            this.handlers.set(name, callback);

            return this;
        }
        connect() {
            return pending;
        }
        async disconnect() {
            this.disconnects++;
        }
        emit(name, ...args) {
            this.handlers.get(name)?.(...args);
        }
    }

    const events = Object.fromEntries(
        [
            'SignalConnected',
            'TrackSubscribed',
            'TrackPublished',
            'TrackUnsubscribed',
            'Reconnecting',
            'Reconnected',
            'Disconnected'
        ].map((name) => [name, name])
    );
    const context = createContext({
        DOMException,
        Date: class extends Date {
            static now() {
                return now;
            }
        },
        window: {
            chrome: {
                webview: {
                    postMessage: (value) => {
                        if (value.type === 'microphone-diagnostics') diagnosticSink(value);
                        else reports.push(value);
                    },
                    addEventListener: (_, listener) => {
                        receive = listener;
                    }
                }
            }
        },
        document: { body: { append() {} } },
        setInterval: (callback) => {
            interval = callback;

            return 1;
        },
        clearInterval: () => {
            interval = undefined;
        }
    });
    const dependency = new SyntheticModule(
        ['Room', 'RoomEvent', 'Track', 'createLocalAudioTrack', 'setLogLevel'],
        function () {
            this.setExport('Room', Room);
            this.setExport('RoomEvent', events);
            this.setExport('Track', { Kind: { Audio: 'audio' }, Source: { Microphone: 'microphone' } });
            this.setExport('setLogLevel', (value) => assert.equal(value, 'silent'));
            this.setExport('createLocalAudioTrack', async () => {
                const track = {
                    mediaStreamTrack: { enabled: true, readyState: 'live' },
                    sid: 'mic-id',
                    stopped: false,
                    isMuted: false,
                    async mute() {
                        this.isMuted = true;
                        this.mediaStreamTrack.enabled = false;
                    },
                    async unmute() {
                        this.isMuted = false;
                        this.mediaStreamTrack.enabled = true;
                    },
                    stop() {
                        this.stopped = true;
                        this.mediaStreamTrack.enabled = false;
                    },
                    async getRTCStatsReport() {
                        return new Map();
                    }
                };
                tracks.push(track);

                return track;
            });
        },
        { context }
    );
    const module = new SourceTextModule(source, { context });
    await module.link(() => dependency);
    await module.evaluate();

    const remote = {
        kind: 'audio',
        sid: 'assistant-id',
        isMuted: false,
        attach: () => element,
        detach() {},
        async getRTCStatsReport() {
            return new Map([
                ['in', { type: 'inbound-rtp', kind: 'audio', totalSamplesDuration: 1, bytesReceived: 100 }]
            ]);
        }
    };

    return {
        reports,
        rooms,
        tracks,
        element,
        remote,
        send: (data) =>
            receive({
                data:
                    data.type === 'controls' && data.revision === undefined
                        ? { ...data, revision: ++requestRevision }
                        : data
            }),
        pending: (value) => {
            pending = value;
        },
        subscribe(identity = 'worker', name = 'assistant') {
            const publication = {
                trackName: name,
                setSubscribed(value) {
                    this.subscribed = value;
                }
            };
            rooms.at(-1).emit('TrackSubscribed', remote, publication, { identity });

            return publication;
        },
        report: async () => interval?.(),
        diagnosticSink: (value) => {
            diagnosticSink = value;
        },
        playback: (value) => {
            playback = value;
        },
        advance: (ms) => {
            now += ms;
        }
    };
}
test('late playback failure cannot stop a replacement room with the same media generation', async () => {
    const h = await harness();
    let rejectPlayback;
    h.playback(
        new Promise((_, reject) => {
            rejectPlayback = reject;
        })
    );
    h.send(connect(1));
    await tick();
    h.subscribe();
    await tick();
    h.send({ type: 'stop' });
    h.playback(Promise.resolve());
    h.send(connect(1));
    await tick();
    h.subscribe();
    await tick();

    const replacement = h.rooms[1],
        microphone = h.tracks[1];
    const reportCount = h.reports.length;
    rejectPlayback(new Error('Previous element was detached'));
    await tick();

    assert.equal(replacement.disconnects, 0);
    assert.equal(microphone.stopped, false);
    assert.equal(h.reports.length, reportCount);
});

test('late connection rejection cannot terminate a new call reusing its generation', async () => {
    const h = await harness();
    let rejectConnection;
    h.pending(
        new Promise((_, reject) => {
            rejectConnection = reject;
        })
    );
    h.send(connect(1));
    h.send({ type: 'stop' });
    h.pending(Promise.resolve());
    h.send(connect(1));
    await tick();

    const count = h.reports.length;
    rejectConnection(new Error('Old connection failed'));
    await tick();

    assert.equal(h.rooms[1].disconnects, 0);
    assert.equal(h.tracks[0].stopped, false);
    assert.equal(h.reports.length, count);
});

test('late statistics failure is scoped to the old room', async () => {
    const h = await harness();
    h.send(connect(1));
    await tick();
    h.subscribe();
    await tick();

    let rejectStats;
    h.remote.getRTCStatsReport = () =>
        new Promise((_, reject) => {
            rejectStats = reject;
        });

    const oldReport = h.report();
    h.send({ type: 'stop' });
    h.send(connect(1));
    await tick();

    const count = h.reports.length;
    rejectStats(new Error('Old receiver disposed'));
    await oldReport;
    await tick();

    assert.equal(h.rooms[1].disconnects, 0);
    assert.equal(h.tracks[1].stopped, false);
    assert.equal(h.reports.length, count);
});

const connect = (generation) => ({
    type: 'connect',
    generation,
    grant: {
        mediaGeneration: generation,
        url: 'wss://fixture',
        token: 'private-fixture',
        room: 'room',
        identity: 'client',
        assistantIdentity: 'worker',
        assistantTrack: 'assistant',
        microphoneTrack: 'microphone'
    }
});
test('admission stays muted and requires exact assistant subscription before local readiness', async () => {
    const h = await harness();
    h.send(connect(1));
    await tick();

    assert.equal(h.tracks[0].mediaStreamTrack.enabled, false);
    assert.equal(
        h.reports.some((x) => x.type === 'connected'),
        false
    );
    assert.equal(h.subscribe('intruder').subscribed, false);
    assert.equal(
        h.reports.some((x) => x.type === 'connected'),
        false
    );
    h.subscribe();
    await tick();
    await h.report();

    assert.equal(
        h.reports.some((x) => x.type === 'connected'),
        true
    );
    h.send({ type: 'controls', generation: 1, active: true, microphoneMuted: false, outputMuted: false });
    await tick();

    assert.equal(h.tracks[0].mediaStreamTrack.enabled, true);
    assert.equal(h.element.muted, false);
    h.send({ type: 'controls', generation: 1, active: true, microphoneMuted: true, outputMuted: true });

    assert.equal(h.tracks[0].mediaStreamTrack.enabled, false);
    assert.equal(h.element.muted, true);
    await h.report();

    assert.equal(h.reports.findLast((x) => x.type === 'playback').report.provenance, 'rtc_track_statistics');
    assert.equal(JSON.stringify(h.reports).includes('private-fixture'), false);
});
test('End Call stops audio and fences late callbacks and replacement-room completion', async () => {
    const h = await harness();
    let finish;
    h.pending(
        new Promise((resolve) => {
            finish = resolve;
        })
    );
    h.send(connect(1));
    h.send({ type: 'stop' });
    finish();
    await tick();

    assert.equal(h.tracks.length, 0);
    assert.ok(h.rooms[0].disconnects >= 1);

    const count = h.reports.length;
    h.rooms[0].emit('Disconnected');

    assert.equal(h.reports.length, count);
    h.pending(Promise.resolve());
    h.send(connect(3));
    await tick();
    h.subscribe();
    await tick();
    h.send({ type: 'controls', generation: 1, active: true, microphoneMuted: false, outputMuted: false });
    await tick();

    assert.equal(h.tracks[0].mediaStreamTrack.enabled, false);
    h.send({ type: 'stop' });

    assert.equal(h.tracks[0].stopped, true);
    assert.equal(h.element.srcObject, null);
});
test('reconnection pauses capture until native readiness is re-established', async () => {
    const h = await harness();
    h.send(connect(1));
    await tick();
    h.subscribe();
    await tick();
    h.send({ type: 'controls', generation: 1, active: true, microphoneMuted: false, outputMuted: false });
    await tick();
    h.rooms[0].emit('Reconnecting');

    assert.equal(h.tracks[0].mediaStreamTrack.enabled, false);
    assert.equal(h.reports.at(-1).type, 'reconnecting');
    h.rooms[0].emit('Reconnected');
    await tick();
    await h.report();

    assert.equal(h.tracks[0].mediaStreamTrack.enabled, false);
    assert.equal(
        h.reports.some((x) => x.type === 'connected'),
        true
    );
});

test('connection diagnostics contain a bounded stage and no provider payload', async () => {
    const h = await harness();
    h.pending(Promise.reject(new Error('private-fixture provider payload')));
    h.send(connect(1));
    await tick();

    const failure = h.reports.find((report) => report.type === 'failed');

    assert.equal(failure.stage, 'room-connect');
    assert.equal(JSON.stringify(h.reports).includes('private-fixture'), false);
    assert.equal(h.rooms[0].disconnects, 1);
});
for (const [name, stage] of [
    ['NotAllowedError', 'playback-permission'],
    ['AbortError', 'playback-interrupted'],
    ['NotSupportedError', 'playback-format'],
    ['UnknownError', 'playback'],
    [null, 'playback']
]) {
    test(`playback failure (${name ?? 'non-DOM'}) reports only the bounded stage`, async () => {
        const h = await harness();
        h.send(connect(1));
        await tick();
        const message = 'private-fixture payload';
        h.playback(Promise.reject(name ? new DOMException(message, name) : new Error(message)));
        h.subscribe();
        await tick();

        assert.equal(h.reports.find((x) => x.type === 'failed').stage, stage);
        assert.equal(JSON.stringify(h.reports).includes('private-fixture'), false);
        assert.equal(h.tracks[0].stopped, true);
    });
}

test('receiver absence cannot report local readiness or fabricated zero playback', async () => {
    const h = await harness();
    h.send(connect(1));
    await tick();
    h.remote.getRTCStatsReport = async () => new Map();
    h.subscribe();
    await tick();
    await h.report();

    assert.equal(
        h.reports.some((x) => x.type === 'connected'),
        false
    );
    assert.equal(
        h.reports.some((x) => x.type === 'playback'),
        false
    );
});

test('quiet inbound receiver evidence establishes readiness without requiring speech', async () => {
    const h = await harness();
    h.send(connect(1));
    await tick();
    h.remote.getRTCStatsReport = async () =>
        new Map([['in', { type: 'inbound-rtp', kind: 'audio', totalSamplesDuration: 0, bytesReceived: 0 }]]);
    h.subscribe();
    await tick();
    await h.report();

    assert.equal(h.reports.filter((x) => x.type === 'connected').length, 1);
    assert.equal(h.reports.at(-1).report.playbackSeconds, 0);
});

test('receiver loss revokes readiness and immediately mutes until fresh evidence', async () => {
    const h = await harness();
    h.send(connect(1));
    await tick();
    h.subscribe();
    await tick();
    await h.report();
    h.send({ type: 'controls', generation: 1, active: true, microphoneMuted: false, outputMuted: false });
    await tick();

    const original = h.remote.getRTCStatsReport;
    h.remote.getRTCStatsReport = async () => new Map();

    const before = h.reports.length;
    await h.report();

    assert.equal(h.tracks[0].mediaStreamTrack.enabled, false);
    assert.equal(h.element.muted, true);
    assert.deepEqual(
        h.reports
            .slice(before)
            .filter((x) => x.type !== 'microphone-diagnostics')
            .map((x) => x.type),
        ['reconnecting']
    );
    h.remote.getRTCStatsReport = original;
    await h.report();

    assert.equal(h.reports.filter((x) => x.type === 'connected').length, 2);
    assert.equal(h.tracks[0].mediaStreamTrack.enabled, false);
});

test('missing receiver fails at the existing finite deadline and tears down capture', async () => {
    const h = await harness();
    h.send(connect(1));
    await tick();
    h.remote.getRTCStatsReport = async () => new Map();
    h.subscribe();
    await tick();
    h.advance(24_999);
    await h.report();

    assert.equal(
        h.reports.some((x) => x.type === 'failed'),
        false
    );
    h.advance(1);
    await h.report();

    assert.equal(h.reports.at(-1).stage, 'statistics');
    assert.equal(h.tracks[0].stopped, true);
    assert.equal(h.rooms[0].disconnects, 1);
});

test('statistics from before reconnection cannot establish fresh readiness', async () => {
    const h = await harness();
    h.send(connect(1));
    await tick();
    h.subscribe();
    await tick();

    let finish;
    const original = h.remote.getRTCStatsReport;
    h.remote.getRTCStatsReport = () =>
        new Promise((resolve) => {
            finish = resolve;
        });

    const pending = h.report();
    h.rooms[0].emit('Reconnecting');
    h.rooms[0].emit('Reconnected');
    finish(await original());
    await pending;

    assert.equal(
        h.reports.some((x) => x.type === 'connected'),
        false
    );
    h.remote.getRTCStatsReport = original;
    await h.report();

    assert.equal(h.reports.filter((x) => x.type === 'connected').length, 1);
});

test('statistics rejection from before reconnect does not stop the healthy room', async () => {
    const h = await harness();
    h.send(connect(1));
    await tick();
    h.subscribe();
    await tick();

    let reject;
    h.remote.getRTCStatsReport = () =>
        new Promise((_, fail) => {
            reject = fail;
        });

    const pending = h.report();
    h.rooms[0].emit('Reconnecting');
    h.rooms[0].emit('Reconnected');
    reject(new Error('superseded receiver'));
    await pending;

    assert.equal(h.rooms[0].disconnects, 0);
    assert.equal(h.tracks[0].stopped, false);
    assert.equal(
        h.reports.some((x) => x.type === 'failed'),
        false
    );
});

test('blocked old controls cannot stall microphone controls for a replacement room', async () => {
    const h = await harness();
    h.send(connect(1));
    await tick();
    h.subscribe();
    await tick();
    h.tracks[0].unmute = () => new Promise(() => {});
    h.send({ type: 'controls', generation: 1, active: true, microphoneMuted: false, outputMuted: false });
    await tick();
    h.send({ type: 'stop' });
    h.send(connect(2));
    await tick();
    h.subscribe();
    await tick();
    h.send({ type: 'controls', generation: 2, active: true, microphoneMuted: false, outputMuted: false });
    await tick();

    assert.equal(h.tracks[1].mediaStreamTrack.enabled, true);
    assert.equal(h.rooms[1].disconnects, 0);
});

test('late old unmute completion retires its reacquired track without touching replacement', async () => {
    const h = await harness();
    h.send(connect(1));
    await tick();
    h.subscribe();
    await tick();

    let finish;
    h.tracks[0].unmute = () =>
        new Promise((resolve) => {
            finish = () => {
                h.tracks[0].mediaStreamTrack.enabled = true;
                resolve();
            };
        });
    h.send({ type: 'controls', generation: 1, active: true, microphoneMuted: false, outputMuted: false });
    await tick();
    h.send({ type: 'stop' });
    h.send(connect(1));
    await tick();
    h.subscribe();
    await tick();
    h.send({ type: 'controls', generation: 1, active: true, microphoneMuted: false, outputMuted: false });
    await tick();

    const count = h.reports.length;
    finish();
    await tick();

    assert.equal(h.tracks[0].mediaStreamTrack.enabled, false);
    assert.equal(h.tracks[0].stopped, true);
    assert.equal(h.tracks[1].mediaStreamTrack.enabled, true);
    assert.equal(h.tracks[1].stopped, false);
    assert.equal(h.reports.length, count);
});

test('mute disables capture immediately while old SDK unmute is pending and ACKs only latest controls', async () => {
    const h = await harness();
    h.send(connect(1));
    await tick();
    h.subscribe();
    await tick();

    let finish;
    h.tracks[0].unmute = () =>
        new Promise((resolve) => {
            finish = () => {
                h.tracks[0].isMuted = false;
                h.tracks[0].mediaStreamTrack.enabled = true;
                resolve();
            };
        });
    h.send({ type: 'controls', generation: 1, revision: 1, active: true, microphoneMuted: false, outputMuted: false });
    await tick();
    h.send({ type: 'controls', generation: 1, revision: 2, active: true, microphoneMuted: true, outputMuted: false });

    assert.equal(h.tracks[0].mediaStreamTrack.enabled, false);
    finish();
    await tick();

    assert.equal(h.tracks[0].mediaStreamTrack.enabled, false);

    const receipts = h.reports.filter((x) => x.type === 'controls-applied');

    assert.equal(receipts.length, 1);
    assert.equal(receipts[0].revision, 2);
    assert.equal(receipts[0].microphoneEnabled, false);
    assert.equal(receipts[0].microphoneTrackMuted, true);
    assert.deepEqual(
        Object.keys(receipts[0]).sort(),
        [
            'type',
            'generation',
            'revision',
            'active',
            'microphoneMuted',
            'outputMuted',
            'microphoneEnabled',
            'microphoneTrackMuted',
            'effectiveOutputMuted'
        ].sort()
    );
    assert.equal(JSON.stringify(receipts).includes('private-fixture'), false);
});

test('invalid or stale controls cannot unmute capture or produce an ACK', async () => {
    const h = await harness();
    h.send(connect(1));
    await tick();
    h.subscribe();
    await tick();
    h.send({ type: 'controls', generation: 1, revision: 2, active: true, microphoneMuted: true, outputMuted: true });
    await tick();

    const count = h.reports.length;
    for (const revision of [1, 2, 0, -1, NaN, Infinity, '3'])
        h.send({ type: 'controls', generation: 1, revision, active: true, microphoneMuted: false, outputMuted: false });
    await tick();

    assert.equal(h.tracks[0].mediaStreamTrack.enabled, false);
    assert.equal(h.reports.length, count);
});

test('late old controls rejection cannot fail or unmute a replacement room', async () => {
    const h = await harness();
    h.send(connect(1));
    await tick();
    h.subscribe();
    await tick();

    let reject;
    h.tracks[0].unmute = () =>
        new Promise((_, fail) => {
            reject = fail;
        });
    h.send({ type: 'controls', generation: 1, active: true, microphoneMuted: false, outputMuted: false });
    await tick();
    h.send({ type: 'stop' });
    h.send(connect(1));
    await tick();
    h.subscribe();
    await tick();

    const count = h.reports.length;
    reject(new Error('private-fixture old token'));
    await tick();

    assert.equal(h.rooms[1].disconnects, 0);
    assert.equal(h.tracks[1].stopped, false);
    assert.equal(h.tracks[0].mediaStreamTrack.enabled, false);
    assert.equal(h.reports.length, count);
});

test('current SDK control failure emits only a bounded stage and tears down capture', async () => {
    const h = await harness();
    h.send(connect(1));
    await tick();
    h.subscribe();
    await tick();
    h.tracks[0].unmute = async () => {
        throw new Error('private-fixture raw token and URL');
    };
    h.send({ type: 'controls', generation: 1, active: true, microphoneMuted: false, outputMuted: false });
    await tick();

    const failure = h.reports.find((x) => x.type === 'failed');

    assert.equal(failure.stage, 'controls');
    assert.equal(failure.generation, 1);
    assert.deepEqual(Object.keys(failure).sort(), ['type', 'generation', 'stage'].sort());
    assert.equal(h.tracks[0].stopped, true);
    assert.equal(h.tracks[0].mediaStreamTrack.enabled, false);
    assert.equal(JSON.stringify(h.reports).includes('private-fixture'), false);
});

test('muted diagnostics expose current track state and optional numeric source statistics only', async () => {
    const h = await harness();
    h.send(connect(1));
    await tick();
    h.subscribe();
    await tick();
    h.send({ type: 'controls', generation: 1, active: true, microphoneMuted: true, outputMuted: false });
    await tick();
    h.tracks[0].getRTCStatsReport = async () =>
        new Map([
            [
                'source',
                { type: 'media-source', kind: 'audio', totalSamplesDuration: 3, totalAudioEnergy: 0, audioLevel: 0 }
            ],
            ['out', { type: 'outbound-rtp', kind: 'audio', bytesSent: 44, packetsSent: 2 }]
        ]);
    await h.report();

    const report = h.reports.findLast((x) => x.type === 'microphone-diagnostics');

    assert.equal(report.generation, 1);
    assert.equal(report.mediaGeneration, 1);
    assert.equal(report.revision, 1);
    assert.equal(report.microphoneEnabled, false);
    assert.equal(report.microphoneTrackMuted, true);
    assert.equal(report.microphonePublished, true);
    assert.equal(report.microphoneTrackLive, true);
    assert.equal(report.captureSeconds, 3);
    assert.equal(report.captureEnergy, 0);
    assert.equal(report.captureLevel, 0);
    assert.equal(report.sentPackets, 2);
    assert.equal(report.sentBytes, 44);
    assert.equal(JSON.stringify(report).includes('mic-id'), false);
    assert.equal(JSON.stringify(report).includes('private-fixture'), false);
});

test('missing or invalid source statistics remain unavailable instead of fabricated zero', async () => {
    const h = await harness();
    h.send(connect(1));
    await tick();
    h.subscribe();
    await tick();
    h.send({ type: 'controls', generation: 1, active: true, microphoneMuted: true, outputMuted: false });
    await tick();
    h.tracks[0].getRTCStatsReport = async () =>
        new Map([
            [
                'source',
                { type: 'media-source', kind: 'audio', totalSamplesDuration: NaN, totalAudioEnergy: -1, audioLevel: 2 }
            ]
        ]);
    await h.report();

    const report = h.reports.findLast((x) => x.type === 'microphone-diagnostics');

    assert.equal(report.captureSeconds, undefined);
    assert.equal(report.captureEnergy, undefined);
    assert.equal(report.captureLevel, undefined);
    assert.equal(report.sentBytes, undefined);
    assert.equal(report.sentPackets, undefined);
});

test('statistics begun before mute cannot describe the new controls', async () => {
    const h = await harness();
    h.send(connect(1));
    await tick();
    h.subscribe();
    await tick();
    h.send({ type: 'controls', generation: 1, active: true, microphoneMuted: false, outputMuted: false });
    await tick();

    let finish;
    h.tracks[0].getRTCStatsReport = () =>
        new Promise((resolve) => {
            finish = resolve;
        });

    const reading = h.report();
    h.send({ type: 'controls', generation: 1, active: true, microphoneMuted: true, outputMuted: false });
    await tick();
    finish(new Map());
    await reading;

    assert.equal(
        h.reports.some((x) => x.type === 'microphone-diagnostics'),
        false
    );
});

test('throwing optional publication lookup cannot stop active capture or playback', async () => {
    const h = await harness();
    h.send(connect(1));
    await tick();
    h.subscribe();
    await tick();
    await h.report();
    h.send({ type: 'controls', generation: 1, active: true, microphoneMuted: false, outputMuted: false });
    await tick();
    h.rooms[0].localParticipant.getTrackPublication = () => {
        throw new Error('Optional publication lookup unavailable');
    };
    await h.report();

    assert.equal(h.tracks[0].mediaStreamTrack.enabled, true);
    assert.equal(h.tracks[0].isMuted, false);
    assert.equal(h.tracks[0].stopped, false);
    assert.equal(h.rooms[0].disconnects, 0);
    assert.equal(
        h.reports.some((x) => x.type === 'failed'),
        false
    );
    assert.equal(h.reports.findLast((x) => x.type === 'playback').report.playing, true);
    h.send({ type: 'controls', generation: 1, active: true, microphoneMuted: true, outputMuted: false });
    await tick();

    assert.equal(h.tracks[0].mediaStreamTrack.enabled, false);
    assert.equal(h.tracks[0].isMuted, true);
    assert.equal(h.reports.findLast((x) => x.type === 'controls-applied').microphoneEnabled, false);
});

test('throwing optional diagnostic sink cannot change capture, controls or readiness', async () => {
    const h = await harness();
    h.send(connect(1));
    await tick();
    h.subscribe();
    await tick();
    await h.report();
    h.send({ type: 'controls', generation: 1, active: true, microphoneMuted: false, outputMuted: false });
    await tick();
    h.diagnosticSink(() => {
        throw new Error('Optional sink unavailable');
    });
    await h.report();

    assert.equal(h.tracks[0].mediaStreamTrack.enabled, true);
    assert.equal(h.tracks[0].isMuted, false);
    assert.equal(h.tracks[0].stopped, false);
    assert.equal(h.rooms[0].disconnects, 0);
    assert.equal(
        h.reports.some((x) => x.type === 'failed'),
        false
    );
    assert.equal(h.reports.filter((x) => x.type === 'connected').length, 1);
    h.send({ type: 'controls', generation: 1, active: true, microphoneMuted: true, outputMuted: false });
    await tick();
    await h.report();

    assert.equal(h.tracks[0].mediaStreamTrack.enabled, false);
    assert.equal(h.tracks[0].isMuted, true);
    assert.equal(h.reports.findLast((x) => x.type === 'controls-applied').microphoneTrackMuted, true);
});

test('real current sender statistics failure still tears down capture', async () => {
    const h = await harness();
    h.send(connect(1));
    await tick();
    h.subscribe();
    await tick();
    await h.report();
    h.send({ type: 'controls', generation: 1, active: true, microphoneMuted: false, outputMuted: false });
    await tick();
    h.tracks[0].getRTCStatsReport = async () => {
        throw new Error('RTC sender statistics lost');
    };
    await h.report();

    assert.equal(h.reports.findLast((x) => x.type === 'failed').stage, 'statistics');
    assert.equal(h.tracks[0].stopped, true);
    assert.equal(h.tracks[0].mediaStreamTrack.enabled, false);
    assert.equal(h.rooms[0].disconnects, 1);
});
