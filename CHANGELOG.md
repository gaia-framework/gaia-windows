# Changelog

## Unreleased

## v1.20.0 - 2027-01-02

- If Assistant loses confirmation of a check retry, refresh tasks to see the latest result before making further changes. Your draft stays in place.

- The Code task list now counts current, unarchived work. Inspect failed checks, retry incomplete verification and clear one failure alert without archiving the task. Gaia.Sdk 4.13.0 adds optional recovery evidence and project actions.

- Assistant can review, approve, verify again and remove individual Code devices. Gaia.Sdk 4.13.0 adds trusted device proof and removal alongside the existing temporary pairing API.

## v1.19.1 - 2026-12-31

- Simplified form overload generation in the SDK tooling. The generated client, Gaia.Sdk 4.12.0 and Windows app package are unchanged.

## v1.19.0 - 2026-12-31

- Gaia.Sdk 4.12.0 covers the Framework 1.19.0 HTTP contract. Existing callers keep their voice history cursors, Activity variant names, image initializers and dictionary-based clone requests. The new voice filter is available as the named `pendingOnly` argument.

- Code keeps pending questions and approvals visible in task search. Routines wait for their prerequisite checks before a manual run.
- Publication prompts show the task’s chosen base branch. Assistant uses Gaia.Sdk’s optional `FollowUpGithubHead` to send the displayed pushed commit on direct GitHub review follow-ups.

- A delayed error from a previous voice call can no longer disconnect its replacement in chat. Hangup now finishes even if you close the app or Windows cannot reset the playback device.
- Cancelling an SDK user-event or transcription stream now stops delivery even when more events are already buffered.
- A chat attachment now respects Code tools you turn off while the file is being prepared. Turning on additional tools takes effect on the next send.
- When a run pauses for another approval, the composer returns to Send instead of staying on Stop.
- Saved images stay visible when the download timeout expires just after decoding. Reusing a preview clears the previous image's details and actions.
- If microphone capture fails in a standalone Realtime call, the app shows a warning. You can still type and hear replies. Reconnecting waits briefly for Windows to release the previous recording. A successful retry clears any warning from the old input. If Windows cannot release a partially opened microphone, restart the app to try again.
- Personal chat now shows the Code permission mode, task count and host.
  The settings panel closes when you send a message so you can follow progress.
- A completed Assistant reply stays visible if Windows notifications are unavailable.
- The optional target date in Insights stays blank until you choose a date, including after you clear and reopen a goal.
- Video completion and failure alerts now follow the Scheduled tasks notification settings and open the Media Library.
- Insights keeps your suggested step or forecast preview open when you refresh an unchanged plan, including the first refresh after editing a goal.
- Chat now ignores late voice setup errors during call transfers so provider details stay out of notifications.
- The layer editor now uses native status elements for selection and feedback. Voice playback errors retain their permission, interruption and format categories.
- Gaia.Sdk 4.12.0 adds `CreateVideoNotificationWithResultAsync` for matching saved notifications to live events and parses image URL expiration times independently of the device's regional settings. Existing callers and wire contracts remain compatible.

- Start and follow a Code task from a saved personal chat. Review suggested
  instructions, choose the repository and model, and open the task for changes,
  checks, follow-ups or Stop. Code uses Assistant’s existing GitHub connection.
- Code shows changed files and check results before the follow-up form. A
  shortcut jumps to the form, and the task list highlights pending input.
- Gaia.Sdk adds conversation-scoped Code listing and task creation, optional
  chat capabilities and task bindings without changing existing callers.

- The Windows SDK can list repositories from the existing GAIA GitHub connection, import by repository ID and refresh or remove a managed import by target and revision when the server enables the feature.

- When the server supports chat without a checkout, start in chat and choose
  a repository on a later turn. Open an existing session in GAIA Code for
  Windows or the configured web client using only its session ID.

