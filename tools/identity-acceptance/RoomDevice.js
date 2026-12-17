// This file is loaded before the packaged bridge in an isolated acceptance build only.
(() => {
    'use strict';
    const context = new AudioContext({ sampleRate: 24000 });
    const input = context.createMediaStreamDestination();
    const microphone = input.stream.getAudioTracks()[0];
    const media = navigator.mediaDevices;
    Object.defineProperty(media, 'getUserMedia', {
        value: async () => {
            await context.resume();
            return input.stream;
        }
    });

    const Socket = window.WebSocket;
    let socket;
    let interrupted;
    window.WebSocket = class extends Socket {
        constructor(...args) {
            super(...args);
            socket = this;
        }
    };

    let recorder;
    let evidence;
    let started;
    let loud;
    const output = () => document.querySelector('audio');
    window.testRoom = {
        get muted() {
            return !microphone.enabled && output()?.muted;
        },
        get active() {
            return microphone.enabled && output()?.muted === false && !output().paused;
        },
        get finished() {
            return loud > started && performance.now() - loud > 2400;
        },
        disconnect() {
            if (socket?.readyState !== Socket.OPEN) return false;
            interrupted = socket;
            socket.close(4000, 'Test signal interruption');
            return true;
        },
        get reconnected() {
            return interrupted?.readyState === Socket.CLOSED && socket !== interrupted && socket.readyState === Socket.OPEN;
        },
        ask(base64) {
            const stream = output().srcObject;
            const bytes = Uint8Array.from(atob(base64), c => c.charCodeAt(0));
            const samples = new Int16Array(bytes.buffer);
            const buffer = context.createBuffer(1, samples.length, 24000);
            buffer.copyToChannel(Float32Array.from(samples, value => value / 32768), 0);
            const source = context.createBufferSource();
            source.buffer = buffer;
            source.connect(input);

            const analyser = context.createAnalyser();
            const waveform = new Float32Array(analyser.fftSize);
            const response = context.createMediaStreamSource(stream);
            response.connect(analyser);
            started = performance.now();
            const monitor = setInterval(() => {
                analyser.getFloatTimeDomainData(waveform);
                if (waveform.some(sample => Math.abs(sample) > 0.02)) loud = performance.now();
            }, 25);

            recorder = new MediaRecorder(stream, { mimeType: 'audio/webm;codecs=opus' });
            evidence = null;
            recorder.ondataavailable = event => {
                clearInterval(monitor);
                response.disconnect();
                const reader = new FileReader();
                reader.onload = () => { evidence = reader.result.split(',')[1]; };
                reader.readAsDataURL(event.data);
            };
            recorder.start();
            source.start();
            return true;
        },
        stop() {
            recorder.stop();
        },
        get evidence() {
            return evidence;
        }
    };
})();
