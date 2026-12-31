# Windows UI layout

The desktop app uses WinUI controls, theme resources and the existing view models.
Keep layout decisions in XAML or presentation code; backend and provider contracts
belong in the shared services and SDK.

## Code

If the server allows chat without a checkout, choose **Start chat** to discuss a question first. Use **Choose repository** when you are ready to work on files. In an existing chat, review the repository, host and optional task branch, then choose **Attach and send**. That selection stays with the session. Suggestions do not grant access or choose a repository.

Choose **Open in GAIA Code** on a task to continue in the Windows app. Windows passes only the session ID. The app checks membership with its own pairing. If the app is unavailable and the server has configured a trusted HTTPS Code web origin, confirm the host to open that session in the browser. Otherwise, install the client and use **Pair GAIA Code**.

When the server grants access, open **Code** to find a task started on the web or in GAIA Code. Search by task, project, repository, host or branch. Pinned tasks appear first. In narrow windows, select **Tasks** to switch between the list and the task. Choose a task to review its latest patch and checks. A new edit clears previous check evidence. Run the checks again before approving a commit. Publishing requires its own confirmation.

When starting a task on Managed Docker or Local Agent, choose an approved repository
and host. If **Task branch** is available, leave it blank for `gaia/<task-id>` or
enter a new branch such as `feature/calendar`. The last part of the repository
selector shows the base branch. Follow-ups stay on the same task branch.

On a complete review with passing checks, confirm **Commit** to save the changes
in that workspace. On a GitHub target, the server can separately allow **Push**,
**Draft PR**, **Mark ready** and **Merge PR**. Check the destination and commit
before each step. Marking a draft ready allows reviews. Merging updates the
base branch and requires typing the task branch exactly. The app rechecks the
local worktree when the server offers that check. If the checkout changed,
rerun checks and review the new revision first.

**Routines** shows the approved prompt, repository and model. Open a recent run to inspect it without starting a new one. Assistant can schedule up to 30 runs spaced 60 to 10,080 minutes apart. Canceling a schedule stops future runs only.

### Transfer an existing device

Finish local work and stop the bundled helper. Open **Settings → Local Agent → Move device to standalone Local Agent**. Connect the standalone tray to the displayed server and device using a key for that exact device. Grant temporary status access to the displayed Assistant process, then enter the tray process ID and choose **Verify and switch**. Never give the tray your Assistant access token.

Assistant verifies the server registration and live tray connection. When Assistant startup is enabled, the switch checks the Windows registration, turns it off and verifies the new connection again before saving the preference. A failed switch attempts to restore previously active startup. If Windows denies the change, check Startup apps before retrying. Sign-in startup for the tray remains a separate choice. Original device identifiers and permissions stay in Assistant.

## Activity and goal review

Use **Activity → Briefing** to plan in the selected destination. **Planning options** controls
suggested steps, revision suggestions and the per-plan limit. A suggested revision opens
an editable draft. The existing proposal and start confirmations remain separate.
**New objective** can link an available Insights goal in the same destination.

Under **Saved routines**, use values for one preview or choose **Edit routine** to change
the name, availability and saved defaults. Each input accepts one line of up to 160
characters. Include seconds and the UTC offset for a date, as in `2027-03-21T10:00:00Z`
or `2027-03-21T06:00:00-04:00`. **Recent assignments** opens up to five recent
uses, with the version used and current status for each. Open an assignment to review its
evidence. In **Versions**, expand **Saved defaults** to check values before restoring an
earlier configuration as a new version. Older servers may omit this information.
Changing a routine can clear a related draft. It leaves existing assignments alone. If a second device edits a plan first, refresh and review the latest version.

In **Insights → Goals**, choose the relationship to the goal before confirming evidence.
Changed evidence prompts a new review. Older servers still support their existing link
actions. The relationship picker requires a returned item revision.

## Pages and navigation

Use `PageTitleStyle` and `PageDescriptionStyle` from `Styles/Layout.xaml` for page
headings. Use a `CommandBar` with dynamic overflow for page commands, or a
`WrapPanel` for small groups of labeled actions. Avoid fixed minimum widths that
force the entire page beyond a narrow window.

The shell switches between minimal, compact and expanded navigation. Minimal
navigation reserves space above the page for the menu button. Route changes keep
the selected navigation item in sync, including Settings subpages. Footer actions
use `ItemInvoked` so keyboard activation follows the same path as pointer input.

Voice Chat chooses its layout from the available page width, after accounting for
navigation. Its visual states belong to the page's root Grid. When stacking cards,
assign each card a separate row and span the available columns.