- **GAIA Code SDK.** Clients can choose a starting branch, limit additional
  repositories and select an advertised access mode when creating a task.
  Clients can also discover current branches and preview the selected Local
  Agent commit. Existing status calls keep using the default branch.
  Session summaries can identify the parent conversation and access level.

- **Code page.** Choose an optional task branch for either host and review the
  exact commit, destination and pull request before each GitHub action. Merging
  requires typing the task branch and a separate server grant.

- **GAIA Code SDK.** New tasks can request a branch when the server advertises
  custom branches. Paired clients can confirm GitHub actions granted for the
  reviewed commit. Older servers keep the existing publication restrictions.

- **Windows SDK pilot migration.** If you built against an earlier GAIA Code preview,
  move per-turn settings into `CodeTurnOptions`. Use `CreateTurnAsync` for a new task
  and `CreateLocalTurnAsync` with `expectedBase` for a local checkout. Both accept
  optional `CodeAgentOptions`. For a follow-up, pass the turn options to
  `SubmitTurnAsync` and supply the attempt when targeting a running turn.
  Pass a `CodeHunkSelection` to `ChangeHunkAsync`. Replace property reads with
  `GetModelChoices()` and `GetSavedRevisions()` to request a fresh collection.
  These changes affect the unreleased pilot API.

- The Code page now has searchable tasks with visible status, a compact view for narrow windows and clearer pairing instructions. Press Escape in search to clear the filter or return to the task.
- The Code page frees inactive task history when you switch sessions and cancels tray status checks when you leave the page. The SDK reports empty intermediate turn pages and repeated voice history cursors instead of requesting the same page again.
- Paired Code clients can discover interactive browser targets, view the current frame and hand control between the user and the task lead. Existing clients can ignore the optional capability and activity fields.

- Code clients can choose shared task files, separate Git worktrees or advice only for delegated work. Open a specialist to page through public messages and inspect file changes.

- Code clients can select a server-supported delegation mode when starting a task and inspect each specialist's assignment, status, report and separate context snapshot.

- Code clients can upload images, audio and video, include attachment IDs in new, local and queued turns, and read saved attachments from session history. Text-only requests keep their existing wire format.

- Code clients can steer a running task at its next model request and read the delivery status for each instruction. Queued follow-ups and permissions are unchanged.

- The SDK supports Code question groups, including per-question voice drafts and a single submission for all answers and skips. Existing single-question calls retain their request format.

- Stop requests can carry the active Code attempt ID alongside the version. Windows Assistant Code includes that ID when available.

- Code sessions now expose absolute history positions. New methods read older or newer turns and paged call transcripts without changing existing speech methods.

- Paired Code applications can fetch supported voices, request read-aloud audio for a saved turn, exchange call audio and retrieve transcripts and saved clips. Earlier Code interfaces are unchanged.

- The Code page shows expandable public reasoning summaries on the current and previous turns. The disclosure arrow and screen reader state follow the open section.

- Paired Code clients can review session debugger and tool grants, send them with manual turns and revoke both without submitting a prompt. Queued turns preserve the current session grants.

- Code clients can inspect pending tool requests and approve or reject one request at a time. The SDK never replays a decision after an authentication challenge.

- Windows Assistant’s Code now offers supported reasoning levels next to the model for new sessions, follow-ups and queued messages.

- Code clients can query per-model reasoning levels and set, clear or inherit an override on new tasks and follow-ups, including queued turns. Previous SDK method signatures remain available.

- Code clients can renew an active pairing on servers that offer renewal. Older pairings keep their fixed expiry.

- Code turns can include public updates, tool status, usage totals and the last request's context usage. Callers can fetch captured tool details on demand. Older servers can omit these fields.

- The Code SDK exposes optional pending questions and compaction status. Clients can answer or skip a question and rename a session on supported servers. Existing session constructors remain compatible.

- The Code SDK supports debugger-only copies, renewable session idle intervals, browser viewport resizing, navigation, typing and scrolling. Existing capture and click operations remain available on older servers.

- The Windows Code SDK exposes the server's optional draft scope so editors can isolate recovery data by account. Existing servers can omit it.

