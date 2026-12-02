# WinUI LiveKit audio bridge

This small TypeScript project is production support for WinUI's LiveKit audio,
using the official `livekit-client` JavaScript SDK inside a dedicated WebView2.
Self-hosted LiveKit and LiveKit Cloud both use this bridge. WebSocket PCM audio
uses the native Windows playback implementation.

The visible UI, call owner and controls remain native C#/XAML. The bridge connects
to the room, publishes microphone audio, subscribes to the expected assistant
track, applies mute controls, and reports readiness/playback to C#. The C# host
restricts the packaged origin, navigation and permissions and owns its lifetime.

`src/audio.ts` is the maintainable source. `test/audio.test.mjs` checks readiness,
mute, room replacement and stale-callback safeguards. `build.mjs` bundles the
SDK and bridge into `src/GaiaDesktop.WinUI/Assets/VoiceAudio/audio.js`; the WinUI
project packages that asset with `index.html`.

From this directory, with Node 24 and Corepack available:

```powershell
corepack yarn install --immutable
corepack yarn check
corepack yarn test
corepack yarn build
```

CI runs the same locked install, type check, tests and build. It rejects changes
when the regenerated `Assets/VoiceAudio/audio.js` differs from the committed
asset, so bridge source/dependencies and the packaged runtime stay in sync.

Commit the rebuilt asset when changing the bridge or its dependencies. Installed
apps need WebView2, not Node, Yarn, TypeScript or a remote script/CDN. The retained
source, lockfile and tests make the bundled runtime reproducible and maintainable.