## Activity

Activity groups existing work and delegated assignments into Now, Monitoring and History. On wide windows, keep the selected item beside the feed. On compact windows, close the detail view to return to the same list. Source links open the existing task, watcher, conversation, goal or workflow page. Show incomplete source coverage explicitly.

On supported servers, **Briefing** shows up to three important changes since your last review. Choose Personal, a project or an assistant. Use **Open briefing** on an assignment to see its exact destination. **Mark reviewed** covers all updates through the displayed time across devices, including those beyond the top three. Pending decisions stay visible. If a source is unavailable, refresh before marking reviewed.

If an incomplete briefing lists Insights, check **Connected sources** in Insights settings. Learned memory needs Memory learning to be on. If you want to keep learning paused, you can deselect Learned memory as a source and refresh.

**Plan next steps** creates an editable draft. Describe the outcome or supply up to 16 steps. **Replan** shows earlier evidence and any steps that need replacing. The original assignment keeps its status. Choose **Create proposal** to review the exact permissions, expiry and dependencies. Starting still takes a separate decision.

Unsent edits stay in memory when you switch destinations on the Activity page. Returning to the same draft restores them. Leaving Activity, switching accounts, or replacing the draft clears those edits. If another device changes the draft or advances a milestone, review the latest version before confirming again.

**New objective** follows up to 50 milestones across multiple assignments. Confirm each milestone after checking the result. Changing an objective can remove its draft. Pause or stop any running assignments separately.

In **Alerts & learning** or **Insights → Settings → Delivery and escalation**, choose inbox only, important alerts, or important alerts plus completions for the current destination. Device alerts require Insights push notifications. For project alerts, also select the project as a source and allow it under **Important alerts → Project alerts**. Assistant assignments stay in the inbox. Voice offers for assignments require both **Voice offers** and **Spoken briefings** during an eligible personal call.

Learning from future outcomes is optional. Turning it off clears learned outcomes and suggestions. You can save one routine per successful assignment without feedback or audit warnings. Saved routines remain available when learning is off. Using one creates a new draft without reusing any approval.

Windows registers for raw assignment pushes on compatible servers. The app verifies the current owner, notification, assignment and delivery preferences before showing a generic alert in the background. The notification inbox alone never triggers an assignment alert. If Windows displays a server-rendered toast, opening it checks the owner and the matching inbox entry before navigating to Activity.

For custom chat or voice tool selections, search **Settings → Tools** for `get_briefing`, `plan_next_steps` and `use_routine`. Enable the functions you want on a compatible server. They read or preview work in the current destination. Fresh conversations exclude these functions.

Delegate previews the saved plan, scope, permissions and expiration before Start. Choose **Ask before changes** to review each proposed change separately. If the server allows **Schedule one personal reminder**, the owner can review and authorize one specific reminder in advance. GAIA can schedule it when all checks pass before expiry.

On deployments with this capability, **More → Freeze changes** blocks new approvals for the account. Monitoring continues and previously dispatched work is not undone. Freezing the account or pausing a plan revokes pending reminder and release permissions. To resume approvals, review the warning in the same menu.

Use **More → Limits and sharing** to lower the daily allowance or turn off selected context and handoffs. Usage resets at midnight UTC. A zero allowance holds new changes. Clear **Set a personal limit** to restore the server limit.

In a personal draft, **Choose appointment** loads the next seven days on demand. Select an occurrence and choose **Add calendar check**. Only its reference and time enter the draft. Place the check before the action that depends on it. **Supported references** includes examples of independent checks, release dependencies and private patch preparation.

For supported repositories and servers, **Authorize this release plan** lets GAIA perform only the listed changes once when their checks pass. Review every exact commit, tag, branch and workflow before approving. Publishing can expose the release immediately, and running a workflow can trigger external changes. For a new change after a pause, review the individual action again. An unavailable or unknown release action blocks authorization.

Use **Add release step** to link actions in the same repository. For example, after merging in step 1, enter `@1` for the commit when creating a tag. Create a release draft for that same tag and merge in step 3. Publication can then use `@3` as the draft and `@1` as the commit. Start another repository with its own merge and use that step number. A provenance check uses the exact package version, npm distribution tag and commit. Confirm all values in the final preview.

**Change limit for this plan** applies throughout the assignment, including after a pause. Leave it at **Planned changes only** for the server default. A smaller limit permits read-only checks and pauses the plan before excess changes. Daily account limits also apply. Review waiting notifications, retries, blocked duplicates and uncertain outcomes under **More → Limits and sharing**. Investigate uncertain outcomes before retrying.

