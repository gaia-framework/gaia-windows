# Windows Identity page acceptance

Use a disposable GAIA account on a loopback backend with Adaptive Identity and its reflection worker enabled. The account must have a named assistant, a linked reflection, an owner-corrected project entry with an accessible source message, and at least one profile tendency in the reset preview. Its journal needs enough entries for scrolling. The test opens production WinUI pages with local test credentials and in-memory settings in a separate build configuration. It does not save the editor drafts or confirm reset.

The test uses the production shell, including its navigation rail and content frame. It compares Identity and Assistants at wide and narrow widths and checks that opening a different top-level destination clears the previous return path.

On Windows with the desktop development prerequisites installed, run from the repository root:

```powershell
./tools/identity-acceptance/Run.ps1 -LoginFile C:/private/disposable-login.json -EvidenceDirectory C:/temp/gaia-identity-capture -EntryId <corrected-entry-id>
```

The login file must contain `email` and `password`. Keep it outside source control. The default API is `http://127.0.0.1:3001/api/v1`; override it with `-Api` for a different local backend. The indicated directory receives rendered screenshots and a receipt. Each run replaces these evidence files. Inspect its contents before sharing screenshots because the journal and chat can include private text.

## Contextual planning smoke test

Run `./tools/identity-acceptance/Run.ps1 -SyntheticContext -EvidenceDirectory artifacts/context-ui`
without a login. The unpackaged WinUI app renders the Insights, Activity, New chat and Edit chat controls
against in-memory HTTP fixtures. It checks long goal names, invalid time budgets, wide and narrow forecast
layouts in both themes, draft-only addition of a build check, and Fresh precedence. It also verifies the
keyboard defaults for read-only previews and accessible names for goal actions. The receipt and PNG captures
stay in the ignored output folder.
This check does not exercise the backend planner, physical devices or a voice provider.

Use `-Insights -LiveContext -LoginFile <disposable-login> -Api <loopback-api> -EvidenceDirectory artifacts/context-ui/live`
to exercise the actual server decisions. The disposable account needs an active Personal goal and contextual planning
enabled. This runs the time and target previews, compares their wide and narrow layouts, rereads the saved goals and
revision to check for changes, and verifies support for the chat preference. The disposable fixture token can be used
in place of an email and password. The smoke test does not create or approve a proposal.

## Voice model checks

For a catalog that supports both delegation modes, pass `-VoiceModel meta:muse-realtime-voice-1.0`
with `-VoiceToolHandling client` or `-VoiceToolHandling responses` to select that option on
the page before connecting. Omit the option to inherit the server or assistant default.
A disposable login may specify `web` for a loopback origin other than `http://localhost:3000`.
Add `-VoiceScenario StreamingCaptions` for models that stream both speakers' transcripts.
The smoke test verifies that the preview changes before each speaker's committed text
and clears when both final captions arrive.

Run `-Insights -VoiceModel azure:gpt-realtime-2.1` and `-Insights -VoiceModel azure:gpt-live-1.1`
separately with distinct evidence directories. Supply a disposable loopback login and configure
the desired model and its worker on the backend. Each run opens the production Voice Chat page,
selects the exact catalog entry and asks a synthesized question using the app's session commands.
A test audio device supplies 24 kHz mono PCM and records the assistant's returned audio to
`reply.wav`. No physical microphone or speaker is used. Check the recording as well as the
automated transcript, playback and disconnect checks. Each call can incur provider charges and
leaves a conversation in the test account.

To exercise work continuity, first run the Activity round trip below on an empty test owner.
Then use the same account and a separate evidence directory for each voice command.

- Add `-VoiceScenario PrepareRelease` with a managed Live model to hear a preview of the saved
  release checklist. The check verifies the assignment, steps and track-only permission, and
  that the preview leaves the review checkpoint and Activity revision unchanged.
- Add `-VoiceScenario CheckRelease` in a new call to ask about the completed assignment.
  If the similarly named objective also matches, the caller clarifies the selection.
  The check requires a matching work lookup receipt and verifies its status.
- To test a provider that rejects Realtime setup, add `-VoiceScenario SetupFailure` using
  a deliberately incompatible deployment on an isolated backend. The test expects a visible
  error, no microphone capture and an available reconnect command.

### Managed LiveKit audio

Add `-VoiceRoom` to a managed Live check. The isolated deployment must prefer WebRTC and
disable WebSocket media fallback. The acceptance build loads a synthetic microphone ahead
of the packaged WebView2 bridge, mutes physical output and saves the assistant's remote
track to `reply.webm`. Listen to that recording alongside the receipt and transcript.
The check verifies the native mute controls against the media tracks, checks the conversation
scope and confirms the WebView closed without playing WebSocket audio.

Use `-RecoverRoom` to interrupt the test room's signaling socket before the question. The
test requires a new open socket and the original session before sending speech. It does
not simulate a loss of the whole network.

