import {
    Room,
    RoomEvent,
    Track,
    createLocalAudioTrack,
    setLogLevel,
    type LocalAudioTrack,
    type RemoteAudioTrack
} from 'livekit-client';

setLogLevel('silent');

type Grant = {
    mediaGeneration: number;
    url: string;
    token: string;
    room: string;
    identity: string;
    assistantIdentity: string;
    assistantTrack: string;
    microphoneTrack: string;
};
type Bridge = {
    postMessage(value: unknown): void;
    addEventListener(name: 'message', listener: (event: MessageEvent) => void): void;
};
const bridge = (
    window as unknown as {
        chrome: {
            webview: Bridge;
        };
    }
).chrome.webview;
let generation = 0;
let connectionRevision = 0;
let room: Room | undefined;
let microphone: LocalAudioTrack | undefined;
let assistant: RemoteAudioTrack | undefined;
let element: HTMLAudioElement | undefined;
let timer: ReturnType<typeof setInterval> | undefined;
let active = false,
    micMuted = true,
    outputMuted = true;
let controls = Promise.resolve();
let latestControl = 0;
let latestRequest = 0;
const send = (type: string, data: object = {}, expected = generation) => {
    if (expected === generation) bridge.postMessage({ type, generation: expected, ...data });
};

function stop() {
    generation++;
    connectionRevision++;
    active = false;
    micMuted = true;
    outputMuted = true;
    latestControl++;
    latestRequest = 0;
    controls = Promise.resolve();
    // Each room owns its control chain.
    if (timer) clearInterval(timer);

    timer = undefined;

    if (microphone) {
        microphone.mediaStreamTrack.enabled = false;
        microphone.stop();
    }

    microphone = undefined;

    if (element) {
        element.pause();
        element.srcObject = null;
        element.remove();
    }

    element = undefined;
    assistant?.detach();
    assistant = undefined;

    const previous = room;
    room = undefined;

    if (previous) void previous.disconnect(true).catch(() => {});
}

function applyControls(requestRevision?: number) {
    const revision = ++latestControl;
    const track = microphone;
    // Disable capture synchronously before awaiting SDK signaling.
    if (track && (!active || micMuted)) track.mediaStreamTrack.enabled = false;

    if (element) element.muted = !active || outputMuted;

    controls = controls
        .catch(() => {})
        .then(async () => {
            if (track !== microphone || revision !== latestControl) return;

            if (active && !micMuted) await track?.unmute();
            else await track?.mute();
            // SDK unmute may reacquire a track after End. Retire only the captured old owner.
            if (track && track !== microphone) {
                track.mediaStreamTrack.enabled = false;
                track.stop();

                return;
            }

            if (revision !== latestControl) {
                if (track && (!active || micMuted)) track.mediaStreamTrack.enabled = false;

                return;
            }

            if (track) {
                track.mediaStreamTrack.enabled = active && !micMuted;

                if (requestRevision !== undefined && requestRevision === latestRequest)
                    send('controls-applied', {
                        revision: requestRevision,
                        active,
                        microphoneMuted: micMuted,
                        outputMuted,
                        microphoneEnabled: track.mediaStreamTrack.enabled,
                        microphoneTrackMuted: track.isMuted,
                        effectiveOutputMuted: element?.muted ?? true
                    });
            }
        })
        .catch(() => {
            if (track && track !== microphone) {
                track.mediaStreamTrack.enabled = false;
                track.stop();

                return;
            }

            if (revision !== latestControl) return;

            send('failed', { stage: 'controls' });
            stop();
        });
}

