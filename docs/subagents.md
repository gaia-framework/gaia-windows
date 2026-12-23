# Subagents in GAIA Windows

## Agent teams

Use **Agent delegation** in chat or assistant settings to choose **Off**, **Subagents** or, on
compatible servers, **Agent Teams**. Existing enabled settings keep standard Subagents behavior.
The lead can answer directly or make a plan. Tasks and review can use additional model requests.

Pick a team or let the lead choose roles for each task. **New team** and **Edit team** let you name
roles and choose saved Assistants by name and model. Leave a role key blank to generate it from the
role name. **Create team** and **Save changes** update the account immediately. Reusable teams store
roles and Assistant selections. Each new conversation starts with fresh workers.

Open **Agent Teams** in the sidebar to see your saved teams. Select a row to edit a team or
choose **New team**. The list shows each saved revision and any project or fallback settings.
Choose an optional project and set the strategy. **Lead managed** leaves assignment and review to
the lead. **Hybrid** starts ready tasks and waits for review. **Automatic** can also accept an exact
text result you specify when no findings or artifacts are required. **Human supervised** leaves
assignment and review to you. Strict roles restrict new assignments to saved roles.

Add an objective and tasks to reuse a plan. Select prerequisites on each task. To remove a
prerequisite task, clear it from its dependents first. Under **Evidence and
limits**, configure required finding and artifact keys and reserve resources. Set attempt and model
request limits before the first assignment. Choose an exact result or specify up to 12 structured
fields, marking each required or optional. Structured validation checks the fields and types.
You still assess the content. Independent review needs a separate role and worker from the
prerequisites. For a workflow agent step, choose
the saved template revision to pin or choose **Single agent** to remove it. A changed or deleted
template leaves the pinned revision unavailable. Choose a replacement before running the workflow.

When importing a workflow template with team steps, choose the destination project first. Pick a
saved team for each agent step to pin its displayed revision. Changing the destination clears the
team choices and keeps other replacement values.

### Project knowledge, resources and fallback models

Deployments with coordination version 2 add three optional controls.

- In **Agent Teams**, choose a project and select **Reuse findings in this project** to share accepted
  findings and linked artifact text from successful runs with later runs of that saved team in that
  project. Changing the project clears the checkbox. Review the source run and task under **Workspace**
  before using earlier results. Earlier findings cannot satisfy the current attempt’s evidence checks.
- Under **Evidence and limits**, enter up to eight read-only resource keys and eight exclusive keys.
  Readers can share a key. Writers require exclusive access. Use each key in just one list per task.
  The server coordinates and renews reservations across runtimes. If a reservation is lost, check the
  worker’s progress before reassigning work.
- Expand **Fallback models** on a saved role to select up to three tool-enabled models in order.
  Hybrid and Automatic strategies may try a backup after a transient provider failure before the worker
  takes action. Only choose providers permitted to receive the task data. The board shows the model and
  fallback reason for each attempt when available.

### Reviewing a run

Open **Subagents** on a message or Live task to inspect that parent. The conversation launcher lets you switch parents.

- **Plan** shows acceptance criteria, blockers and results. Use **Requires** or **Required by** to
  navigate dependencies. On smaller screens choose a task from the dropdown. **Add task** defaults to
  a fresh worker. **Follow up** uses the selected role and its worker history. Select prerequisites
  in the editor. Accept, request a revision, block or abandon with a reason. Acceptance can publish
  up to four findings. Use **Attach from Media Library** to select up to four ready files for each
  finding. When assigning a ready task, choose up to eight findings to share with the worker.
- **Dependencies** groups tasks by stage. Choose **Group by task status** to spot blocked work.
  Select a task to see its requirements and any resource conflicts on the plan.
- **Workspace** separates prior project knowledge from this run’s findings and artifacts.
  Select a finding to review the task it came from. Only the current attempt’s
  artifacts can be attached to its findings. A result marked as a preview has more detail in the
  original attempt. Expand a deliverable to compare the previous version or check file details.
- **Agents** shows roles, models and worker conversations. Use the existing worker controls for tool
  approvals, stopping and closing. Task acceptance never authorizes a tool. **Back to team** returns
  to the same task after you check an assignment.
- **Messages** groups peer replies by thread. Use **View peer messages** on a task to see only its
  exchanges. **View sender** and **View recipient** open the original assignments when available.
  A broadcast has a separate receipt per recipient. Retrieval means a worker fetched a
  message. Acknowledgment means the worker confirmed receipt. Neither grants a permission or confirms
  that a worker carried out a request. Peer messaging requires server support and task opt-in.
- **Reviews** groups pending reviews, blocked tasks and tool approvals.
- **Activity** shows plan history. Open an attempt when the event identifies its exact run.

Use **Inspect run** or **Inspect attempt** in chat to see tool activity, usage and timing when run
inspection is available.

The active board refreshes while open. If another reviewer changes a task, check its latest result before deciding.
If a plan change loses its response, return to the original parent and choose **Retry** while the dialog is open.
The request keeps its original task, evidence, revision and request key even if you selected another task.
When you reopen the dialog, check the latest board before submitting a new change.
Older servers continue to support ordinary delegation independently of team discovery.

## Standard delegation

Ordinary chat Runs can delegate only when the server permits subagents. Choose **Subagents** under **Agent delegation** when creating or editing an assistant or a normal chat. A new assistant chat starts with the assistant’s current setting. A saved chat setting takes precedence, including an explicit opt-out. If the chat has no saved setting, GAIA uses the assistant’s current setting. If neither has a setting, delegation is off.

Open the **Subagents** launcher on the Run/message to inspect its workers. The inspector retains the existing worker objects, transcripts, approvals and drafts, with parent tasks identified by their original request, status and delegation time. Worker lifetime and actions remain owned by the parent Run. In short windows, the inspector reserves room for scrolling activity by collapsing the latest-update preview; worker selection, status, review controls and Done remain available.