- The Code SDK rejects duplicate commits and stale pushes before sending a request. Paired clients need an explicit server grant for each GitHub action.

- Windows SDK debugger launches can specify a source file for initial breakpoints separately from the entry point.

- The Code SDK discovers adapter profiles on paired shells. New actions include frame and thread selection, variable expansion, conditional breakpoints, watches and isolated browser captures. Older shells retain the Python and Node.js launch options.

- Windows clients can request isolated debugging on a specific task turn and display revision-tagged browser evidence. Queued turns cannot request debugger access. Local debugger sessions do not grant shell input.
- Gaia.Sdk exposes structured debugger snapshots and explicit debugger actions on the existing paired shell lease. Existing shell callers keep their current constructor and line input methods.
- Paired clients can preview managed rebases, submit cumulative conflict choices and apply a ready preview against the reviewed commit and source tip.

- Gaia.Sdk adds paired comparisons between saved revisions, versioned merge previews and approved workspace extensions. Code routines show prerequisite checks and wait for a passing result before starting a run.

- Gaia.Sdk preserves the optional routine identity on Code sessions so clients can distinguish automated reviews from destinations for a manual handoff. Existing session constructors are unchanged.
- Paired Code clients can save or forget two check requests. The SDK exposes the saved task versions, review revisions and request IDs for explicit recovery.

- Choose a model for the next Code turn on compatible servers. Preserve drafts across refresh and queue a follow-up during an active run.
- Review each checked revision separately for commit, push and GitHub draft approval. Local worktrees report when the last review is stale or unavailable.

- Open **Code** on compatible servers to manage sessions, review changes, leave comments, rerun checks and approve individual Git actions. Pair the independent Windows workbench when permitted.
- Gaia.Sdk adds typed session, pairing, per-target permissions and numbered Git review operations. Existing Assistant credentials remain separate from Code-only connections.
- Select an approved Local Agent repository by name, host and branch. Added or deleted files now have one line-number column, while mixed edits keep both.

## v1.18.0 - 2026-12-23

- Save team templates with dependencies, evidence requirements, execution strategy and project scope on compatible servers. Inspect the dependency graph, workspace revisions, peer threads and review evidence in chat and Live.
- Pin a saved team revision on workflow agent steps or choose local teams when importing into a project. Configure exact or structured results, independent review, request limits and exclusive resources on team tasks.
- On compatible deployments, opt into project knowledge, reserve read-only or exclusive resources, and choose fallback models per saved role. Review model changes and earlier findings on the team board.
- Gaia.Sdk 4.11.0 adds optional coordination fields and template creation while preserving existing preset and team constructors.

## v1.17.0 - 2026-12-23

### Agent Teams

- Choose **Agent Teams** under **Agent delegation** on compatible servers to plan tasks, assign workers and review evidence from chat or Live. Save role presets for future conversations. Standard delegation remains the default.
- Find team turns in **Inspect conversation**. Open **Inspect run → Agent team** to compare worker timing, dependencies, decisions, message retrieval and costs. Open the exact attempt when its child run is available.
- The team board distinguishes pending, retrieved and unretrieved messages. It stays read-only while the parent finishes and receives the final message status.

### Chat history and pins

- Pin chats from the chat menu or with Ctrl+Shift+P. Pins sync across devices without changing recent activity. Chats with the same title show a number and local activity time.
- Browse long chats in pages, jump to the latest messages and step through cited messages without leaving a draft or call. These capabilities require a compatible server.
- Retry an unavailable chat list without losing the selected chat or its pins. Pin actions disappear if the server withdraws support.
- Keep links to deleted and Fresh chats hidden even when an earlier history or voice response arrives late.

### Image layers

- Use **Edit layers** on PNG, JPEG and WebP images in the Media Library or chat. Compatible servers offer Ideogram 4.6 for automatic or guided separation of objects and text, and Ideogram 3 for text only. Nano Banana images keep their original editor.
- Open layers prepared in chat without repeating extraction. Keep edits while working with text or dragging a layer.