async function connect(grant: Grant, expected: number) {
    const current = new Room({ adaptiveStream: false, dynacast: false });
    room = current;

    const isCurrent = () => room === current && expected === generation;
    const fail = (stage = 'room') => {
        if (isCurrent()) {
            send('failed', { stage }, expected);
            stop();
        }
    };
    let subscribed = false;
    let published = false;
    let readySent = false;
    let sampling = false;
    let transportConnected = false;
    let playbackPrepared = false;
    let receiverPresent = false;
    let receiverRevision = 0;
    let receiverMissingAt: number | undefined = Date.now();
    const ready = () => {
        if (
            subscribed &&
            published &&
            transportConnected &&
            playbackPrepared &&
            receiverPresent &&
            !readySent &&
            isCurrent()
        ) {
            readySent = true;
            send('connected', {}, expected);
        }
    };
    current.on(RoomEvent.TrackSubscribed, (track, publication, participant) => {
        if (!isCurrent()) return;

        if (
            participant.identity !== grant.assistantIdentity ||
            publication.trackName !== grant.assistantTrack ||
            track.kind !== Track.Kind.Audio
        ) {
            publication.setSubscribed(false);

            return;
        }

        if (assistant && assistant !== track) {
            fail('track-identity');

            return;
        }

        assistant = track as RemoteAudioTrack;
        element = assistant.attach() as HTMLAudioElement;
        element.muted = !active || outputMuted;
        document.body.append(element);
        void element
            .play()
            .then(() => {
                if (isCurrent()) {
                    playbackPrepared = true;
                    ready();
                }
            })
            .catch((error: unknown) => {
                const name = error instanceof DOMException ? error.name : '';
                fail(
                    name === 'NotAllowedError'
                        ? 'playback-permission'
                        : name === 'AbortError'
                          ? 'playback-interrupted'
                          : name === 'NotSupportedError'
                            ? 'playback-format'
                            : 'playback'
                );
            });
        subscribed = true;
        ready();
    });
    current.on(RoomEvent.TrackPublished, (publication, participant) => {
        if (
            isCurrent() &&
            participant.identity === grant.assistantIdentity &&
            publication.trackName === grant.assistantTrack &&
            publication.kind === Track.Kind.Audio
        )
            publication.setSubscribed(true);
    });
    current.on(RoomEvent.TrackUnsubscribed, (track) => {
        if (isCurrent() && track === assistant) {
            fail('subscription');
        }
    });
    current.on(RoomEvent.Reconnecting, () => {
        if (!isCurrent()) return;

        receiverRevision++;
        transportConnected = false;
        receiverPresent = false;
        readySent = false;
        receiverMissingAt = Date.now();
        active = false;
        applyControls();
        send('reconnecting', {}, expected);
    });
    current.on(RoomEvent.Reconnected, () => {
        if (isCurrent()) transportConnected = true;
    });
    current.on(RoomEvent.Disconnected, () => {
        if (isCurrent()) {
            fail();
        }
    });

    const subscribeAssistant = () => {
        if (!isCurrent()) return;

        for (const participant of current.remoteParticipants.values())
            for (const publication of participant.trackPublications.values())
                if (
                    participant.identity === grant.assistantIdentity &&
                    publication.trackName === grant.assistantTrack &&
                    publication.kind === Track.Kind.Audio
                )
                    publication.setSubscribed(true);
    };
    current.on(RoomEvent.SignalConnected, subscribeAssistant);

    let stage = 'room-connect';

    try {
        await current.connect(grant.url, grant.token, { autoSubscribe: false });

        if (!isCurrent()) {
            await current.disconnect();

            return;
        }

        transportConnected = true;
        stage = 'room-identity';

        if (current.name !== grant.room || current.localParticipant.identity !== grant.identity)
            throw Error('Unexpected room identity');

        subscribeAssistant();
        stage = 'microphone';

        const track = await createLocalAudioTrack({
            echoCancellation: true,
            noiseSuppression: true,
            autoGainControl: true
        });

        if (!isCurrent()) {
            track.stop();

            return;
        }

        microphone = track;
        track.mediaStreamTrack.enabled = false;
        await track.mute();

        if (!isCurrent()) {
            track.stop();

            return;
        }

        stage = 'publish';
        await current.localParticipant.publishTrack(track, {
            name: grant.microphoneTrack,
            source: Track.Source.Microphone
        });

        if (!isCurrent()) {
            track.stop();

            return;
        }

        published = true;
        ready();
        timer = setInterval(async () => {
            if (sampling || !isCurrent() || !transportConnected || !assistant || !microphone) return;

            sampling = true;

            const observedRevision = receiverRevision;
            const observedControl = latestRequest;
            const observedMicrophone = microphone;

            try {
                const [received, sent] = await Promise.all([
                    assistant.getRTCStatsReport(),
                    microphone.getRTCStatsReport()
                ]);
                let inbound: Record<string, number> | undefined,
                    outbound: Record<string, number> | undefined,
                    source: Record<string, number> | undefined;
                received?.forEach((stat) => {
                    if (stat.type === 'inbound-rtp' && (stat.kind === 'audio' || stat.mediaType === 'audio'))
                        inbound = stat;
                });
                sent?.forEach((stat) => {
                    if (stat.type === 'outbound-rtp' && (stat.kind === 'audio' || stat.mediaType === 'audio'))
                        outbound = stat;

                    if (stat.type === 'media-source' && stat.kind === 'audio') source = stat;
                });

                if (
                    !isCurrent() ||
                    observedRevision !== receiverRevision ||
                    !transportConnected ||
                    !assistant ||
                    !microphone
                )
                    return;

                try {
                    // Optional sender statistics are observations, never synthetic silence/capture counters.
                    if (observedControl === latestRequest && observedMicrophone === microphone && observedControl > 0) {
                        const numeric = (value: unknown, maximum = Number.MAX_SAFE_INTEGER) =>
                            typeof value === 'number' && Number.isFinite(value) && value >= 0 && value <= maximum
                                ? value
                                : undefined;
                        send(
                            'microphone-diagnostics',
                            {
                                mediaGeneration: grant.mediaGeneration,
                                revision: observedControl,
                                active,
                                microphoneMuted: micMuted,
                                microphoneEnabled: microphone.mediaStreamTrack.enabled,
                                microphoneTrackMuted: microphone.isMuted,
                                microphonePublished:
                                    current.localParticipant.getTrackPublication(Track.Source.Microphone)?.track ===
                                    microphone,
                                microphoneTrackLive: microphone.mediaStreamTrack.readyState === 'live',
                                captureSeconds: numeric(source?.totalSamplesDuration),
                                captureEnergy: numeric(source?.totalAudioEnergy),
                                captureLevel: numeric(source?.audioLevel, 1),
                                sentBytes: numeric(outbound?.bytesSent),
                                sentPackets: numeric(outbound?.packetsSent)
                            },
                            expected
                        );
                    }
                } catch {
                    /* Optional diagnostics cannot interrupt RTC capture or playback. */
                }

                const duration = inbound?.totalSamplesDuration;

                if (typeof duration !== 'number' || !Number.isFinite(duration) || duration < 0) {
                    receiverPresent = false;
                    receiverMissingAt ??= Date.now();

                    if (readySent) {
                        readySent = false;
                        active = false;
                        applyControls();
                        send('reconnecting', {}, expected);
                    }

                    if (Date.now() - receiverMissingAt >= 25_000) fail('statistics');

                    return;
                }

                receiverPresent = true;
                receiverMissingAt = undefined;
                ready();
                send(
                    'playback',
                    {
                        report: {
                            mediaGeneration: grant.mediaGeneration,
                            room: grant.room,
                            assistantTrackId: assistant.sid,
                            microphoneTrackId: microphone.sid,
                            provenance: 'rtc_track_statistics',
                            playbackSeconds: duration,
                            playing: active && !outputMuted && !element?.paused && !assistant.isMuted,
                            receivedBytes: inbound?.bytesReceived,
                            sentBytes: outbound?.bytesSent,
                            packetsReceived: inbound?.packetsReceived,
                            concealedSamples: inbound?.concealedSamples,
                            jitter: inbound?.jitter,
                            audioEnergy: inbound?.totalAudioEnergy
                        }
                    },
                    expected
                );
            } catch {
                if (observedRevision === receiverRevision) fail('statistics');
            } finally {
                sampling = false;
            }
        }, 500);
    } catch {
        fail(stage);
    }
}

bridge.addEventListener('message', (event) => {
    const message = event.data;

    if (!message || typeof message !== 'object') return;

    if (message.type === 'stop') {
        stop();

        return;
    }

    if (message.type === 'connect') {
        stop();

        if (!Number.isSafeInteger(message.generation) || message.generation < 1) return;

        generation = message.generation;

        const expected = generation;
        const revision = connectionRevision;
        void connect(message.grant as Grant, expected).catch(() => {
            if (revision === connectionRevision) {
                send('failed', {}, expected);
                stop();
            }
        });
    } else if (message.type === 'controls' && message.generation === generation) {
        if (!Number.isSafeInteger(message.revision) || message.revision < 1 || message.revision <= latestRequest)
            return;

        latestRequest = message.revision;
        active = message.active === true;
        micMuted = message.microphoneMuted !== false;
        outputMuted = message.outputMuted !== false;
        applyControls(message.revision);
    }
});
bridge.postMessage({ type: 'loaded' });
