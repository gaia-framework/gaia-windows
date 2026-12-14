# Changelog

## Unreleased

- Set up Insights from the inbox, review selected sources and topics before saving and jump directly to delivery or learning settings. Windows checks for paused access and newer alerts before opening a notification.
- Follow situations alongside goals, review evidence and proposed connections, restore excluded insights and set a daily investigation limit in Windows and the .NET SDK.
- Choose whether Insights may estimate when to start and learn from how you handle updates. Review timing suggestions, restore normal delivery or open delivery settings without changing permissions.
- Scan unread and critical Insights at a glance, review delivery events alongside your inbox, and switch settings sections on wide or compact windows.
- On compatible servers, set Insights priorities, planning estimates, critical alerts, follow-ups and optional automatic reminders. Windows and the .NET SDK can show delivery history, acknowledge an alert, protect an individual deadline and review learning suggestions.
- On supported servers, Windows and the .NET SDK let you track goals and releases, open grouped updates, review remembered feedback and behavior summaries, and choose whether GAIA can investigate in the background.
- Windows checks Insights notifications against the signed-in account before opening them, including clicks forwarded to a running app. Background pushes can alert from the tray without opening a window.
- Preview Insights privately, pause alerts for a set time, and manage availability, feedback learning and daily limits. Windows and the .NET SDK support choosing a reminder time before confirmation on compatible servers.

- Review optional Insights in Windows, inspect supporting evidence, manage source permissions and quiet hours, and review actions before confirming. The .NET SDK adds an authenticated Insights client and opt-in notification support.
- Windows respects server pauses for Insights alerts and voice offers. You can still revoke saved permissions while delivery is paused.
- Windows and the .NET SDK can show updates since your last review and explain why GAIA stayed quiet. Try delivery settings without changing permissions or sending alerts.
- See where Insights arrive and manage sources, delivery and model permissions separately. Windows explains how to pause checks and asks for confirmation before turning off Insights and removing its history.
- Discuss an insight with GAIA using a separate editable draft in the same project and assistant. Review the quoted summary and decide whether to send it in a new regular chat.
- Set a daily limit for Insights model requests on supported servers. Set it to zero to stop model requests and semantic lookups while leaving regular chat available.
- Opt in to date questions in the current chat or call when a commitment includes a time but no day. This requires Learned memory and Commitments and excludes Fresh conversations.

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