### Gaia.Sdk 4.10.0

- Use the optional Agent Teams client and inspect team assignments, review history, message retrieval and usage. Evaluation samples retain a separate summary without board contents.
- Pin chats and request message pages with typed methods. Existing array reads remain available. Pin, message sequence and conversation source metadata are optional.
- Prepare layer documents with model and prompt options or reopen a prepared document by ID. Existing calls using only a source media ID remain available.

## v1.16.0 - 2026-12-22

### Conversation and run inspection

- Use **Chat actions → Inspect conversation** to compare turns, token usage and costs by model. Open a turn to review its run and recorded versions. Gaia.Sdk also supports conversation pages and optional aggregate timing coverage.
- Inspect chat Runs and delegated work from messages and status rows. Review timings, token coverage and approval waits, submit optional feedback and save sanitized evaluation samples on compatible servers.
- Gaia.Sdk 4.9.0 adds Run inspection, evaluation export, feedback and opt-in client experience methods with defaults for existing `IRunsClient` implementations.

### Interactive answers

- Personal chats can show native interactive answers with charts, controls, private saved choices and linked revisions. Choose **On request** or **Automatic** in **Settings → Tools** on a server offering the preview. The default is **Off**.
- Resume private choices after a tool approval and cancel pending answer requests when switching accounts.
- Keep saved slider selections when a revised interactive answer changes only the slider label, including after a model switch.

### Calls, desktop and SDK reliability

- Handle integration callbacks when Windows supplies only the protocol interface. The remote desktop viewer now communicates only through its Windows WebView2 host.
- Keep a new voice call and its draft intact when the previous call finishes disconnecting. Desktop code can now await voice startup, shutdown and text sends.
- Release cancellation resources when authentication refresh shuts down, a WebSocket renewal worker exits, or a recoverable voice call ends.
- Ignore late memory results after closing settings and stop dictation when leaving a chat. Discard queued presence updates when their connection closes.
- Prevent an interrupted voice call from taking over another call or creating an empty chat during prompt lookup. Ignore delayed audio and timer updates after hangup.
- Stop pending device refreshes when leaving the media page.
- Gaia.Sdk waits for live voice send cancellation to finish before releasing the connection.
- Use the Windows system copy of `schtasks.exe` when cleaning up the legacy Local Agent startup task.
- Limit the time spent formatting subagent previews and avoid backtracking when checking prompt variables, MCP settings and device registration messages.

### Desk

- Review contacts, email and files in Desk from Integrations, Activity, chat or a call. Choose account permissions separately, inspect the exact change and confirm it on screen.
- Choose mail tools in **Desk** and use **Ask GAIA** to start a regular chat even if Fresh is your default. Review work from chat or voice, switch between sending and saving a draft before confirming, and open supported original messages in Gmail or Outlook.
- Open a Desk review directly from voice Activity and return to the same task when you close Desk.
- Check contact, recipient and follow-up addresses against the server’s email format before submitting.
- Keep contact verification when moving a recipient between To, Cc and Bcc. Refreshing a hidden recipient leaves it in Bcc.
- Review a replacement voice request before approving or rejecting it. A click on the previous request cannot decide the new one.
- Keep Google and Microsoft permission changes, disconnects and calendar settings with the original account and server during sign-in refresh. Use the older request format when no Desk access is enabled or selected.
- Stop reconnects and pending integration actions when the session or reviewed account changes. Keep contact verification when choosing a private draft’s first mailbox or changing only the domain’s capitalization in a reply. Switching between mailboxes still clears connected recipients.
- See the account and version of each selected contact in Desk. Reviews with unsupported contact fields can be cancelled but cannot be approved.
- Choosing a reply keeps contact verification for the original sender and clears other recipients, including in draft copies. A failed status check locks pending decisions until Desk retrieves the latest review.
- Reopened replies check the original sender and subject. Desk checks document fingerprints before sending an attachment or saving a download.
- Desk explains which Google Docs text changes, where to edit Microsoft contacts and which file destinations are supported.
- Choose among contact addresses, link private nicknames, check mailbox drafts and reuse reviewed documents for private revisions, cloud copies or separate email drafts. Each change still requires review.
- Open private Desk items while Google and Microsoft load. Account lists update without resetting your work, and a slow provider can time out independently.
- Desk review links update as chat and voice results arrive. You can open Desk while the voice companion is active.
- Follow an individual sent message or schedule a private unread Inbox count in Desk with an explicitly enabled Insights mailbox.
- Verify the mailbox and schedule before approving a cancellation in chat or voice. Missing schedules, missing repeat days and conflicting previews leave rejection available.
- Stop mail schedule decisions after an account or server switch. If a recovered chat approval changes any action in the batch, review it again.
- Keep queued Desk decisions with the displayed revision and require a full review for mail tools in older voice sessions. Run decisions, recovery and results stop on a session change during authentication refresh.
- Wait for an account disconnect to finish before saving permissions or reconnecting from another Integrations page.
- Desk shows the correct file format and mail action when switching accounts. Validation names the field to fix, and follow-ups distinguish the due time from your PC’s last check time.
- Gaia.Sdk 4.9.0 adds an optional Desk client for searches, private previews, decisions and downloads. Existing integration calls remain available.