The conversation header opens an overview with one card per stable subagent ID.
Each card shows the latest canonical name, task and status, with retained
availability separately. Opening a card keeps that worker's selection and unsent
draft across refreshes. Response and Live task launchers remain scoped to their
original parent task. Counts describe the workers and assignments shown in the
loaded history, rather than claiming a lifetime total.

**Assignments** shows each child Run's own requesting parent, status, instruction
and result. Missing message identities produce an unavailable-history notice;
an older assignment never borrows the worker's latest instruction or result.
An exact saved media-only instruction or result points to its media in Worker
activity instead of claiming the content is missing.
**Worker activity** retains the full worker conversation, including intermediate
messages and tools across assignments. Its label distinguishes this transcript
from the individual assignment cards. Historical task scopes keep current
actions read-only; the conversation overview retains canonical current approval,
Stop and idle Close controls. Sending new instructions still requires an active
authorized parent task.

The assistant answer displays a compact **Subagents · N active** launcher in the same gutter immediately above Copy/Read Aloud; a parent without a visible reply keeps a standalone fallback. Open it to choose an agent by its assignment, status, elapsed time and latest visible update. The activity dialog separates a compact task title from status, provider/model, elapsed time and latest update or result. Context disclosures retain the full canonical detail assignment, retaining it when an overview/Close response omits it; older servers fall back to the earliest canonical user message and then the bounded overview and frozen instructions; original user instruction bubbles can expand in place. The dialog retains the child transcript, tool details, generated artifacts, run history and current approval. Closed workers keep readable history and unsent text while action controls are hidden. **Send** starts another ordinary Run in that agent's conversation queued behind its current turn while the parent task is still active. **Stop current work** cancels its current Run; **Close subagent** closes the worker resource.

All activity is recovered from the authenticated backend. Reopening a conversation reloads worker resources, and a visible conversation refreshes server activity every three seconds while work or approval is pending, backing off to 15 seconds when idle. The selected active agent attaches to the existing Run event stream from its recovered cursor. A **Reconnect** action appears if recovery fails. Terminal parent discovery is cached within the authenticated owner and endpoint; active parents are queried again. The desktop client does not store worker lifecycle state in a local database.

Approvals use the actual child Run, conversation and approval request IDs. The current checkpoint is checked again before a decision is submitted. Old inline approval controls are replaced by the dedicated child approval card. Follow-up operation keys and drafts survive a lost response and inspector recreation in memory, scoped to the signed-in owner, endpoint and worker. Retrying the same text reuses the operation identity. A definitive non-admission error allows a corrected instruction; uncertain responses require retry/recovery of the existing instruction. Acknowledged Close state is retained before refreshing. No private instruction text is persisted.

Modern GPT Live calls advertise `clientCapabilities.subagents: true` only when the call owner has child review services. Accepted tasks keep their own conversation and parent Run IDs while you navigate. Activity continues polling child status while its dialog is closed and highlights child approvals or recovery errors. Choose a task, then **Subagents** to inspect its workers. Activity closes before the child dialog opens; **Done** returns to the same task without ending the call. Child approval, follow-up, Stop and Close use the same canonical worker view models as ordinary chat. The standalone transcript uses a virtualizing list.

The server pins the capability at session creation. A newer client can recover a legacy call, which keeps delegation disabled until a new call; a call already using subagents requires a capable client on recovery. SDK hosts without child review omit the optional capability. End Call stops audio while preserving accepted tasks and pending approvals. Children do not produce independent speech.

The SDK exposes `ISubagentsClient` through `AddGaiaSdk`, with spawn/list/get/follow-up/run-history/close operations. Spawn and follow-up require a caller-supplied idempotency key; retain that key for retries of the same user operation. Child results, events and approvals use the existing Run and conversation clients.

Parent discovery applies hasSubagents=true before the bounded Run listing, which returns at most 200 parent Runs with children without a continuation cursor. Ordinary turns do not consume that bound or trigger worker lookups. Worker and child Run lists follow their server continuation cursors. Earlier parent turns outside that listing are not certified as fully discoverable by this client.

History recovery enables Stop once the parent Run is registered for cancellation.

## Retained workers and progress

Workers have a persistent short name that stays the same across assignments. The
inspector shows that name first, followed by the current task and separate latest
activity. Long names wrap within the native picker and remain available in its
tooltip and accessibility label. Context retains the complete assignment. Older
servers that omit the name keep the task title without a duplicate task subtitle.
The C# SDK requires `Name` when spawning a worker and normalizes it with the
server's ECMAScript whitespace rules before sending. Both enforce 1–80 UTF-16
code units without control characters or line separators; edge BOM is trimmed,
while NEL remains a rejected control character. Normalization preserves the
caller request and the original retry body and operation key.

Workers remain available to later delegated Runs in the same parent conversation. Their original parent identity is retained; each child turn records the requesting parent. New instructions require an active delegated parent task. An uncertain instruction can still be retried with its original parent and request identity after that parent finishes. The inspector keeps the worker conversation and turn history and displays recent progress reports in chronological order separately from final transcript replies. Explicit parent progress updates remain visible when diagnostic intermediate messages are hidden. Stop cancels a turn; Close ends the retained worker. Recent reports are bounded by the backend detail response.

Explicit parent updates appear inline in their original content order with the existing subtle activity border, including completed saved Live results. A saved Live result containing such an update opens its content directly; other results retain the **Task details** disclosure. Tool details retain their own disclosures, and Live task reasoning uses a collapsed **Reasoning** disclosure. Progress has consistent space next to visible answers and tools without adding space after an ending update or changing ordinary message spacing.
