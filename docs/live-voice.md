# GPT-Live on Windows

## Clarification answers and failed reviews

Sending an answer returns HTTP 202 after submission; it does not mean the held task has resumed. The app keeps its pending-answer guard until authoritative Run recovery changes the hold or reports a settled failure for that exact command. Optional `voiceContext.answerFailure: { commandId }` identifies the latest failed answer to the current hold. A matching failure shows an explanation and permits a new explicit answer; it never resends the previous answer or executes the task. Stale or missing failure receipts and older saved markers remain conservative. Older backends without this field remain compatible, but cannot release this guard after an unchanged held review failure.

## Standalone tool selection

Standalone Live calls create their own GAIA conversation and carry the tools selected in Settings. Disabled tools are omitted; an explicitly enabled empty selection grants no tools. Conversation calls use that conversation's existing selection. Exact approval and execution remain backend-owned.


## Call ownership and audio

Standalone and inline calls share `VoiceCallCoordinator`. Native XAML renders call controls, captions,
Activity and recordings; views do not own provider connections. `VoiceInputViewModel` retains typed/image
drafts until acknowledgment and never automatically resends an uncertain submission. Review saved history before explicitly sending again after a disconnect.
Saved typed text and image-only input appear in captions after GAIA confirms message persistence.
These use the saved message identity and remain separate from provider speech transcripts; duplicate
confirmations keep the same row. Command acknowledgment still owns draft clearing.

The model catalog explicitly chooses `/live` or the existing `/realtime` runtime and advertises allowed
transports/fallback. Voice selection does not change the conversation's reasoning model. GAIA's
authenticated socket remains the control channel for WebSocket, self-hosted LiveKit and LiveKit Cloud.
An RTC failure is not a successful WebSocket test. Existing Realtime behavior remains available.

WebSocket uses native mono PCM16 at 24 kHz, paced capture and bounded playback with consumed-sample
reports. Microphone mute clears queued input locally; output mute is independent. The rendering thread
uses scoped Windows multimedia scheduling. Queue limits and stale-input protection remain unchanged;
overflow causes explicit teardown rather than silent sample loss. Caption and saved-message rendering use a separate bounded dispatcher queue so a slow timeline does not block PCM ingestion or playback reporting. Stale call callbacks are fenced; presentation overload fails explicitly.

RTC uses the bundled official JavaScript SDK in a dedicated audio-only WebView2 bridge. Visible controls
remain native. The bridge accepts messages/navigation only from its packaged origin, allows microphone
access only for an explicitly started call, denies camera/downloads/external navigation and keeps room
credentials in memory. It remains alive during minimization and disposes when the call ends.

Readiness requires the advertised local and worker checks, completed browser playback preparation and an actual inbound receiver report. Valid quiet receiver statistics are sufficient; missing receiver statistics never become zero-valued playback reports. Receiver loss mutes audio, removes local readiness and uses the existing 25-second recovery deadline. Statistics captured before reconnect cannot re-establish readiness. Renewal updates authorization without
restarting a healthy call. Recovery stops audio, discards obsolete input and restores backend-owned
context with finite retries. Ready restores the backend's retained explicit recording opt-in within the same call; a new call starts off, and no recording command is resent during recovery.
End Call stops local audio immediately while accepted Runs and pending approvals remain recoverable.

## Activity, input and saved audio

Activity presents named tasks, clarification, exact approvals, authoritative results, tools and artifacts.
Approval/rejection bind to the current request and arguments; uncertain decisions remain disabled until
fresh recovery resolves them. Task cancellation is separate from rejection and End Call. Opening or
closing Activity does not stop audio or lose pending work. Both typed and image-only input use backend
acknowledgment before clearing drafts.

Full-call recording requires separate consent and starts unchecked. Archives retain microphone and
assistant tracks; they do not prove exactly what the listener heard. Partial/gap labels stay visible.
No provider recording retrieval or application-storage mode is introduced.

Original-message replay validates clip identity/revision and refreshes private URLs. Recording updates
wake readiness checks, with bounded polling as fallback. During a call, replay shows the blocking
explanation. A message without a clip points to recordings rather than synthesizing replacement audio.
Collection playback refreshes each segment URL; completion returns controls to Play. History opens
without a provider connection. ZIP export streams to the native Save picker, and cancellation/teardown
stops transfer and playback.

The framework's `docs/docs/core-concepts/live.md` describes the backend contract.

## Build and automated checks

Use .NET 10 and Node 24:

```powershell
dotnet build src/GaiaDesktop.sln -c Debug -p:Platform=x64
dotnet test src/GaiaDesktop.Tests/GaiaDesktop.Tests.csproj -c Debug
dotnet build src/GaiaDesktop.sln -c Release -p:Platform=x64
dotnet test src/GaiaDesktop.Tests/GaiaDesktop.Tests.csproj -c Release
# From tools/voice-audio:
yarn install --immutable
yarn check
yarn test
yarn build
```

[`tools/voice-audio`](../tools/voice-audio/README.md) is the source/build/test project
for the bundled LiveKit WebView2 audio bridge. It is needed to maintain that bridge;
Node and Yarn are development tools, not installed-app runtime requirements. The
native C#/XAML app packages the generated JavaScript and HTML from `Assets/VoiceAudio`.

## Windows PCM output

GPT-Live's WebSocket audio is submitted as PCM16, 24 kHz mono to the system XAudio2 engine through Vortice.XAudio2. Native playback consumes owned buffers without calling managed code on its audio thread. The existing one-second queue budget still applies; overload fails explicitly rather than growing the queue or dropping speech. Small network frames are coalesced, and the final partial block is submitted after a bounded input gap. Mute, interruption and End Call destroy the owned voice before releasing its buffers.

LiveKit continues to use its dedicated bundled WebView2 audio bridge. Ordinary Realtime playback and saved original-audio replay retain their existing implementations.