## v1.15.0 - 2026-12-19

- New OpenAI calls default to GPT-Live 1.2 when available. Saved models remain selected, including GPT-Live 1.1 and Realtime.
- Share live video with GPT-Live 1.2 in Voice Chat and conversation calls. A large camera preview keeps captions and call controls within reach. Closing it stops sharing. Reconnecting requires fresh consent.
- Gaia.Sdk adds H.264 video input for GPT-Live 1.2 and keeps JPEG frames available for Gemini. If streaming is unavailable, GPT-Live continues with audio.

## v1.14.0 - 2026-12-18

- Choose Meta Muse Realtime Voice on supported servers. Follow live captions for both speakers in Voice Chat and conversation calls. Switch between GAIA and provider tool handling when the Live model offers both.
- Choose **Only when I ask** in chat settings to keep memory while silencing unsolicited work updates. Fresh still takes precedence.
- Find a step that fits your available time or compare a hypothetical schedule in **Insights → Goals & learning**. Review past outcomes in Activity and optionally add a build check to an editable draft.
- Realtime calls can process interruptions while waiting for playback. A cleared, timed-out or superseded turn no longer counts as completed audio.
- Use Gemini Live 1 and Gemini Live Duplex 1 in Voice Chat or a conversation. Start audio-only, then optionally share your camera at one frame per second. Leaving the call view or reconnecting turns sharing off.
- Gaia.Sdk 4.7.0 adds optional work-update preferences, scoped planning previews and advice, opt-in Realtime playback cancellation, Live camera frames and catalog delegation settings.

## v1.13.0 - 2026-12-17

- Review planning recommendations, adjust automatic revisions, connect objectives to Insights goals and see verified outcomes separately from confirmations in Activity → Briefing.
- Customize saved routines, open recent assignments and check saved defaults before restoring a previous version. Review the relationship when evidence for an Insights goal changes.
- Long routine outlines expand on demand. The editor keeps pasted values intact, focuses the first invalid field and explains how to fix it there.
- Select managed Live models even when the provider has no Realtime deployment. The model picker makes more room for provider names and shows the full selection on hover when names overlap.
- Realtime calls now release the session and show how to recover if the provider rejects setup in chat or Voice chat.
- Voice chat clears stale model choices when loading fails and lets you retry from the same page.
- Unpackaged desktop builds can now connect to managed LiveKit audio rooms without requiring a Windows package identity.
- Active calls put End call, mute and recording controls near the top. Open Call details to review settings and instructions. A roomier transcript separates each speaker turn, and saved audio remains available through Recordings.
- Planning shows prior evidence times in your local time zone, keeps linking examples under How to link steps and hides unused change counters for track-only plans.
- Gaia.Sdk 4.6.0 adds optional planning and evidence fields and version-checked commands. Existing callers retain their current APIs.

