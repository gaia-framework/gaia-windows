# GAIA Windows

[![CI](https://github.com/gaia-framework/gaia-windows/actions/workflows/ci.yml/badge.svg?branch=main)](https://github.com/gaia-framework/gaia-windows/actions/workflows/ci.yml) [![SonarQube Cloud Quality Gate](https://sonarcloud.io/api/project_badges/measure?project=gaia-framework_gaia-windows&metric=alert_status)](https://sonarcloud.io/dashboard?id=gaia-framework_gaia-windows)

GAIA Desktop is the Windows App SDK client for the GAIA platform. It targets .NET 10 and uses WinUI 3 with CommunityToolkit.Mvvm.

<a href="docs/windows-demo.md">
  <img src="docs/media/windows-demo-cover.jpg" width="560" alt="GAIA for Windows preparing a Friday demo in the native chat app">
  <br>Watch the Windows walkthrough (1:29)
</a>

To use GAIA from a .NET 10 application, run `dotnet add package Gaia.Sdk` in your project directory. [View Gaia.Sdk on NuGet](https://www.nuget.org/packages/Gaia.Sdk).

To contribute, branch from `develop` and open your pull request against `develop`. The [contributing guide](CONTRIBUTING.md) covers the fork workflow, local checks and pull request review.

On first launch, choose **Connect to a server** and enter the HTTPS website you use to open GAIA chat. Review and confirm the server, then sign in. See [Connect to a GAIA server](docs/self-hosted-server.md) for setup and browser returns.

See [Live voice](docs/live-voice.md) for GPT-Live 1.2 and Gemini Live camera sharing, GAIA-owned recordings, transport selection and call recovery.

See [Windows UI layout](docs/windows-ui.md) for page, dialog and accessibility conventions.

## Interactive answers preview

The standard GAIA backend offers interactive answers by default. Administrators can disable them by setting `tools.capabilities.interactiveAnswers.enabled` to `false` in the YAML configuration for the API and all Runs workers.

Choose a personal chat model with function calling. In **Settings → Tools → Interactive answers**, select a mode for this Windows account and GAIA backend.

| Mode | What happens |
| --- | --- |
| Off (default) | New replies use normal chat. Existing interactive answers remain readable. |
| On request | Select **Interactive** in the composer for one reply. The selection clears when GAIA accepts the run. |
| Automatic | The model can choose an interactive reply. A tool call can add an extra model turn. |

Try “Plan a week of reading with a pages-per-day slider, an updating weekly total and a checklist.” The model can still respond in plain text. Interactive answers have their own setting, independent of the ordinary tool list. Assistant and voice sessions cannot inherit this selection.

Windows renders GAIA's provider-neutral `present_ui` results with native WinUI controls. It accepts completed, validated version 1 sections and version 2 component trees from live runs and history. The renderer handles local references and bounded arithmetic. Model-supplied scripts, protocol operations and links cannot execute. Per message it admits up to four completed calls, 64 nodes or sections, 160 items and 32 KiB combined. **Text view** shows the underlying display data. An unavailable or oversized answer leaves the rest of chat usable.

Signed-in users can resume sliders, checklists, checkboxes and selections across devices. **Reset choices** clears saved values. **Load latest** resolves a conflicting edit. Compatible choices can carry over to a revision of the preceding answer. Text inputs, dates, table filters and quiz progress stay local. Private choices and account panels are excluded from model context.

Open account panels to view tasks, workflows, connected devices, pending chat approvals or ready library media. Review approvals in the original chat. A follow-up suggestion can populate an empty composer after review. You decide when to send it. Each suggested reminder requires a future date, time and separate confirmation for a one-time message.

## Authority and persistence

The authenticated GAIA backend is authoritative for conversations, messages, assistants, prompts, models, generated media, speech, notifications, memories, integrations, and connected devices. The desktop client has no application database or provider-specific data-access layer.

Local storage is limited to client responsibilities:

- user preferences;
- DPAPI-protected refresh tokens and in-memory access tokens;
- caches and temporary attachments;
- image layer drafts saved on this device, separated by server, account, source image and layer model or chat document;
- files explicitly saved through a folder picker.

Generated media remains in the server-backed Media Library unless the user explicitly downloads it.

### Image layers

Open **Media Library → Edit → Edit layers** on a saved PNG, JPEG or WebP. You can also select **Edit layers** under a saved image in chat. The server determines which layer models are available. Nano Banana 3 images keep their original model selected by default.

Choose **Ideogram 4.6** to separate objects and text. Leave the description blank for automatic detection or describe the layers to separate. Clear **Make detected text editable** to keep lettering as artwork. **Ideogram 3** separates text only. Preparing layers sends the image to the chosen provider and may incur a charge.

To prepare layers from chat, enable **Image layers** in **Media tools** and ask GAIA to separate a saved image. Select **Open layers** on the completed tool result to retrieve that document without running extraction again.

Drag a layer or focus the artwork and use the arrow keys to move it. Hold **Shift** for larger steps. Use **Ctrl+Z** to undo and **Ctrl+S** to save your draft on this device. Choose **Export** to save editable layers as SVG or a flat image as PNG. The original stays unchanged.

### Music

When the server offers music models, open **Media Library → Create music**. Choose a new track, upload or select an instrumental MP3 or WAV, or edit a compatible saved track. Describe the sound, lyrics and timing in the prompt. Edits create a new track. You can continue in the background and open the saved track from Notifications.

In chat, enable **Music generation** in **Media tools** and ask GAIA to create a song. Audio attachments require a chat model with audio input. Select **Listen to track** on the tool result to hear it.

## Projects

- [Gaia.Sdk](src/Gaia.Sdk/README.md) — authenticated GAIA clients, API contracts and generated HTTP requests. See the [SDK HTTP method reference](docs/sdk-http-methods.md).
- [SDK versions and NuGet releases](src/Gaia.Sdk/README.md#sdk-versions-and-releases)
- `Gaia.Sdk.Tests` — portable SDK tests that run independently of WinUI.
- `GaiaDesktop.Shared` — shared DTOs, models, service contracts, and view models.
- `GaiaDesktop.Services` — provider-neutral application services.
- `GaiaDesktop.Services.WinUI` — Windows-specific services such as notifications, files, audio capture, and protected token storage.
- `GaiaDesktop.WinUI` — WinUI presentation, navigation, composition, and packaged-app integration.
- `GaiaDesktop.Tests` — focused contract and behavior tests.
- [GaiaDesktop.WinUI.Controls](docs/markdown.md) — reusable native Markdown rendering and chat layout.

## Coding tasks in personal chats

Open a saved personal chat and choose **Delegate a coding task** above the
composer. Enter instructions, select an approved repository and check the model
before choosing **Start task**. The request includes the chat ID and the
reviewed instructions. It excludes the rest of the transcript and attachments.

In a new chat, open **Code tools** before your first message. In a saved
chat, open **Code settings**. You can separately enable **Suggest coding
tasks** and **Manage coding tasks from chat** when the server offers them.
These switches apply while this chat is open. Suggestions wait for your review.
Task management lets Assistant list approved repositories, read results and
start, continue or stop work when asked. The settings show whether the server
asks for confirmation or allows automatic actions. A change to this policy
turns task controls off.
Fresh personal chats support the same controls with memory off. Project,
worker and custom-assistant chats are excluded.

The card shows the selected permission mode, repository and host. It refreshes
while the chat is open and restores linked tasks when you return. Expand it to
switch between tasks in the same chat. Use **View task** or **Review** to
inspect the changes and checks in Code. Select **Follow up** to jump to the
reply box. After you send a follow-up, the page shows progress and **Stop task**.
The back arrow returns to the conversation. Use **Open in GAIA Code** to
respond to a pending question or approval in the separate Code client.

Install [GAIA Code for Windows](https://github.com/gaia-framework/gaia-code-windows)
separately. Choose **Code → Pair GAIA Code** in Assistant and enter the displayed
server address and one-time code in the app. You can review changes without
granting browser access. To share a local Chrome tab, follow the
[Chrome extension and desktop bridge guide](https://github.com/gaia-framework/gaia-code-windows/blob/main/docs/shared-browser.md#share-a-tab-that-is-already-open).
Check the signed-in account and site before giving the agent control. Use
**Stop** in the Browser panel to end the share and leave the tab open.

Use **Code → Paired devices** to review pending requests, active temporary
connections and trusted devices, including offline clients. Check the account,
server, PC name and matching code before approving. Servers may offer
**Keep signed in until removed** on native devices. Leave it unchecked to use
the server's inactivity limit. Use **Verify again** when a sensitive action
requires a recent sign-in, then review the action in Code. **Remove** ends one
device's interactive access. Signing out also ends Code access approved through
that sign-in. To stop an accepted task, use its separate Stop action.

If a repository is missing, choose **Manage GitHub** to check the connection
in Assistant’s Integrations. Return to Code and use **Add from GitHub** if
your server offers managed repositories. Otherwise ask the administrator to
approve a repository. The Code client never asks for a separate GitHub token.

### Recover a Code task

Open Code and use **Needs attention** to find unanswered questions,
approvals, blockers and failures. The filter counts use the current search
across loaded tasks. **Archived** keeps inactive tasks available to restore.
A newer version or an active task returns to the main list.

A failure card distinguishes an incomplete check from a failed verdict.
**View changes** opens the saved diff. **Retry check** runs only the
configured check for an eligible revision. A check may have side effects.
For an ordinary failed verdict, inspect the output and use **Rerun checks**.
Reconnect the Local Agent before retrying. If the outcome is unknown, check
the host and refresh before taking another action.

**Continue** focuses your draft in the same session. Sending it starts a new
turn. **Acknowledge failure** removes this specific alert and leaves the
history and diff intact. Use **Undo acknowledgment** in the card or task
options to restore the alert. A later failure can raise a new alert even
when the files are unchanged.

## Authentication

The app uses GAIA's system-browser Authorization Code flow with PKCE and a dynamic `127.0.0.1` callback. GAIA's hosted portal owns email, passkey, Microsoft, Apple, MFA, recovery, and account-selection policy; WinUI never handles provider tokens or passwords.

Access tokens remain in memory. Refresh tokens are protected for the current Windows user with DPAPI. OAuth endpoint metadata comes from the backend, refresh is single-flight, and the authenticated session WebSocket sends its bearer token in the `Authorization` header rather than a query string.

Primary sign-in and Account Access linking are deliberately separate. **Sign in to GAIA** opens hosted `/login`
and creates the app's GAIA session. The dedicated Account Access page links another identity to that existing
account without creating or switching sessions:

- Microsoft uses MSAL plus a one-time GAIA link token.
- Google opens the scoped `/account-access/google/link` bridge because Google has no supported WinUI SDK.
- Apple, Discord, Slack, and Telegram open their provider authorization page directly.
- Browser flows return to a dynamic `127.0.0.1` listener whose exact callback and random `client_state` are stored
  in the server-side link transaction.
- An in-progress browser link can be canceled in Account Access without clearing the existing GAIA session.
- Email/password linking is a separate GAIA credential flow and remains unusable until mailbox confirmation.
- Passkeys are listed, enrollable, and removable. Enrollment and stale-session step-up open a short-lived scoped
  Account Access action on GAIA's hosted WebAuthn RP origin; the browser receives no desktop bearer token and
  returns bounded status only to the exact loopback callback.

The loopback listener accepts no provider credential. It receives only bounded success/error status after GAIA
has verified the provider and consumed the one-time link token.

## Connected Devices and Local Agent

Settings exposes the account's connected devices and the optional GAIA Local Agent actuator. The helper executable is built in the `gaia-framework` monorepo, is not committed here, and is packaged at `Agents/gaia-local-agent.exe` when supplied through `LocalAgentExePath`.

Desktop passes tokens to the child process through its environment.

For a local handoff:

```powershell
.\scripts\sync-local-agent.ps1 -Source 'C:\path\to\gaia-local-agent.exe'
```

A fresh clone builds the app and SDK with the Local Agent disabled. To try it locally, build the executable in Framework or download and extract the `gaia-local-agent-win-x64` artifact from a successful Framework **Local Agent Artifact** workflow run, then run the sync command above and rebuild WinUI.

Pull request CI builds the app without the optional helper. For a push or manual CI run in the upstream repository, maintainers can bundle the helper by setting `eng/local-agent.version` to a Framework release tag and configuring `GAIA_FRAMEWORK_RELEASE_TOKEN` with read access to that release. With both configured, CI requires the matching `gaia-local-agent-<tag>-win-x64.zip` and its executable.

## Build and test

On Windows, install the .NET 10 SDK and Visual Studio with the WinUI application development workload and Windows SDK. Open `src/GaiaDesktop.sln`, select `GaiaDesktop.WinUI` as the startup project, choose x64 and start debugging. For a command-line build, run these commands from the repository root.

The solution pins the .NET 10 recommended analyzer set. Nullable analysis is enabled and every warning is a build error.

```powershell
dotnet restore .\src\GaiaDesktop.sln
dotnet build .\src\GaiaDesktop.sln -c Release -p:Platform=x64 -warnaserror
dotnet test .\src\GaiaDesktop.Tests\GaiaDesktop.Tests.csproj -c Release -warnaserror
dotnet test .\src\Gaia.Sdk.Tests\Gaia.Sdk.Tests.csproj -c Release -warnaserror
```

To match the additional checks on a contributor PR, build the x86 app and run the standalone SDK consumer test.

```powershell
dotnet build .\src\GaiaDesktop.WinUI\GaiaDesktop.WinUI.csproj -c Debug -p:Platform=x86 -p:AppxPackageSigningEnabled=false -warnaserror
.\eng\test-sdk-package.ps1
```

The target framework selects stable C# 14. The repository intentionally does not use floating `LangVersion=latest` or preview language features.

## Feature guides

- [Desk for contacts, email and files](docs/desk.md)
- [Connected-device video](docs/realtime-media.md) and [Computers viewer builds](scripts/computers-viewer/README.md)
- [LiveKit voice bridge](tools/voice-audio/README.md)
- [Scheduled tasks](docs/scheduled-tasks.md) and [subagents](docs/subagents.md)
- [Conversation and run inspection, costs and optional experience measurements](docs/run-inspection.md)
- [Building native Markdown controls](docs/markdown.md)

The `tools/realtime-viewer` and `tools/voice-audio` directories contain the source for the packaged WebView2 bundles. Use Node 24 and the Yarn version pinned in each project. Run `corepack yarn install --immutable`, `corepack yarn test` and `corepack yarn build` in the project you change.

## Releases

The [Desktop versioning guide](docs/versioning.md) covers GitFlow, overall GitHub Releases, Windows app versions, SDK release candidates and NuGet publishing.

See [CHANGELOG.md](CHANGELOG.md) for changes affecting desktop users and SDK consumers.

## License and third-party notices

GAIA Windows is distributed under the [MIT license](LICENSE.md). The bundled JavaScript components carry their own [third-party notices](THIRD-PARTY-NOTICES.txt).

GAIA’s Markdown renderer uses Markdig to parse Markdown and TextMateSharp with TextMateSharp.Grammars to highlight code. The Windows app includes the copyright and license notices for these libraries and their bundled grammars and themes in its `ThirdPartyNotices` folder. [Read the notices](src/GaiaDesktop.WinUI.Controls/ThirdPartyNotices/).

## Development notes

- Preserve backend JSON names and optional-field behavior when changing DTOs.
- Keep XAML binding and command names stable when modernizing view models.
- Use invariant culture for protocol, identifier, query-string, and persisted values; use the current user culture for visible UI formatting.
- Document user-visible changes under `Unreleased` in [CHANGELOG.md](CHANGELOG.md). Include test results in the pull request.