Use `-VoiceScenario FreshRoom` after the Activity round trip to check a Fresh voice call on
the same disposable account. The test temporarily changes the account default and restores
it on exit. Review the response for disclosure of the earlier assignment. Follow with
`-VoiceScenario CheckRelease` to verify that a regular call can still retrieve the work.

## Insights review

Use `-Insights -RoundTripActivity` on a disposable loopback owner with Activity and Insights enabled and no pending drafts. This drives the native briefing, assignment preferences, an ongoing objective, an edited proposal, one manual assignment, replanning, learning, a routine and the explicit review checkpoint. It captures wide and compact layouts and restores the assignment preferences through Insights. The owner retains test activity, an objective, a routine and review history.

The same test simulates another device by sending separate SDK requests while the draft and milestone dialogs remain open. It replaces the draft and advances the first milestone. Confirming the stale dialogs must leave the replacement unsubmitted and the second milestone untouched until a fresh review.

Run `-Insights -LiveActivityVoice` separately with an authorized Live provider and a disposable account on a loopback deployment. This creates a personal voice conversation and sends a question synthesized by Windows through the SDK. Enable delegation planning outside shadow mode. The test requires `get_briefing`, `plan_next_steps`, `use_routine`, `find_work` and `propose_routine` to be discoverable. It checks a completed `get_briefing` call, received audio and an unchanged review checkpoint. The test uses the WinUI call panel with a silent audio sink. It never opens the microphone. The provider can charge for the call and the account retains the conversation.

Use `-Insights -RoundTripHorizon` separately with a disposable owner on a loopback server.
Enable Insights and planning. This creates a two-step goal, verifies timing,
checks off a step, confirms replanning, captures dark and compact light layouts and removes
the test goal. If weekly working hours are available the test also rejects a Sunday overlap,
verifies an overnight shift on a second read and restores the original schedule. On servers
with zone editing, it also rejects a raw offset, exercises the device shortcut when available,
saves Europe/Paris with the schedule and verifies that Delivery agrees before restoring the zone.
Enable Voice offers to exercise and restore spoken briefing preferences.
Enable personalized outcome learning for the feedback summary capture. An existing forecast
with a linked insight also exercises evidence navigation.

Use `-Insights -ReviewSetup` with a disposable owner with Insights off and no source grants.
The smoke opens setup, selects saved memory, verifies alert defaults and cancels the draft.
It checks the server revision to ensure no permission changed.

Use `-Insights` to run the Insights checks instead of the Identity checks. The disposable account needs
Insights enabled, a personal update awaiting review and a server supporting review and quiet previews.
The login JSON can also contain a disposable `GAIA_INSIGHTS_FIXTURE_TOKEN` and its matching
`GAIA_INSIGHTS_FIXTURE_API` loopback URL. This mode exercises the native page in dark and light themes,
checks compact and desktop layouts, opens evidence and compares settings without saving them.
It checks whether the optional daily model limit matches the server. The default smoke also cancels
a discussion preview, opens and edits a separate draft, then cancels back to the authorized insight
without sending a message or creating a chat.
Add `-MarkReviewed` to advance the disposable account’s review checkpoint once and verify the live
session event, inbox and read state. Omit that switch when reusing the same unreviewed batch.
With Learned memory and Commitments already selected, add `-RoundTripDateQuestions` to save
the opposite date question preference, read it back, then restore and verify the original choice.
This optional check writes two revisions on the disposable account.

Use `-Insights -RoundTripReliability` separately against a disposable owner with an active
Personal commitment that has a confirmed deadline and supports protection. The owner needs
Learned memory, Tasks and Watchers, Commitments and Dependencies. Start with default priority
settings, personalization off and no alert channels enabled. This check opens the Windows
settings sections, cancels an automatic reminder grant, saves and verifies an alert policy,
then protects and unprotects the commitment, records feedback and acknowledges the alert.
It restores the original settings if their revision is still current. Item history remains
on the disposable owner.

Use `-Insights -RoundTripRanking` with two active Personal commitments and all delivery and
learning options off. This rates both commitments, applies, restores and dismisses the proposed
change in WinUI, checks the original permissions and restores the disposable owner’s preferences.

Use `-Insights -RoundTripTiming` with three active Personal commitments from saved memory.
Start with personalization, notifications, voice and scheduled briefings off. The test
snoozes three items, opens delivery settings, applies and restores a scoped briefing
preference, dismisses the suggestion and forgets the learned signals. It restores the
owner’s original preferences. The three items stay snoozed on the disposable owner.

For a read-only Activity overview, set `$env:GAIA_ACTIVITY_INSPECT_ONLY = 'true'`
and run `-Insights -RoundTripActivity`. The test opens the desktop and compact briefings
and verifies that viewing the page leaves the review checkpoint unchanged.

To inspect an existing assignment without changing it, set `$env:GAIA_ACTIVITY_INSPECT_ID`
to the assignment UUID and run `-Insights -RoundTripActivity`. This opens the assignment
using the normal deep link and compares its status and revision with a second SDK read.
For a pending change or an available daily check, the test opens the confirmation and closes it
without approval. It captures desktop and compact views. Remove the variable before
running the full, state-changing round trip.