## v1.12.0 - 2026-12-16

- Review the top three changes in Activity → Briefing, plan milestones across assignments, and turn completed work into reusable routines. Configure assignment alerts and optional outcome learning in Activity or Insights.
- Keep draft edits when switching destinations in Activity. Windows checks the current assignment and review time before presenting a delayed alert.
- The .NET SDK adds scoped briefing and draft operations to `ActivityClient`. Existing callers can continue using their current APIs.

- Create music in the Media Library using a prompt or an instrumental reference. Listen to tracks in chat, view lyrics, and edit a saved song when the model supports it.
- Gaia.Sdk 4.5.0 adds music model discovery, generation and chat result support. Existing callers can keep using the same media and chat APIs.

- Link release tags, drafts, publication and npm provenance checks to earlier verified merges. Set a change limit for each assignment and review delivery and outcome counts in Activity.

- Inspect exact release targets and private dependency diffs in Activity. When available, approve individual changes or authorize the listed release actions once. The SDK exposes the server’s optional release and dependency capabilities.

- Choose a personal appointment for GAIA to verify, review a private dependency diff, and set daily change limits or disable context sharing under Activity options. The Windows SDK exposes these controls and keeps existing freeze calls compatible.

- Open Activity to review work that needs you, follow monitors and see previous outcomes. Review a delegated plan before starting, inspect its evidence and continue on another device with a short-lived code.
- Where enabled, authorize one personal reminder after reviewing the checks, timing and expiry. Freeze new changes across devices from Activity.
- The Windows SDK adds `ActivityClient` for the owner feed, delegated work, revision-bound decisions and handoffs. Existing callers can keep their current APIs.

## v1.11.0 - 2026-12-15

- Set working hours for each day, including overnight shifts, under Insights → Goals & learning. Search for an account time zone or copy the device zone once. Quiet hours, goal planning and briefings share the saved zone.
- Set a target and working time estimates for a goal. See how the plan changes, check the facts behind a forecast and compare recent feedback with the previous period.
- On supported personal calls, opt into brief or detailed spoken updates. GAIA waits for a separate answer before reading a briefing. Fresh calls are excluded.
- Extend the Gaia.Sdk 4.4.0 Insights contracts with optional planning, weekly working hours and time zone, feedback and single-use spoken briefing support. Existing callers can omit the new fields.
- Retry a failed companion renderer once, wait for corrected voice captions, and let AI reactions finish across quiet gaps in speech.
- Set up optional Insights from the Windows inbox. Choose sources, topics, quiet hours and daily limits, preview delivery privately and pause checks without clearing history. Fresh conversations are excluded.
- Review evidence, follow goal and release updates, and see what changed or why GAIA stayed quiet. Discuss an item in an editable, unsent chat draft with the same project and assistant.
- Read the timing, cost and approval terms for a linked action before confirming. Expand the exact reminder, Watcher or workflow parameters for inspection.
- Protect deadlines, acknowledge alerts, inspect delivery history and choose reminder times in Inbox, Catch up and Briefing. Opt in to clarifying missing dates in chat or voice. Windows rechecks an alert before opening it and keeps Back navigation in its original scope.
- On compatible servers, verify Insights push notifications in the app and show one alert when live and push delivery overlap. Other notifications keep their configured delivery format.
- Correct the packaged executable path Windows uses to start GAIA for a background push or notification click.
- Choose whether Insights may investigate in the background, plan ahead or learn from feedback. Review suggestions and restore earlier choices. Control delivery, model usage and automatic reminders separately.
- Add the authenticated Insights client, contracts and notification support in Gaia.Sdk 4.4.0. Existing callers can continue using their current APIs.

## v1.10.0 - 2026-12-13

