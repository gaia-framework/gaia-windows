# Computers desktop viewer

The native app owns account credentials, Computer inventory, chat selection, Run placement and desktop navigation. Its packaged web surface renders the React Computers desktop viewer and translates its desktop requests to native authenticated HTTP and WebSocket traffic. Neither surface receives the GAIA access token. Both video providers use the same control path.

The renderer uses GAIA Framework at `7513444a312c0f029d101e3d4de44dd449add407`. To refresh the generated assets, build the Framework frontend Dockerfile's `builder` target from that source revision. Mount this directory at `/viewer` and the native app's asset directory at `/output` in a disposable container. Run:

```sh
cp /viewer/build.ts /app/build-computers-viewer.mts
node /app/build-computers-viewer.mts
```

The app packages `index.html`, `theme.css`, `viewer.css`, `viewer.js` and the generated license notices. Keep the wrapper and generated assets at the same revision across Android and Windows. The backend selects HTTPS VP8 or LiveKit for the chosen profile.

The WinUI bridge uses a restricted WebView2 virtual host and validates the source of incoming messages. The dialog cancels its requests and clears its WebView on close and sign-out. Generated assets live in `src/GaiaDesktop.WinUI/Assets/ComputerViewer`.