For a read-only routine review, set `$env:GAIA_ACTIVITY_INSPECT_ROUTINE` to a disposable routine
UUID that has at least one recent assignment and a historical saved default. Run
`-Insights -RoundTripActivity`. The test expands the old values, captures desktop and compact
layouts and opens the recent assignment. Only use synthetic data. Clear the variable afterward.

To select an exact managed Live model, set `$env:GAIA_ACTIVITY_VOICE_MODEL = 'azure:gpt-live-1.1'`
before running `-Insights -LiveActivityVoice`. The test requires that configured ID in the
Windows voice picker, captures dark and light layouts and connects via the selected model.
Clear the variable to use the first configured Live model.

To exercise voice lookup after the Activity round trip, set `$env:GAIA_ACTIVITY_VOICE_LOOKUP = 'true'`
and run `-Insights -LiveActivityVoice` on the same disposable owner. This asks about the completed
release checklist. Remove the variable to run the ordinary briefing check.

Use `-Insights -RoundTripSituations` separately on an isolated owner with an active Personal goal
and a suggested or available insight. The smoke opens evidence, confirms a link, excludes and
restores it, and changes and restores the account investigation limit. It checks both desktop
and compact layouts. Link history remains on the disposable account.
Add `-RoundTripQuestions` with four additional active commitments, feedback learning off and
no existing feedback or notifications. This submits four conflicting ratings, explicitly
accepts, reverses and dismisses a clarification, then restores the account’s learning settings.

Run `-SyntheticInsightActivation` separately without a login to check foreground and background
delivery, stale notification rejection, a follow-up receipt and suggestion review. This captures
the native UI with a simulated transport. It does not register a real push endpoint.
The final scenario drives a synthetic active call in the Windows voice panel. It verifies
the prompt, waits for an explicit spoken answer and synthesizes both utterances with
Windows speech and a muted local media player. It leaves system audio settings unchanged.

```powershell
./tools/identity-acceptance/Run.ps1 -Insights -Api http://127.0.0.1:32571/api/v1 -LoginFile C:/private/disposable-login.json -EvidenceDirectory C:/temp/insights-capture
```

## Conversation history and pins

Run `./tools/identity-acceptance/Run.ps1 -SyntheticConversation -EvidenceDirectory artifacts/conversation-ui` for an isolated WinUI test. It exercises the keyboard command handler, pin grouping, a 100,000-message fixture, the four-page window, returning to the latest message, and a scoped source with a retained draft. The fixture never contacts a provider.

For a disposable shared loopback account, set `GAIA_WINDOWS_ANCHOR` to the UUID of message 250 in the 100,000-message **Atlas release journal** fixture. Supply a private login file containing email and password and run `./tools/identity-acceptance/Run.ps1 -LiveConversation -Api http://127.0.0.1:4371/api/v1 -LoginFile <path> -EvidenceDirectory artifacts/conversation-ui/live`. This test pins, opens and unpins the six-message **Desktop testing** fixture. It checks both paging directions, opens the Atlas citation in WinUI and verifies its read sequence is unchanged. The evidence directory receives screenshots and a receipt. Keep these local and use synthetic accounts only.

For the cross-device **Release** demonstration, use a separate disposable loopback account. Pass the older React-pinned chat ID in `GAIA_WINDOWS_SHARED_PIN` and the newer Android chat ID in `GAIA_WINDOWS_SHARED_ANDROID` to the same `-LiveConversation` command. WinUI checks the two identically named chats by ID, verifies their activity order and opens the newer chat. Set the following options only in the process running this test.

- With `GAIA_WINDOWS_SEND_RELEASE=true`, the Windows SDK requests one model response about Android packaging. This can incur a provider charge. The fixture must still have exactly 49,998 messages and use the configured test model. Leave the option unset for a read-only run.
- After iOS unpins the older chat, use `GAIA_WINDOWS_RECONNECTED=true` and a new evidence directory. This checks both chats are back in Recent. Leave the send option unset.
- Add `GAIA_WINDOWS_VERIFY_PIN=true` on that reconnect to exercise the native pin shortcut and unpin the 50,000-message Android chat. The test checks the server revision and the retained draft. Use only on the untouched Android pin fixture.

To check a voice handoff, run `-LiveConversation` separately with `GAIA_WINDOWS_VOICE_HANDOFF` set to the test conversation ID. WinUI opens the chat and checks each source against its original answer and message IDs. If an answer cites multiple messages, the test opens the first, chooses **Next source**, and captures both previews in the same dialog. Use two chats with identical titles and dates to exercise that case.

Run again with `GAIA_WINDOWS_RECALL_DISABLED=true` after disabling recall, or point it at a Fresh voice chat, to check for stale source links. This switch changes the test expectation only. Opening the conversation can update its read receipt.