- Require uninterrupted Expressive mode from the moment a message is sent before using it for companion reactions.
- Keep companion controls clear of the composer, let users cycle through background updates, and retain pending approvals through connection problems. Paused runs stop requesting reactions and refresh when reopened.
- Add typed `DecideRunCompanionAsync` and `DecideVoiceCompanionAsync` methods to the .NET protocol client for optional AI reactions.
- Prepare the laptop shader during companion startup to reduce pauses on the first typing gesture.
- Align the chat companion with the reply and restore the normal run status above the answer after completion.
- Let the companion return its attention to the next speaker even if its last gesture is still playing during a pause.
- Keep call controls visible in the pop-out, avoid replaying old reactions when switching windows, and reset the message area for the next call.
- Clear the previous call’s transcript in the pop-out before the first caption of a new Live session.
- Keep active calls and eligible background work available when leaving a conversation opened from the Chats list.
- Return the companion to the main window when its pop-out is minimized and keep elapsed time when reopening a streaming chat.
- Fix Windows chat crashes during rapid run updates and when laying out multiple formatted replies.
- Stop polling finished voice sessions once recordings and background tasks settle. A rejected sign-in no longer triggers repeated history requests.
- Reduce Live call latency after a network stall by shortening only sustained digital silence at the PCM16 noise floor once playback resumes. If the audio queue stays full, show how to check the audio device and restart the call.
- Keep GAIA Live recovery on the active connection when voice capture and receive fail together. Audio queued on the old connection is never replayed.
- Fix Realtime voice transcripts that stopped after the first few letters. Later corrections now update the right turn without repeating the reply.
- Add an optional AI Companion in Live calls, active chats and a compact background window. Settings let you choose a reaction style, use a still image or switch the companion off for this account.

## v1.9.0 - 2026-12-12

- Attach audio, record a clip, and preview audio and MP4s before sending. Chat uses the model’s attachment limits and preserves drafts when switching models. Large uploads show progress and can resume on supported servers.
- Choose a time range for one clip, review a full video timeline or use automatic audio segmentation on compatible models. Chat settings offer Fast mode and a choice of GAIA or provider video processing where available.
- Dictation now stays active until stopped and releases the microphone when leaving the chat.
- The .NET SDK adds optional model limits, processing and review settings, and resumable clip uploads.

- Large workflows open at a readable zoom. Zoom around the pointer and search for steps without leaving the canvas.
- History opens the latest run, shows named steps and highlights decisions awaiting review. Switching workflows clears run input.
- Review template replacements before import. If loading the new draft fails, GAIA confirms the import and explains how to reopen it.
- Filter Watchers by status and see the next scheduled check in the list.

- Generated media cards show their prompts. Image and video creation present saved references visually, and media details show the prompt above collapsible file information. Media dialogs keep the scrollbar clear of their controls when the window is short.

- Media Library cards open a responsive Details viewer with labeled metadata and a copyable generation prompt. The library header keeps its progress row hidden until a video is generating.

- Create videos, upload named images, and work with saved media from the Windows library. The .NET SDK adds video model discovery, generation, source-image operations and layer documents.

- Open preferences, learned memories or saved memories directly from Memory settings. See the project and date on each memory, follow the supporting messages in chat, and preview an entry before removing it.
- Clear all memories now warns that it removes both saved and learned memories in Personal and every project, including hidden entries. You can reach it from either Learned or Saved.
- The Windows SDK now exposes the optional project ID on saved memories.

- Jump to a section in Settings, scan projects, references and tasks more easily, and follow clearer forms and dialogs in both light and dark themes.

## v1.8.0 - 2026-12-11

- Switching identity locations clears the previous location’s entries before loading. An open Changes view also refreshes after a correction, forget, or reset.

- Windows Identity entries now have separate Evidence and Revisions views. Inspect the cited message, related entries, individual tool calls, and what changed between versions in either Windows theme.