A dependency patch pins requested direct dependencies to exact versions. Preparation can query the public npm registry for package names and versions. The server advertises support for workspace resolution in **Supported references**.

Use **Review private patch** to inspect a verified diff, select text or save a patch file. When the server supports applying patches, **Use in new plan** creates a draft with the source assignment, step and an editable branch name. The destination stays locked and the default permission requires review of each change. If enabled, expand **Add a draft pull request**, type a different target branch and add that step before review. Saving a file does not publish the patch. If the server offers **Check daily**, the follow-up reads the destination until expiry. **Stop follow-up checks** preserves the original result. Feedback records an assessment without dispatching another action.

Scheduling, delivery and acknowledgment are separate. **Acknowledge reminder** appears when the server has verified delivery. Review the step detail and Activity log for the recorded receipt.

**Use this plan** copies steps into a new draft. It never copies approval. An explicitly selected GitHub pull request is previewed without query parameters or fragments. **Continue on another device** shows a short-lived, single-use code for the same owner. Use **More → Continue with a code** on the receiving device before dismissing the sender's dialog. Fresh chats do not offer delegation.

## Watchers

Open **Watchers** in the navigation pane to create, search, pause and resume standing observations. Select an item to read its latest decisions, delivery status and observation gaps. The editor supports tool and device-event sources. Select **Device rules** to manage a delegated native rule in Connected Devices. A watcher notification opens the corresponding history.

## Card grids and page actions

Let `StaggeredPanel` own column widths and row/column spacing. Its item containers
and card templates should stretch without fixed widths or duplicate outer margins;
otherwise the arranged column can clip a card's rounded edge. Reserve room for the
scrollbar and check both a single-column window and a full-width grid.

Place standalone page command bars at the left edge of the content. Preserve native
overflow for narrow windows. Avoid stacking a toolbar bottom margin with the page's
row spacing. A toolbar beside a heading may remain right-aligned in the wide layout.

## Dialogs

In chat or the image library, choose **Use for edit** on a saved image, then **Select area** in the composer. The server must advertise a mask-capable editor and the conversation must support the image-editing tool. Brush over the parts you want to change. Erase and Undo refine the selection, and zoom or pan to reach small details. Keyboard users can focus the image, move the brush with the arrow keys, and press Space to paint.

Choose **Use selection**, select an editor, describe your change and send. Review the normal tool approval before generation. Clear the selection to request a whole-image edit. The thumbnail shows the selected area, and downloading the original returns the unchanged image.

Use `DefaultContentDialogStyle` and native primary/close buttons. Destructive
confirmation dialogs should default to Cancel. Give long forms a scrolling region
and keep their closing actions reachable outside it.

`DialogViewportBehavior.ContentWidth` and `ContentHeight` specify preferred content
bounds. The behavior constrains these bounds to `XamlRoot.Size`, updates them when
the window is resized, and releases its root subscription when the dialog closes
or unloads. Apply it to the dialog; its root content should stretch horizontally.
The content must still wrap or stack internally rather than imposing a wider fixed
width. The helper reserves space for dialog chrome, but long titles and increased
text scaling still need a visual check.

## Connected Devices

The Devices tab keeps identity, capabilities and a four-field status summary
visible. Expand **Available actions and events** for availability and delivery
policies, or **Device details** for identifiers, components, recent events,
health, runtime identity and access settings. Offline devices must not present
their last reported components or actions as currently available.

Search and sort affect the device list, not fleet totals. Event and command
history filters run on the server; **Load more** keeps the applied query and time
range. Time bounds are optional and use local date/time controls, converted to
UTC for the API. The end must be later than the start. History links open the
selected device or its related history, with a Back action to restore the prior
filters.

Live camera cards also show unavailable publishers and explain why Start is
disabled. Refreshing status never repeats a camera operation.

## Review checklist

- Inspect the page at expanded, compact and minimal navigation widths, and at a
  short window height. Resize open dialogs in both directions.
- Check light, dark and high-contrast themes and increased Windows text scaling.
  Use `ThemeResource` brushes instead of fixed foreground/background pairs.
- Use Tab, Shift+Tab, Enter and Escape. Give icon-only controls an automation name
  and tooltip, and update names when an action changes, such as Send to Stop.
- Check loading, empty, populated and error states. Long names, instructions and
  backend messages must wrap or trim intentionally.
- Run the Release solution build, tests and Debug WinUI builds used by CI. Record
  any manual checks that remain outstanding in the PR.
