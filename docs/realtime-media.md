# Realtime Media

Connected Devices has a native **Live** tab. Each row comes from a device's advertised WHIP sources
and profiles. The native service/view-model layer handles Start, Snapshot, Record, Finish recording,
Analyze, and Stop through the existing owner-authenticated GAIA API. It restores the latest session,
recording, and analysis after navigation or restart, polling active work every five seconds and idle
state every thirty seconds. It never starts a replacement stream automatically.

Live playback runs in a bundled local WebView2 viewer. The dialog sends only the LiveKit URL and
short-lived viewer token with `PostWebMessageAsJson`; it never sends the GAIA bearer token. External
navigation, popups, downloads, host objects, developer tools, context menus, remote scripts, and
remote debugging are disabled. Closing the viewer destroys its in-memory connection and grant;
minimizing or hiding the host disconnects playback and reopening reacquires a grant. No viewer
lifecycle event calls Stop on the backend. The shared WebView profile is not cleared because other
app views may use it; the LiveKit grant is never written to it.
Host-requested disconnects do not emit a new waiting status back to WinUI, so terminal and paused
labels cannot be overwritten by the renderer's shutdown acknowledgement.

Management and controls are native WinUI, not a hosted React management page. WebView2 renders video
only and reports Live only after a decoded video frame arrives. Waiting for a track, stalled video,
reconnecting, and terminal states remain distinct. Stop and Finish recording remain available when
the provider is degraded. The recording duration remains bounded by backend configuration.

Snapshots and ready recordings open the normal Media Library. Analysis preserves its conversation
ID immediately and its Run ID when assigned, and opens the analysis conversation. These durable
identifiers are distinct from short-lived viewer grants. Completed MP4 recordings continue to use
the normal `MediaPlayerElement` path.

## Local Windows LiveKit

Use the framework's `scripts/realtime-media/docker-compose.windows-host-udp.yml` overlay with
host-networked Ingress and **bridge-networked LiveKit Server**. The SFU explicitly publishes TCP
7880/7881, UDP 7882/3478, and TURN relay UDP 30000-30010. Egress, Redis, and staging also use bridges.

For existing generated profiles, keep credentials/certificates intact. Stop test streams, then apply
the overlay from the framework checkout:

```powershell
docker compose --env-file out/realtime-media/.env `
  -f docker-compose.yml -f scripts/realtime-media/docker-compose.windows-host-udp.yml `
  --profile realtime-media up -d --no-deps livekit
```
