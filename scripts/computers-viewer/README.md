# Computers desktop viewer

The native app owns account credentials, Computer inventory, chat selection, Run placement and desktop navigation. Its packaged web surface renders the React Computers desktop viewer and translates its desktop requests to native authenticated HTTP and WebSocket traffic. Neither surface receives the GAIA access token. Both video providers use the same control path.

The renderer uses GAIA Framework at `7513444a312c0f029d101e3d4de44dd449add407`. To refresh the generated assets, build the Framework frontend Dockerfile's `builder` target from that source revision. Mount this directory at `/viewer` and the native app's asset directory at `/output` in a disposable container. Run:

```sh
cp /viewer/build.ts /app/build-computers-viewer.mts
node /app/build-computers-viewer.mts
```

The app packages `index.html`, `theme.css`, `viewer.css`, `viewer.js` and the generated license notices. Keep the shared `viewer.tsx` and Framework revision in sync with the Android client. Each app builds its own `viewer.js` from its platform-specific `bridge.ts`. The backend selects HTTPS VP8 or LiveKit for the chosen profile.

The viewer connects only through WebView2 at `https://gaia-desktop.local/index.html`. Without that host, it stops before sending a ready message. The WinUI dialog validates the source of incoming messages, cancels requests and clears its WebView on close and sign-out. Generated assets live in `src/GaiaDesktop.WinUI/Assets/ComputerViewer`.

Run `node --test scripts/computers-viewer/bridge.test.mjs` from the repository root with Node.js 22.18 or later. After rebuilding, open the desktop in WinUI, take and return control, then close and reopen the dialog to check the video connection.
