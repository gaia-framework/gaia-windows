# Live voice on Windows

## Choose a Live model

Choose a model in **Voice Chat** or the call menu in a conversation. **Settings → Realtime Voice**
sets the provider, model and voice for future calls. GAIA lists configured models and their available
voices.

OpenAI defaults to **GPT-Live 1.2** when available and you have no saved selection. You can
still select **GPT-Live 1.1** or Realtime. Azure uses its own deployment defaults.

Use **GPT-Live 1.2** under OpenAI to share your camera during a call. Use **Tool handling**
to choose GAIA or provider delegation when the server offers both. Windows checks the active
call's video capability before offering camera controls. GPT-Live 1.1 and calls with video
disabled have no camera button. With **Provider (Responses)**, a delegated task can also
receive sampled frames from shared video. Sending a saved image is separate and requires
an image-capable reasoning model in the conversation.

Both Gemini Live models use the same call controls, rolling transcript, delegated tasks and
approval flow. Gemini Live 1 also accepts typed messages and images. During a Duplex call, speak
to GAIA and it can respond while you talk. An existing text draft stays available after the call.

## Share a camera

Calls start with the camera off. If the model and deployment allow it, choose **Share camera**,
pick a built-in or external camera, then choose **Start sharing**. Select **Cancel** to leave
the picker without starting capture. The large preview keeps live captions, microphone,
speaker and end-call controls in view. Choose **Switch camera** to cycle through available
devices. Opening **Activity** stops camera sharing so you can review a task or approval.

The live preview runs locally. The status beside it shows how often Windows can send video.
When the selected model and the active session both allow streaming, Windows sends H.264 over
GAIA's authenticated call connection. GPT-Live 1.2 defaults to 30 fps. Deployments can allow
up to 60 fps. The actual rate depends on the camera, encoder and network. Windows prioritizes
speech and drops late video frames. GPT-Live 1.2 requires H.264. If your server, camera or
Windows codec cannot stream, Windows reports that video is unavailable and keeps the audio
call connected. Gemini Live sends up to one JPEG per second while the local preview stays live.

Frames stay out of the Media Library. Muting the microphone keeps the camera on. Choose
**Stop sharing**, press **Esc**, switch away from the window, leave the call view or end
the call to turn the camera off. Reconnecting does not restart it.

No camera is required. The audio call continues if a camera is unavailable.
If access is denied, choose **Open camera settings** to review Windows permissions.

## Selecting a managed model

Open **Voice chat** and choose the provider, model and voice. You can also select the
model in a conversation. When providers use the same model name, the provider label
distinguishes them. A server with only a managed Live deployment can offer calls without
configuring its older Realtime endpoint. An existing Realtime configuration keeps its
default when both runtimes are available.

For example, a configured `azure:gpt-live-1.1` model with runtime `live`, protocol version
1 and route `/live` uses GAIA's managed session. The app sends the full ID to GAIA.
Azure deployment names and credentials belong on the server. If the model is missing,
check the signed-in account's voice catalog and server availability before changing
the selected voice.

## Checking assignments from a new call

When your server offers `find_work`, ask about a named assignment in a normal private call
in the same personal, project or assistant scope. Include “completed” to check recent history.
GAIA can ask which one you mean when several items match. A new call can read current status
without restarting the previous task. Fresh calls cannot retrieve this context.
A routine preview never starts work. In a managed chat or GPT-Live call, select
`get_briefing`, `use_routine` and `propose_routine` if using a custom tool list.
Preview the saved defaults before asking GAIA to save a draft. Verify the title and
version in the approval. Open **Activity** for a separate review before starting it.
A provider Realtime call can perform an authorized lookup or preview. Use **Activity →
Briefing** to create the draft in that case. Fresh calls exclude these tools.

## AI Companion

When enabled for text chats, the companion occupies the run status position above the first visible part of the reply. After completion, the usual status and duration return there if run status is enabled. Long replies can scroll the companion out of view along with the start of the answer.

During a Live call, starting a new turn interrupts the previous gesture even during a quiet pause. Corrections to the same caption do not keep restarting the animation.

Use **Pop out** to keep the companion and transcript in a separate window. **End call** and **Open Voice Chat** stay below the scrolling transcript. One window displays the companion at a time. Minimizing or closing the pop-out returns the companion to Voice Chat or, if the call continues on another page, the compact call controls. Restoring the pop-out brings the companion back there without replaying an earlier gesture. A new call starts with the message field in view even after scrolling through a previous recording.

Open **Settings → AI Companion** to preview the local 3D character and select Balanced, Calm or Lively reactions. Settings are stored separately for each server and account on this Windows device. Automatic voice, text, background and personalization options start off. Turning the master switch off hides the companion and stops further reaction requests. Turning it back on restores saved options.

- **Live calls.** Enable the companion during an inline or standalone Live call, or choose automatic display for new calls. Leaving an inline chat with its companion active keeps the call available in a compact window. Use the microphone, speaker, return and end controls there. Standalone calls still use the existing background mode and Voice Companion window. Legacy Realtime sessions have no GAIA Live session ID and keep their existing controls.
- **Text chats.** Activity shows local progress, approvals and completion. Expressive (AI) can request a reaction to the new message in the open chat. It sends the run ID and selected preferences so GAIA can access up to 480 characters of the triggering message. A tool or research update and a separate approval update can also request reactions. Restoring a chat never submits an old message for interpretation.
- **Background tasks.** Key updates keeps active chat work available for review and reports approvals and results. All activity also includes ongoing work. The compact window opens the original conversation. It cannot submit an approval. Background work sends no companion requests.
- **Privacy and motion.** A visible animated Live companion can request AI reactions based on up to four recent, post-activation captions of up to 480 characters each. Task activity can be sent separately without captions. Personalization allows available GAIA memory and identity preferences. AI decisions may incur additional usage. A still image or Windows reduced motion skips reaction requests and the 3D scene.

The app packages the shared renderer in `Companion/index.html`. Native code owns authenticated GAIA requests. The WebView2 scene receives animation settings, activity and validated reaction fields only. A missing decision endpoint or timeout leaves neutral motion. If WebView2 cannot initialize the scene, the native control retains the bundled still image. The renderer has no microphone access and never controls audio playback or reconnection.

Keep `Companion/voice-companion/calm.png` alongside the shared WebP asset when updating the renderer. XAML uses the PNG so it can show a still frame without activating a Windows media extension during layout. Check the Settings preview by scrolling it partly into view, minimizing and restoring the window, then turning still mode on and off. The animation should resume when visible.

After hangup the client reads the final session state. It continues checking while recordings, approvals or outstanding tasks need updates. A rejected history request pauses further reads until the call has a fresh ready connection. A finished session with settled work needs no periodic requests.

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

After a delivery gap of at least 400 ms drains the device, a burst can leave playback
behind real time. If the queue reaches 400 ms and Windows reports fresh playback
progress, the app can shorten sustained silence while keeping at least 150 ms queued.
It first preserves a 150 ms quiet lead-in. Only whole frames containing exclusively
PCM16 values of −1, 0 or +1 qualify. Any other sample preserves the entire frame and
resets the lead-in. Playback reports count skipped samples as discarded, capped at the
measured underrun. A full queue allows up to 100 ms of asynchronous backpressure
for the device to report progress. Persistent overload still ends the call.

LiveKit continues to use its dedicated bundled WebView2 audio bridge. Ordinary Realtime playback and saved original-audio replay retain their existing implementations.