- Review GAIA’s or a named assistant’s adaptive identity on a dedicated Windows page. Open a reflection’s cited chat message or related entries, then return to the same project, filters and unsaved correction. Check the reflection worker’s status and preview which tendencies an action will affect.
- Gaia.Sdk 4.1 adds an owner-scoped identity client for profiles, reflections, journal revisions, learning preferences and impact previews.

## v1.7.0 - 2026-12-10

- Memory management now has native Preferences, Learned, and Saved sections. Learned memories appear in individual cards with a source action. Review the source and confirm before forgetting a learned memory.

- Memory settings explain that opt-in learning includes caller speech in regular chats.

## v1.6.0 - 2026-12-08

- Create and edit step groups directly on the workflow canvas. Find members by name or ID, or ungroup them while preserving their connections.

- Resolving a workflow conflict shows name and resource binding changes. Keeping the local draft preserves edits even if the saved workflow has become read-only. Connections stay visible between closely spaced cards, and background updates keep the selected execution in view.

- Gaia.Sdk targets 3.0.0 for Workflows. Implementations of `IIntegrationsClient` must support linked GitHub installations and repository discovery. Generated protocol callers can pass `cancellationToken` by name when listing installations. Their installation and account IDs now use `JsonElement` to preserve both numeric and string IDs.

- The protocol SDK keeps the typed model catalog and its provider-specific fields when the server offers the expanded catalog format.

- Entering `null` as the workflow run input sends that exact JSON value.

- Find canvas steps by name or ID. Workflow history keeps loaded child runs and updates in the background while you edit. Leaving a draft with unsaved changes asks for confirmation.

- Open the originating Watcher check from workflow history, including the exact check behind an individual matched item.

- Create and connect steps on the native workflow canvas, pan with the right mouse button and choose published child workflows by name and version. Manage versions, triggers, runs and history from the workflow page. Review decisions and execution notifications, filter the library by status and archive completed definitions while keeping their history and templates.

- File transcription can request timestamps on supported models and display returned word timings.

## v1.5.0 - 2026-12-06

- Gaia.Sdk targets 2.0.0. Callers constructing generated notification preferences must initialize the new required `Watchers` category. The SDK can now manage watchers and read their check history.

- Watcher details group the condition, status, and check history. The footer offers the next action and the management menu keeps deletion separate.

- Choose **Watch again** on a completed watcher to start a separate watcher with a fresh baseline and preserve the original history.
- Opening a watcher alert can launch the signed-in Windows app directly into its check history.

- Manage watchers, search function descriptions and edit completed watchers from the navigation pane.

## 1.3.0 - 2026-12-05

- Watch the [Friday rehearsal walkthrough](docs/windows-demo.md) from the README.

- The event filter for media attachments aligns with the device, event type, and severity fields.

- Scheduled task cards use the Windows theme’s card fill and native selection states.

## 1.2.0 - 2026-12-05

- Paste screenshots directly into the chat message box and remove individual image attachments before sending. Empty attachment rows collapse to keep the composer close to the conversation.

- The Chats header places Delete selected chat in More chat options and gives conversation titles more room.

- Windows chat accepts MP4 files on models advertising video input. Switching to another model preserves a pending clip and allows text follow-ups about previous turns.
- The SDK requests the expanded language-model catalog and accepts ordinary JSON from earlier servers.

## 1.1.0 - 2026-12-04

### Windows app

- Paint the area to edit on a saved image, choose a compatible image editor, and review the selection in chat.

### .NET SDK

- Discover mask-capable image editors, upload a painted mask, and attach the selection to a chat Run.
- Ordinary chat Run requests now omit the legacy subagent capability header. GAIA uses the saved conversation or assistant setting to determine whether the Run can delegate.

## 1.0.0 - 2026-12-02

### .NET SDK

- Gaia.Sdk 1.0.1 uses GAIA Framework for the package author and MIT copyright notice.

### Windows app

- Assistant replies render headings, lists, tables and syntax-highlighted code. Copy individual code blocks using the keyboard or pointer.
- Chat bubbles size to their content while scrolling long replies. Tool approval badges stay centered when a summary wraps.
