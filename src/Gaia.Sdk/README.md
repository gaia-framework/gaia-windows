# GAIA .NET SDK

Gaia.Sdk targets .NET 10. It contains the GAIA HTTP clients, API models, realtime clients, and request builders. The desktop app references this project directly. Other .NET apps can reference the NuGet package.

See the [HTTP method reference](../../docs/sdk-http-methods.md) for request builders, high-level equivalents and OpenAPI regeneration instructions.

## Code sessions (preview)

### Failure recovery and task lists

Roll out the server's additive Code fields first, then this SDK and the
clients pinned to the matching source. Existing callers can keep using
review actions. On older servers `FailureRecovery` defaults to false and
the check-only retry and acknowledgment controls remain unavailable.

Load all pages with `ListAsync` and fetch `ProjectsAsync` when supported
before publishing counts. Count each task once per filter. Exclude
`Archived(assignment)` rows before testing `NeedsAttention(assignment)`.
Use `Attention()` to inspect raw status independently of personal settings.
Older clients calculating status locally can still show different counts.

After `CanAcknowledge`, pass the current task and organization to
`AcknowledgeFailureAsync`. Refresh on conflict. A new failure ID is a new
occurrence. For an incomplete verification, require `CanRetryCheck` and
recheck the local worktree when supported. Send `RetryCheckAsync` with a
distinct request ID for each confirmed operation. Reconcile an uncertain
outcome before explicitly retrying the same input with its original ID.
No model instructions accompany a check request. Keep completed verdicts
on the existing review path. Acknowledgment changes no task status.

### Trusted Code devices

Use `CodeConnection.DevicePolicyAsync` for the selected HTTPS API endpoint.
Offer persistence only after the operator enables it and the user opts in.
Keep the default `PairAsync` connection temporary. Call `EnrollDeviceAsync`
with a protected Windows P-256 public point and PC name. Show the returned
code. Assistant uses its own authenticated `CodeSessionsClient.ListDevicesAsync`,
`ApproveDeviceAsync` and `RemoveDeviceAsync`. A pending request needs an
explicit code match. Reverification uses the trusted entry without a new duration.

After approval, open a separate `CodeConnection.ResumeAsync` with the original
endpoint, registration ID and per-user key signer. Sign only the exact supplied
bytes with ECDSA P-256, SHA-256 and IEEE P1363 fixed-width signatures.
During active use, call `RefreshDeviceAsync` at or after `DeviceRefreshAt`.
Each new access token sets its own threshold at half its received lifetime
or five minutes before expiry, whichever comes later. Idle polling should
never trigger a proof. Reserve `force: true` for explicit recovery.
`RefreshDeviceAsync` coalesces parallel proofs. A challenge conflict can mean
pending approval. On resource 401 obtain a new proof, then refresh authorized
reads before asking the user to retry. Never replay a write. A 403 with
`GaiaApiException.Reason` of `recent_login`, `stronger_authentication` or
`phishing_resistant` requires a fresh human verification.

Dispose the connection on exit. Explicit sign-out can use `LogoutAsync` while
connected. For offline sign-out, protect the result of `PrepareRemoval` and
bind it to that exact server. Destroy the local key and deliver only that
receipt via `ForgetDeviceAsync` when online. Keep ordinary access tokens in
memory. Removing a pairing leaves already accepted independent runs alone.

### Using a Code session

Use `CodeConnection.Speech` on a paired connection. `GetCatalogAsync` discovers the account name and separate read-aloud and call voices. Older servers may lack this route. `ReadAsync` uses a zero-based saved turn index and audio part number. `GetHistoryAsync` returns saved messages, and `ReplayAsync` fetches an existing assistant clip.

Live transcripts and saved messages can carry a shared `CallId` for grouping and a `Kind` of `status` or `speech`. Older entries can lack both fields. Use the original message ID for clip replay and the ID from the start response for the live exchange. A transcript group ID has no control authority.

`StartTaskCallAsync` explicitly enables coding delegation. Supply an existing session ID or a `CodeVoiceTask` containing the selected repository, coding model and optional session permissions, effort, project and confirmed local base. Separate the coding model from the voice model. Inform users how the call uses their permissions and stores transcripts and assistant audio before recording. Send one `ExchangeAsync` at a time. Start the sequence at zero, advance only on success and keep any transport retry byte-identical. Wait for readiness before streaming PCM16, mono at 24 kHz. Keep the assigned session ID for post-call navigation and immediately release microphone access on exit. End the call with `StopAsync`.

On paired connections advertising `SessionPermissions`, show the eligible `CodeTarget.AutoApproveTools` and offer session debugging only when `AgentDebug` is available. Send `CodePermissions` with explicit manual turns to retain or change a grant. A one-turn debugger request uses `allowDebug` only for that scope. Queued turns inherit the stored settings. Never copy grants into handoffs. Use `RevokePermissionsAsync` with the displayed session to disable both grants immediately. Refresh after conflicts.

On servers advertising `ToolApprovals`, display the pending `CodeSession.Approval` and all of its tools before offering a decision. Pass that exact session to `DecideToolApprovalAsync`. It submits one request and disables automatic replay on authentication challenges. After a conflict or an ambiguous response, read the session again and ask the user to review any outstanding request before submitting another decision. A question response grants no tool permissions.

Resolve `Gaia.Sdk.Code.CodeSessionsClient` through `AddGaiaSdk`. Discover capabilities on the current signed-in endpoint before presenting the feature. A missing, disabled or incompatible API yields no capability. Only open readable sessions on a server advertising `CanReview`. Offer new work when `CanCreate` is set and a target is available.

Use `ListAsync` for summaries and `GetAsync` for an individual session. Keep the newest version and clear private content on account changes. Reuse the same caller-generated request ID for a retry of an identical mutation. A conflict requires a new read and an explicit decision by the user. The methods do not expose local filesystem or terminal access.

For personal Assistant chats, `ListConversationAsync(origin)` returns only rows for that conversation across all pages. Pass the saved conversation ID, selected target and reviewed instructions to `CreateConversationTaskAsync`. A validated `prepare_code_task` result can supply the optional draft ID. This uses the shared `draft-<id>` request key and a single repository. A manual start uses the caller's GUID. After a start, refresh the scoped list to restore the binding. Paired clients cannot use these methods.

Offer draft suggestions only with `ChatDelegation` and a separate task control opt-in only with `ChatTasks`. Show whether `ChatTaskPolicy` requires confirmation or allows automatic execution before enabling the controls. These capabilities do not authorize publication.

Select `start_code_task`, `continue_code_task` and `stop_code_task` for confirmation. Only an explicit opt-in under the `automatic` policy should select `start_code_task_automatic`, `continue_code_task_automatic` and `stop_code_task_automatic` instead. The read tools keep their names. Clear the action opt-in if the policy changes and never translate a pending request to a different policy.

When the server advertises `Questions`, a running task can expose an optional `CodeSession.Question`. Preserve the reply draft only while both the session ID and the question ID match. Call `AnswerQuestionAsync` with that session snapshot and up to 4,000 characters, or `SkipQuestionAsync` to dismiss it. An answer after the task finishes can start a follow-up. Skipping does not. Read the session again after an uncertain response and never resubmit automatically. `CodeSession.Compaction` contains the latest reported state and time when available.

Session detail history can include `CodeTurn.Clarifications`. Each entry holds the question and user answer. A missing answer indicates that the user skipped the question.

For a model-specific reasoning selector, read `CodeCapabilities.EffortsFor(model)`. Hide the selector when the list is empty. Pass `CodeReasoning.Select(access, model, level)` to the reasoning overloads of `CreateTurnAsync`, `CreateLocalTurnAsync` or `SubmitTurnAsync`. Use `CodeReasoning.Automatic` to clear an override explicitly. The original overloads omit the setting and let the server inherit a same-model override. The session, queued message and historical turns report their own optional efforts.

`CodeTurn.Activity` is optional. Its entries describe public progress, tools, context compaction and explicit reasoning summaries. Use server timestamps for duration and the model from the same turn. Missing usage fields indicate unknown counts. Run totals are separate from `Activity.Context`, the last request's measured or estimated input against its usable window after output reservation. For tools with `HasDetail`, call `GetActivityDetailAsync` on expansion to read the captured patch or output. Respect `Truncated` and discard details when access changes.

When `CodeConnection.Renewable` is true, an active client can call `RenewAsync` before expiry. Read the new `ExpiresAt` and `Renewable` values after a successful request. The server controls the lifetime of the same in-memory pairing. Reconnect after expiry or revocation.

When `RenameSessions` is enabled, `RenameSessionAsync` submits a single-line name of up to 120 characters together with the previous title. If another client renamed the session first, refresh and let the user decide whether to rename it again. Refresh project assignments after renaming an archived session to read its new archived version.

When `CanPair` is true, request a one-time pairing code with `IssuePairingAsync` only on explicit user action. The separate app calls `CodeConnection.PairAsync` with the endpoint and that code. Never transfer a GAIA Assistant token to a dedicated Code client. Dispose of the in-memory connection and call `LogoutAsync` to revoke it when leaving.

Use `CodeCapabilities.Allows` with the current snapshot before offering a review action. Display the repository, revision, commit ID and destination before separately confirming commit and push. When the server offers multiple models, use `GetModelChoices()` and `SelectModel()` to initialize the picker. Only new sessions may use CreateWithModelAsync. Use `CodeCapabilities.CanChooseModel` for model controls. For follow-ups, this requires `turnModels` and multiple advertised models. `ContinueAsync` omits the model. `FollowUpAsync` accepts an optional model and, to queue a single follow-up during an active run, the current attempt. Review each checked revision before commit, push or creating a draft PR in Assistant. A local review can use `IsWorktreeCurrentAsync` when the server advertises `worktreeStatus`. Comments can reference changed paths and positive line numbers. Keep interactive file and command operations in Code-only clients. Save with the file revision returned by `ReadAsync` and the current session version. Never automatically replay a command after an uncertain result.

When a user sends a direct follow-up from a GitHub review, show the pushed commit and pass the reviewed session’s `FollowUpGithubHead` as `CodeTurnOptions.GithubHead` to `SubmitTurnAsync`. The value is absent if the task is still running or the pushed commit differs from the current commit. It grants no publication rights. Omit the marker for queued, voice and automated turns.

### Code review and organization

Use `CodeTarget.Caption` to distinguish hosts and base branches with the same repository name. `CodeCapabilities.CanEdit` requires permission on the selected target. `CanUseTerminal` also excludes Local Agent targets, which support only the approved check. Use `CodeDiff.Parse` for per-file gutter metadata or `CodeDiff.Format` for a numbered plain-text view. Added and deleted files show a single column and mixed changes show both sides.

Use `CodeConnection.ProjectsAsync` only when `Projects` is enabled. Every mutation sends the last project version. Refresh on a conflict. Assignments and pins apply to Code sessions separately from personal projects. With `ReviewScopes`, request individual diffs via `DiffAsync` during review. A legacy session can return 404 for the last turn. Stage and unstage only on an interactive target, supplying the reviewed session and file path. Commit still covers the full revision. When `SideChat` is enabled, read the separate discussion with `SideDiscussionAsync` or submit a read-only question with `AskAsync`.

Windows clients can use `WindowsAgentStatus.ReadAsync` with the Local Agent Preview tray process ID explicitly selected by the user. An approved status check uses a same-user local named pipe. Offer **Check for updates** only when `CanCheckUpdatesAsync` succeeds. `RequestUpdateCheckAsync` requests a read-only verification of the tray's configured release folder. It cannot select a source or install a package. An accepted request may share a recent check. The tray displays the result and retains exclusive control over installation. This API grants no device or file permissions.

Paired Code clients may call `RepositoryStatusAsync` for an approved local target. Show the user the base commit, configured check and working-copy changes before calling `CreateLocalAsync` with the same expected base. The backend rechecks the grant. Only `WorktreeLocationAsync` returns the private agent path for interactive local sessions in review. Show the agent name and keep the path out of logs, telemetry and command launchers.

### Approved routines and GitHub checks

When `CanRunRoutines` is available, fetch `RoutinesAsync`. Use `CodeRoutine.Describe` to show the approved target, model and exact prompt before calling `RunRoutineAsync`. Checks do not invoke a model. Send only the selected ID, revision and stable request ID. Publication always needs separate approval.

When provided, `RecentRuns` contains up to five sessions for the approved routine in server order. Each records the last update, session state and saved checks. Show `unknown` as unavailable. Opening an existing session requires review access and a fresh authorized `GetAsync`, even when it appears in the list. It never starts a run.

Only Assistant can call `ScheduleAsync` or `CancelScheduleAsync`. Confirm the interval (60–10,080 minutes) and limit (1–30 runs) first. Use the refreshed routine list returned by the server. Paired clients can show the next run and remaining count.

Gate `HostedChecksAsync` on `CanInspectCi` and display its results separately from local checks. The SDK rejects a different SHA from the pushed commit. Label truncated reports as partial and preserve skipped and unknown states.

### Workspace files

Use `TreePageAsync` with the session ID, a case-insensitive path substring of up to 512 UTF-16 code units, and an optional opaque cursor. The default page size is 250 (range 1–500). Pass `CodeTree.Next` back unchanged with the same query to advance. A conflict means the repository changed, so restart from page one. Search and page changes do not invalidate a previously opened file. Check its own revision before saving. `TreeAsync` still requests the original listing without query parameters. Older servers can return a complete listing without a cursor.

### Code shell

Offer a line-oriented shell only to an interactive Code session in review with an exact target ID match and `Shell` enabled. Pass the session version to `OpenShellAsync`, then use the returned snapshot for each call. Use `ReadShellAsync` every second when visible and replace the displayed output. Serialize input, avoid replay on timeouts and reconnect explicitly. Release with `CloseShellAsync` when finished.

## Run inspection

Resolve `Gaia.Sdk.Runs.IRunsClient` and read `GetRunExperienceConfigAsync` once per signed-in endpoint. Treat failed discovery as unavailable on older servers. When `InspectionEnabled` is true, use `GetRunInspectionAsync(runId)` to fetch a private snapshot. `GetRunEvaluationSampleAsync(runId)` returns a separate sanitized export. Only offer `SubmitRunFeedbackAsync` for terminal runs with `FeedbackEnabled`. The methods accept cancellation tokens.

When both `InspectionEnabled` and `ConversationInspectionEnabled` are true, call `GetConversationInspectionAsync(conversationId)`. Pass its optional `NextBefore` value as `before` for the next page of older turns. Page totals include child usage once. Use a turn's `RunId` for run details, including optional `Versions`.

On compatible servers, `ConversationInspectionTurn.Team` summarizes the plan. `RunInspection.Team` adds prerequisites, attempts, timing, peer retrieval metadata and configured allowances. Both are optional and leave existing constructors unchanged. Match an attempt's `ChildRunId` to `Tree.Nodes` for its model, usage and inspection link. Use `Tree.Usage` for the inclusive total and check both partial flags and missing token or pricing counts. A revision attempt has `RevisionRequested` set when the previous result was sent back. Only export the separate `RunEvaluationSample`, which omits assignment details and identifiers.

When available, use `TeamInspectionAttempt.Worker` to group attempts within one team and `Role` for the role at admission. An edited task may have a different role now. The low-level `GaiaProtocolClient` also exposes optional `Team` properties on run inspections, conversation turns and evaluation samples.

`TeamInspectionAssignment.Reviews` preserves board order. A decision may have no attempt number, and one attempt may have several decisions. Use the attempt's last decision when history is unavailable. Only use unique child references whose `ParentRunId` matches the selected run.

Apply the advertised sample rate before collecting timings. On older servers `ReportRunExperienceAsync` accepts 1–24 content-free timing samples. When sampling is enabled and `CoverageEnabled` is true, use `ReportRunExperienceBatchAsync` with up to 24 samples and up to 21 unique stage and outcome pairs. Count only `started`, `discarded` and `dropped`. Counts range from 1 to 1,000,000. Either list can be empty when the other has data. See [Run inspection](../../docs/run-inspection.md) for Windows measurement boundaries and exclusions.

## Agent teams

Use the four-argument `WorkflowsClient.ImportTemplateAsync` overload to set the destination project.
The existing three-argument overload still imports a personal draft. For each agent step with a
team, bind the `teamId` and numeric `teamRevision` slots together from the selected local preset.

`TeamCapabilities.CoordinationVersion >= 1` enables `CreateTemplateAsync` and advanced board options.
Use `UpdatePresetAsync` with the previous `TeamPreset.Revision` to update a saved template.
`TeamPreset` can supply a project scope, strategy, strict roles and a task graph. Existing servers
continue to support the original `CreatePresetAsync` when team creation is enabled. Send only
`TeamFinding.ArtifactKeys` when accepting evidence. The server pins the versions from the exact
attempt and returns `ArtifactVersions`. Open `TeamAttempt.ChildRunId` for the full result if
`ResultTruncated` is true.

For `TeamCapabilities.CoordinationVersion >= 2`, saved templates support ordered `TeamRole.FallbackModels`
and opt-in `TeamPreset.ShareKnowledge` within a project. Active plans and edits cannot set a fallback
policy. Use `TeamTaskSpec.ReadResources` for shared readers and `Resources` for exclusive access. Check
`TeamBoard.CoordinationVersion` for existing boards. `TeamBoard.Knowledge` contains earlier accepted
findings and artifact text. Keep these separate from evidence for the current attempt. `TeamAttempt.Model`
and `FallbackReason` describe the actual model and reason when the server reports them.

On the board, `TeamNote.SenderRunId` and `RecipientRunId` identify the exact attempts when available. `DeliveredAt` records inbox retrieval. A closed board or a finished recipient can no longer retrieve a pending message. `TeamAttempt.CompletedAt` uses Unix milliseconds.

Resolve `Gaia.Sdk.Subagents.IAgentTeamsClient` after calling `AddGaiaSdk`. Offer team settings only when
`GetCapabilitiesAsync` returns `Enabled == true`. A missing endpoint returns `null`. Keep ordinary delegation
available after failed discovery. For users who opt in, set `DelegationSettings.Mode` to `"team"` with
`Enabled = true` and an optional saved preset ID in `TeamId`. An enabled parent can still answer directly.

```csharp
var teams = services.GetRequiredService<Gaia.Sdk.Subagents.IAgentTeamsClient>();
var board = await teams.GetBoardAsync(parentRunId, cancellationToken);
var page = await teams.GetEventsAsync(parentRunId, after: board.Sequence, cancellationToken: cancellationToken);
```

Use the optional `TeamCapabilities.Limits` to guide team creation and `TeamBoard.Limits` for an existing
plan. Check `TeamEvent.ChildRunId` and `TeamEvent.Attempt` against the board before linking historical
events to an assignment. Older events can omit these fields.

Use the board sequence for team events and the Run sequence for Run events. Continue with `NextCursor`
while it is present. A task assignment includes the task revision, role binding revision and selected findings.
A review decision identifies the observed task revision, attempt and child Run. Supply a new idempotency key
for each user action. Retry a lost response with the same key, parent, task and payload. On HTTP 409,
read the current task and ask the reviewer to check the latest attempt before submitting another decision.

## Music generation

After registering `AddGaiaSdk`, use `ListMusicModelsAsync` before showing creation controls.
It calls the authenticated `GET /api/v1/music/models` operation (`listMusicModels`) without a query.
The existing `GET /api/v1/models` catalog stays unchanged. The configured default appears first when available.
If the server returns 404 or has no music models, the SDK returns an empty list. Hide creation controls in that case.

```csharp
var media = services.GetRequiredService<Gaia.Sdk.Media.MediaCreationClient>();
var models = await media.ListMusicModelsAsync(cancellationToken);
var model = models.FirstOrDefault();
if (model != null)
{
    var request = new Gaia.Sdk.Media.MusicGenerationRequest(
        model.Id, "A minute of playful piano and brushed drums", model.Capabilities.Formats[0]);
    var result = await media.GenerateMusicAsync(request, cancellationToken);
    var track = result.Media.First();
}
```

For an instrumental reference, check `AudioReference` and use `ReferenceMediaId` with a saved recording.
For an edit, check `Editing`, `track.IsEditableMusic` and `track.GenerationModel == model.Id`, then set
`EditMediaId` to the original track ID. Use only one input per request. Keep the returned GAIA ID and
request a fresh playback link with `IMediaClient.GetMediaAsync` when reopening a track.

Generation submits once and saves results to the Media Library. Canceling the local wait can leave
a render in progress. Check the library and notifications before submitting again.

## Conversation preferences and voice

On servers reporting `WorkUpdatesSupported == true` in `GetChatDefaultAsync()`, set
`CreateConversationParams.WorkUpdates` to `"on_request"` for a memory-enabled chat without unsolicited
work updates. Omit it to inherit existing settings. On an existing conversation exposing `WorkUpdates`,
send `"on_request"` or `"inherit"` via `UpdateConversationParams`. Omitting the field preserves the saved choice.
Fresh always overrides this setting. Stop pending spoken offers and reconnect active calls after changing policy.

For a Realtime continuation, keep receiving events while awaiting playback. Call `SendPlaybackCompletedAsync`
after confirming that the player has finished all queued audio. A completed tool-only response matching
`tool_outputs_ready` or a silent `approval_decision_cue` needs no device callback if the queue was already empty.
An interrupted turn never counts as silent success. If the wait advertised `playbackCancellation: true`, send
`SendPlaybackCancelledAsync` for the same continuation ID when interrupted or timed out. The Windows client
uses a 30-second deadline. Discard pending waits on disconnect. Never resend a tool call, approval or user
request to resume an explanation.

## Activity and delegated work

The optional `DelegationProposal.ChangeLimit` accepts 0–16 writes over the lifetime of a plan. Omit it to use the number of planned writes. A plan with zero may still run read-only checks. Show the server’s `ChangeLimit` and `ChangesUsed` in the review, and check `DelegationCapabilities.Metrics` for account-level delivery and outcome counts. Older servers may omit these fields.

In supported release plans, `tag org/repo v1.2.3 @1` uses the verified merge from step 1. A matching `draft-release org/repo v1.2.3 @1` in step 3 allows `publish org/repo @3 v1.2.3 @1`. Use `provenance org/repo @org/sdk@1.2.3 latest @1` for a read-only package check. Keep the original references through review. The server binds each one to a verified result in that repository.

Resolve `Gaia.Sdk.Activity.ActivityClient` through `AddGaiaSdk`. Activity combines work visible to the signed-in owner. Follow opaque cursors within the requested section. Check `Partial` before interpreting an empty result as an all-clear.

```csharp
var activity = services.GetRequiredService<Gaia.Sdk.Activity.ActivityClient>();
var current = await activity.ListAsync(token: cancellationToken);
var options = await activity.CapabilitiesAsync(cancellationToken);
if (options.Enabled)
{
    var proposal = await activity.ProposeAsync(new(
        "Review the release notes", "track", ["Check the release notes"],
        DateTimeOffset.UtcNow.AddDays(2)), cancellationToken);
    // Display the destination, expiry, permission and all steps before asking to start.
    Console.WriteLine($"{proposal.Title} · {proposal.Status} · revision {proposal.Revision}");
}
```

After explicit review, call `StartAsync(proposal.Id, proposal.Revision, requestId, cancellationToken)`. Generate one GUID per decision and reuse it only to retry the identical request. A stale revision requires reloading the assignment and reviewing it again. A proposal is saved for later review even when it is never started.

Use `CommandAsync` only for actions offered by the latest assignment. Starting an assignment does not authorize a later external change. Check the deployment's capabilities and account freeze before offering approval. A handoff code opens the assignment for the same owner and conveys no approval.

If `SelectedReminders` and `Reminders` are enabled, a new personal plan can use permission `selected` and end with one `remind` step. Show the exact reminder, checks and expiry. Only after explicit consent, send `CommandAsync(proposal.SourceId, "authorize", proposal.Revision, requestId, cancellationToken)` instead of starting it. Pausing the plan or freezing changes revokes that advance permission.

Request `AppointmentsAsync` when someone opens the personal appointment picker. Show the date and title locally. Copy only the selected `Label` into the proposal. Show partial coverage when `Incomplete` is true and let the server recheck that occurrence before any dependent action.

`SetFrozenAsync` preserves the owner's other settings. To change the personal limit or context sharing, use `SetPolicyAsync` with the current policy revision and frozen state. A zero limit blocks new changes, a null limit restores the deployment allowance, and a null context preference leaves sharing unchanged. A settings change invalidates outstanding advance permissions.

Use `ReleaseActions` to show supported individual release changes. An enabled `Releases` capability also permits a `release` proposal with automatic checks and listed changes. Show all actions, pinned targets, expiry and patch contents before sending the explicit `authorize` command. Never infer this authorization from a saved plan or start command. After a pause, the owner reviews each remaining change separately. If `ResolverAvailable` is absent, show the limited dependency preparation option.

Only display `DelegationStep.Patch` on a verified private patch or a specific `apply-patch` step fetched for the current owner. Recheck the revision and patch contents before export. `DependsOn` contains one-based step numbers. An empty array marks an independent check. Follow-up audits and feedback use the existing revision-bound commands when offered by the latest plan.

### Briefings, objectives and routines

Use `ActivityScope` to select a single destination. Leaving both identifiers empty means Personal. Servers without this feature return HTTP 404. The same client and feed APIs still work independently.

```csharp
var scope = new ActivityScope();
var view = await activity.GetContinuityAsync(scope, cancellationToken);
foreach (var item in view.Items)
    Console.WriteLine($"{item.Title} · {item.Reason}");

// Only after the owner explicitly requests a draft.
var draft = await activity.UpdateContinuityAsync(view.Revision,
    ActivityChange.PlanNextSteps("Prepare the release checklist"), scope, cancellationToken);
```

`ActivityChange.MarkReviewed(view)` uses the displayed server timestamp and requires all sources to be available. Only submit it on explicit review. Send each change with the current revision and exact same scope. On HTTP 409, fetch the latest view for a new decision.

Provide `IGaiaAuthorizationNotifications` on your token provider when supporting account changes. Activity continuity checks the authorization generation and endpoint when renewing credentials. If either changes during a request, discard the prior view and load the current owner's destination again.

Use `CreateObjective` and `UpdateObjective` to track milestones. `PlanObjective`, `Replan` and `UseRoutine` create editable previews. Show preserved receipts, removed steps, dependencies and permission. `ProposePlan` returns a `ProposalId` for an independent `GetAsync` and explicit review before starting. `DiscardPlan` removes the preview. Use `SaveRoutine` with a completed assignment revision to save a template, or `DeleteRoutine` to remove one.

Use `UseRoutine(routine.Id, inputs)` for one draft. Key values by the current parameter keys, such as `p1`, and keep them to a single line of 160 characters or fewer. Check the resulting steps and permission. Missing values can produce a manual checklist. `EditRoutine(id, version, title, defaults, enabled)` creates a new version. Keep secrets out of saved defaults. Review the historical parameters before calling `RestoreRoutine(id, version, restoreVersion)`. The optional `Executions` list links to recent assignments by ID and records which version each used.

`Settings` requires both the alert mode (`inbox`, `important`, `all`) and the outcome learning choice. Preserve the other value when changing one setting. Learning is opt-in for future outcomes. `ForgetLesson` removes a learned outcome. Disabling learning clears learned suggestions and keeps saved routines.

When the current Activity view has `ContextualAdvice == true` and `Learning` enabled, use
`GetAdviceAsync(view.Revision, scope, steps: draftSteps, planId: view.Plan?.Id, token: cancellationToken)` on request.
Provide one subject using `steps`, `routineId` or `assignmentId`. An absent suggestion is a valid result.
The examples refer to assignments in that destination. A suggested check may be copied to a draft
after review. It grants no approval. For explicit dismissal use `UpdateContinuityAsync` with
`ActivityChange.DismissAdvice(advice.Id)` against that same revision and scope.

## Private Insights inbox

Resolve `Gaia.Sdk.Insights.InsightsClient` through `AddGaiaSdk` for the signed-in owner.
Opening an inbox never grants a source or approves an action. The default scope is personal.

```csharp
var insights = services.GetRequiredService<Gaia.Sdk.Insights.InsightsClient>();
var status = await insights.GetStatusAsync(cancellationToken);
if (status.Available && !status.Shadow)
{
    var page = await insights.ListAsync(token: cancellationToken);
    // Render the items inside this owner's authenticated view.
}
```

A missing status endpoint means the deployment does not support Insights. Fetch current preferences
before editing, include their revision and explicitly opt in to each source. Review the preview
before confirming an action. Refresh after conflicts and never replay an uncertain action.

When `status.ReviewEnabled == true`, use `CatchUpAsync(scope)` to show a batch of changes.
Only call `AcknowledgeCatchUpAsync(batch.Checkpoint, scope)` for a nonempty checkpoint after
the owner reviews that batch. Reload on conflict. This leaves each item's read state unchanged.
`QuietAsync(scope)` explains delivery decisions even while paused. Pass an optional
`InsightQuietPreview` to compare temporary settings without sending alerts or saving changes.

When `preferences.Reliability` is present, edit the returned object with a `with` expression.
Send the full policy with the current preferences revision, including explicit zeroes and
opt-outs. Hide new automatic reminder grants when `status.ActionsEnabled` is false or
`status.AutomaticRemindersEnabled == false`. Allow revoking existing grants at all times.
A reserved alert counts toward the daily limit. Treat project notifications,
critical exceptions, outcome learning and automatic reminder creation as separate grants.
After a conflict, fetch the current settings and ask the owner to review their choices again.

Display `Priority`, optional `PlanningNote` and `Delivery.Events` from the authorized item.
`RespondAsync(id, revision, "acknowledge")` stops follow-ups. Reading an insight alone
does not acknowledge it. Only offer `"protect"` when `Delivery.CanProtect` is true.
Use `ConfirmReceiptAsync` solely for the matching authenticated notification ID after
presentation. Neither a device receipt nor a provider acceptance proves the owner saw it.
Enable outcome feedback only with `LearnOutcomes`. When present, `LearnBehavior` is a
separate opt-in for how the owner handles updates. It requires personalization.
`PredictiveAlerts` requires planning. Leave absent fields unset on older deployments.

Use `ReviewSuggestionAsync` with the current continuity revision and original scope.
An absent effect changes ranking. A `briefing` effect holds routine updates for an
existing briefing. For either, when `Undo` is true, offer only the corresponding
restore action and submit it with `accept: true`. A `channels` suggestion can open
delivery settings or be dismissed. Never accept it or enable a channel automatically.

When `status.ContinuityEnabled == true` and Insights is active and visible, call
`GetContinuityAsync(scope)` for goals, related updates, feedback signals and behavior summaries.
Open related items with `GetAsync` and verify the current project and assistant before display.
An item’s optional `Investigation` contains read-only context for its evidence.

When `Situations` is present, show each goal’s current summary, optional plan, investigation and history.
Only `verified` and `confirmed` links are established connections. Let the owner review `suggested`
and `available` records with `ReviewSituationLinkAsync(revision, id, itemId, "confirm", scope)`.
When the link includes `ItemRevision`, use
`ReviewSituationEvidenceAsync(revision, id, itemId, "confirm", link.ItemRevision, "blocks", scope)`
to confirm the chosen relationship against that exact evidence. Reopen the insight if
`NeedsReview` is true. Refresh on conflict and ask again before saving.
Use `"exclude"` for verified, confirmed or suggested links and `"restore"` for excluded records.
Always use the original project and assistant with the current revision. Keep evidence private.
When `InvestigationLimit` is present, pass an `InsightLearningUpdate` with that property set to 0–12
to change the account’s daily check limit. Setting the limit does not grant access to sources.
Optional suggestion `Question` and `Evidence` fields provide context for an explicit decision.

When continuity includes `WorkSchedule`, the account owner can replace the full week via
`UpdateLearningAsync(view.Revision, new() { WorkSchedule = [new(1, "09:00", "17:00"), new(7, "22:00", "06:00")] })`.
Supply one interval on each selected day, Monday 1 through Sunday 7. Times are local
to the account's existing Insights time zone. An earlier end time means the next day.
The SDK rejects empty weeks, duplicate days, invalid 24-hour times, equal endpoints
and overlaps, including across Sunday and Monday. Omit this field for unrelated changes.
Older servers omit the field, so clients should hide schedule editing.

When continuity also returns `TimeZone`, include a new `TimeZone` (for example
`"Europe/Paris"`) in the same `InsightLearningUpdate` as `WorkSchedule` to save
both against one revision. Omit it to keep the current zone. Reload preferences after
a zone change. Quiet hours and scheduled briefings use this zone too. Explicit goal
targets are absolute instants and keep the same instant when displayed in the new zone.

In WinUI, use **Insights → Goals & learning → Edit hours** or **Settings → Delivery and
escalation → Quiet hours and limits**. Choose a named IANA zone, GMT or UTC. The
device shortcut copies its current zone once. If Windows cannot convert its zone
without changing the clock rules, choose a named zone explicitly. Raw offsets and
ambiguous abbreviations such as EST are rejected. If an older account stores an
unsupported zone, set `PreserveTimeZone = true` on the preferences patch to omit
`timeZone`. This lets the user pause Insights or revoke access before correcting
the zone. Supply a supported zone and leave the flag false to save a replacement.

On servers returning `SpokenBriefings` in continuity, a goal can carry a `TargetAt` instant
and each milestone can carry an estimate of 1 to 4,800 working minutes. Omit either field to
preserve the stored value or set it explicitly to null to clear it. Convert user input in
the Insights time zone. Check for skipped and repeated local times before saving.

Show a situation’s optional `Outlook` as a forecast. Separate observed facts from
possible risks and show the latest start and milestone windows in the selected time zone.
Only open `EvidenceIds` that still match verified or owner-confirmed links. An estimate
does not reserve calendar time. The optional `Evaluation` compares scoped feedback counts
over two successive windows of `Days` days. Display the reported sample size and avoid
inferring an overall accuracy rate from unrated updates.

Pass the latest continuity revision to `UpdateLearningAsync`, `SaveGoalAsync`,
`DeleteGoalAsync` or `ResetSignalsAsync`. Use the returned revision for the next change.
After a conflict, fetch the view again and let the owner review it. Learning choices apply
account-wide. Goals and feedback resets apply only to the supplied scope. Omitting the signal
ID resets all feedback signals there. Turning off Insights also removes goals.

Treat milestones starting with `pr `, `release `, `npm ` or `consumer ` as automatic checks.
Display their server-provided progress and keep manual completion disabled. GitHub checks
require the owner’s selected repositories. Inform the owner before saving an npm check that
it sends the package name and version to the public npm registry.

An explicit `false` for `InsightStatus.VoiceEnabled` or `NotificationsEnabled` pauses the
channel even when its owner preference is on. Let owners revoke saved permissions while paused.
Older servers can omit these fields. Require owner consent and a fresh server-issued delivery
decision on those servers too. The Windows client supports voice offers during eligible managed
WebSocket calls. It skips Fresh, project, assistant, recorded and WebRTC calls.

With voice permission already enabled, the account owner can opt in to `SpokenBriefings`
and set `BriefingLength` to `brief` or `detailed` through `UpdateLearningAsync`. Call
`RequestBriefingOfferAsync` only during a quiet opening. Do not read continuity data to
probe permissions in a call. The server checks eligibility before looking up items.
A contextual invitation supplies
an offer ID and count for this session. Play only the known generic question, then wait
for the owner’s response. Pass the same conversation, session and offer IDs to
`AnswerBriefingOfferAsync` once. The offer expires after one minute. Stop if access,
call state or playback changes. Never retry an uncertain decision or retain the returned
speech in the transcript. Keep `RequestAnnouncementAsync` for generic offers.

### Read-only planning

Check `ContextualPlanning == true` on the current Insights continuity view and keep its scope and revision.
Request a recommendation only when asked. Pass at most one of `availableMinutes` and `availableUntil`.
A result may be uncertain or have no fit. Show limitations alongside the recommendation.

```csharp
var view = await insights.GetContinuityAsync(scope, cancellationToken);
if (view.ContextualPlanning == true)
{
    var next = await insights.GetNextActionAsync(view.Revision, scope, availableMinutes: 20, goalId: goalId,
        token: cancellationToken);
    var preview = await insights.CompareForecastAsync(view.Revision, goalId,
        new InsightScenario.Target(proposedDeadline), scope, cancellationToken);
}
```

Use `DelayStart`, `Target`, `Busy`, `Effort` (one-based milestone), `Dependency` or `Prioritize` for a single
hypothetical change. Dates use `DateTimeOffset` and are sent as UTC. Both forecasts come from the same
snapshot. Reopen the goal and review its current revision before making any actual change. Discard
results on an account, destination or revision change.

## Mail follow-ups and Inbox briefings

The signed-in owner can opt into either feature with `Gaia.Sdk.Insights.InsightsClient`. Enable the selected mailbox in Insights, grant mail read access, and enable the follow-up category. Use `GetMailFollowUpsAsync`, `FollowMailAsync` and `CancelMailFollowUpAsync` for a reviewed sent message and recipient. Use `GetMailBriefingsAsync`, `ScheduleMailBriefingAsync` and `CancelMailBriefingAsync` for a recurring unread Inbox count. Provide the mailbox ID, local HH:mm time, IANA time zone, a 12 or 24 hour lookback and weekday choice. Display the check time and partial flag. A missing count is unknown. Neither feature sends mail.

## Private Desk reviews

Resolve `Gaia.Sdk.Integrations.Desk.DeskClient` through `AddGaiaSdk`. Calls use the signed-in user's current GAIA server and session. Existing integration methods keep their previous payloads. Google and Microsoft permission changes, disconnects and calendar settings stop if the endpoint or the authorization generation supplied by `IGaiaAuthorizationNotifications` changes during refresh or pagination. Run recovery, results and approval decisions use the same check. On a session change these calls can throw `OperationCanceledException`. Recover the original Run in its owner's session before retrying a decision.

Use `UpdateProviderCapabilitiesV2Async` only from a full editor that understands the current account capability list, when a Desk permission is selected or already enabled. This includes removing the last Desk permission. For legacy permissions alone, use `UpdateProviderAccountAsync` to stay compatible with older servers. Keep granted and enabled permissions separate.

```csharp
using Gaia.Sdk.Integrations.Desk;

var desk = services.GetRequiredService<DeskClient>();
var proposed = await desk.PrepareAsync(new DeskInput("draft", "local", "Release summary")
{
    Body = "The release report is ready.",
    To = ["recipient@example.test"]
}, cancellationToken);
var review = await desk.GetItemAsync(proposed.Id, cancellationToken);
```

Present `review.Input` and every entry of `review.Details` as **plain text** in the authenticated app. Enable decisions only for supported, complete, unexpired pending items. Keep the displayed snapshot. After an explicit on-screen choice, retrieve the item again, compare it to the displayed version and submit `DecideAsync(id, revision, digest, decision, cancellationToken)` only if unchanged. Choose `approve` or `cancel`. A saved draft and a send require different reviews. The SDK never approves work from model output.

On a supported server, `GetMessageLinkAsync(provider, providerAccountId, messageId, cancellationToken)` resolves an original message through the authenticated Desk API. Call it after the user chooses a source message. The SDK accepts only HTTPS links to the corresponding Gmail or Outlook host. Recheck the active session before handing the URI to the browser. If the link is unavailable, leave the review intact and direct the user to the mailbox.

For chat or recovered voice tasks, use `MessageContentItem.DeskReviewId` to open the current Desk review. The `prepare_desk_item` result supplies `reviewId`. The `prepare_desk_mail` and `prepare_desk_action` results supply `deskReviewId` and a positive `deskRevision`. The latter tool can also reference a completed comparison or summary. Never infer a review from transcript text or tool arguments. A review link does not authorize a decision.

Use `GetOverviewAsync` for existing reviews, `SearchAsync` for account-scoped results and `DownloadAsync` to export a saved private document. Desk downloads are limited to 1,000,000 bytes. Verify the exact byte count and SHA-256 fingerprint against the displayed review before saving. Before dispatching mail with an attachment, re-read the saved private document and check its ID, name, byte count and fingerprint against the preview.

Do not place search results, bodies, previews or credentials into logs, prompts or activation URLs. On a conflict, refresh and re-review. For an interrupted decision, inspect the original ID before taking further action. In particular, never retry an uncertain send automatically.

## Calling an endpoint

For painted image edits, read `IImagesClient.GetEditingCapabilitiesAsync` and select a model with `SupportsMask`. Use `UploadEditMaskAsync` with the first source image’s media ID and an opaque grayscale PNG matching its oriented dimensions. White requests a change and black protects the region. Put the original image first in the Run content and set `CreateRunRequestDto.ImageEditSelection` with the model, returned mask ID and source ID. The existing Run approval flow handles the edit.

For personal MCP, use the signed-in user's GAIA session. `IntegrationsListPersonalMcpAsync` lists deployer-defined OAuth servers. Call `IntegrationsStartPersonalMcpAsync`, open the returned authorization URL in the user's browser, and pass the callback's state, code and issuer to `IntegrationsCompletePersonalMcpAsync` in the initiating session. The callback handler must own the redirect URI registered by the deployer and verify the returned state against the start response. For GAIA’s web callback, start the connection from the Integrations page. Use `IntegrationsDisconnectPersonalMcpAsync` to disconnect that account.

For user-added HTTPS servers, `IntegrationsListMcpEndpointsAsync` returns the deployment policy, approved origins and the caller's saved endpoints. Call `IntegrationsSaveMcpEndpointAsync` with the URL, label, enabled tools and optional bearer token. Saving the same URL replaces its settings. Omitting the token clears the previous credential. Use `IntegrationsDeleteMcpEndpointAsync` with the returned endpoint ID to remove it.

For a typed call, construct `GaiaProtocolClient` with your HTTP client and endpoint provider, or resolve it through `AddGaiaSdk`. This example reads an assistant and its resolved instructions. The client also accepts optional token and refresh providers.

```csharp
using Gaia.Sdk.Protocol;

var api = new GaiaProtocolClient(http, endpointProvider);
var response = await api.GetAssistantAsync(assistantId, cancellationToken);
Console.WriteLine(response.Assistant.ResolvedInstructions.Value);
```

`Gaia.Sdk.Protocol.Models` contains the JSON and form types. On nullable optional fields, leave the property unset to omit it or assign `new(null)` to send an explicit null. For a multipart file, provide an `UploadFile` with its filename and a factory that opens a fresh stream. Dispose download and streaming responses when finished. Set `AllowAutoRedirect = false` on the HTTP handler to inspect OAuth redirect status and location.

For file transcription, import `Gaia.Sdk.Speech` and call `TranscribeAsync` with an `UploadFile` and optional `TranscriptionOptions`. The result includes text and any returned segments, languages and word timestamps. Use `await foreach` with `StreamTranscriptionAsync` to receive deltas, snapshots and the completed transcript. Provider failures and incomplete streams surface as errors.

Video generation can take several minutes. Configure the supplied `HttpClient.Timeout` for the provider's generation window and pass a cancellation token. A `GaiaApiException` carries GAIA's error `Code` and nullable `Uncertain` flag. When `Uncertain` is true, the provider may already have accepted the job. A lost connection or client timeout can also leave the outcome unknown. Check the result before submitting another paid request.

For account updates, enumerate `protocol.StreamUserEventsAsync(after: cursor, cancellationToken: token)`. Each item includes the event name, typed payload and resume cursor. Persist the cursor after processing an event so the next connection can resume there.

Set the HTTP client's base address to your deployment's API root, including the trailing slash. Set credentials for that deployment using your application's authentication flow. The following example uses a request builder and deserializes an existing SDK model.

```csharp
using Gaia.Sdk.Contracts.Models.Assistants;
using Gaia.Sdk.Core;
using Gaia.Sdk.Protocol;
using System.Net.Http.Json;

using var http = new HttpClient { BaseAddress = new Uri("https://gaia.example/api/v1/") };
http.DefaultRequestHeaders.Authorization = new("Bearer", accessToken);
using var request = AssistantsRequests.GetAssistant(assistantId);
using var response = await http.SendAsync(request, cancellationToken);
response.EnsureSuccessStatusCode();
var result = await response.Content.ReadFromJsonAsync<GetAssistantResponse>(GaiaJson.Options, cancellationToken);
var assistant = result?.Assistant;
```

The domain clients also accept an HTTP client, endpoint provider and, where needed, token and refresh providers. Desktop apps can use `AddGaiaSdk` with their own host services. Protocol builders are a lower-level alternative for the full versioned HTTP API. They create relative requests, accept standard `HttpContent` for bodies, and leave authentication, sending, cancellation and response handling to the caller. Use `JsonContent` for JSON, `MultipartFormDataContent` for uploads, and `HttpCompletionOption.ResponseHeadersRead` for streaming responses.

SDK data types live in `Gaia.Sdk.Contracts`. Desktop view models, navigation and presentation remain in the desktop projects.

### Live voice input

Use `IVoiceClient.GetModelsAsync` to choose a configured model, its default voice and allowed delegation
mode. On `voice.session.ready`, offer typed messages and still images only when the model supports
`textContext`. Offer camera sharing only for `continuousVideo` and after an explicit user action.
Snapshot models such as Gemini Live use `ILiveVoiceSession.SendVideoFrameAsync` for raw JPEG
bytes up to 128 KiB and 768 pixels on the longer edge, no more than once per second.
GPT-Live 1.2 requires H.264. Check that the catalog and ready message both advertise
`videoStreamFps` from 1 to 60. Use the lower rate. If either rate is missing or encoding
fails, stop camera sharing and keep audio active. Call `SendVideoAccessUnitAsync` for each encoded
Annex B access unit in order, up to 128 KiB each. Use constrained baseline, no B frames,
and include SPS and PPS on every keyframe. The SDK supplies timestamps and sequence numbers.
When a frame is dropped, the SDK waits for the next IDR. The SDK rejects JPEG on streaming calls.
Cancel capture on hangup, reconnection or backgrounding. Keep audio independent of camera access.

## Adaptive Identity

Resolve `Gaia.Sdk.Identity.IdentityClient` from `AddGaiaSdk` to manage the signed-in user's built-in GAIA or a specific named assistant. Pass `null` for built-in GAIA. The same named assistant ID selects its journal across devices and models. The personal memory client manages a separate collection.

Read `GetSettingsAsync` for the deployment's availability, learning availability, mode and revision. Pass that revision to `SetModeAsync` when the user changes modes. Off keeps the journal dormant. Use recalls eligible entries. Learn also allows new experiences and reflections. Fresh chats use the authored identity and contribute no entries.

`ListAsync` supports journal search, kind, location and cursor pagination. An omitted location lists all entries the owner can manage. Pass `"personal"` for personal entries or a project ID for that project's entries. `GetProfileAsync` and `GetChangesAsync` without a project ID return the general profile and its history. A project ID selects that project's effective profile.

For owner edits, pinning, retirement, forgetting and sharing, send the entry's current revision. If the server reports a conflict, reload the entry before asking the user to retry. Before calling `ShareLessonAsync`, show the exact lesson and destination to the owner. Sharing a named assistant's lesson preserves its project scope. `ReflectAsync` queues eligible existing source turns for later processing. Its receipt reports how many were queued.

Use the settings response’s `Worker` property to display heartbeat status and the age of the oldest pending source when reported. Read `VoiceRoutes` for the transport capabilities before applying owner consent and Fresh chat restrictions. `GetImpactAsync` previews reset or entry removal. Display `AffectedTendencies` and indicate when `AffectedTendenciesTruncated` is true. Access to a cited chat message still requires authorization for that conversation.

## Local verification

From the repository root, run the following commands with .NET 10 and PowerShell 7.

```powershell
dotnet test src/Gaia.Sdk.Tests -c Release
./eng/test-sdk-package.ps1
```

The script packs a unique prerelease version into a temporary feed, restores it in a new console project, exercises the client and removes the feed and consumer. To serialize SDK objects for a protocol request, use `JsonContent.Create(value, options: GaiaJson.Options)`. This preserves the SDK's camel-case wire names and omits unset properties.

## SDK versions and releases

Gaia.Sdk has its own [Semantic Version](https://learn.microsoft.com/en-us/nuget/concepts/package-versioning). WinUI can keep using the SDK project reference while external apps pin a NuGet version. Contributors describe the consumer impact in their PR. A maintainer picks the highest bump required by the SDK changes since its last release.

| Change since `1.2.0` | Example | Next stable version |
| --- | --- | --- |
| Patch | Fix how a documented response is parsed | `1.2.1` |
| Minor | Add an optional parameter or a new client method while preserving existing calls | `1.3.0` |
| Major | Remove a public method or change a public signature incompatibly | `2.0.0` |

Set the intended stable version in `VersionPrefix` in `Gaia.Sdk.csproj`. A maintainer can update it once for a batch of changes. Leave the suffix out of the project file. The release workflow generates RC numbers.

### Cut an SDK release

1. Merge SDK work into `develop` and review the intended stable version. Branch `release/X.Y.Z` from `develop`, or `hotfix/X.Y.Z` from the stable branch. The branch number is the **overall Desktop release**.
2. When a new SDK version is pending, a trusted release branch push creates `sdk-v<VERSION>-rc.<run number>`. The SDK workflow tests, packs, installs the package into a standalone app, and retains the tested bytes. With publishing enabled it pushes that artifact to NuGet. Install that exact RC to test it in another app.
3. Merge the reviewed release or hotfix into the default branch using a merge commit. The automation creates the stable SDK tag when due and runs the same package workflow. An unchanged, already released SDK needs no new tag. Forks skip release jobs. Set `NUGET_PUBLISH_ENABLED=false` for a pack-and-test rehearsal. The official gaia-framework/gaia-windows repository can publish while private.

The Desktop release guide (`docs/versioning.md` in the repository) covers coordinated releases, retries and branch setup.

To rehearse before pushing a tag, run the following from the repository root. The local commands use a temporary consumer and leave the package in `artifacts/sdk`.

```powershell
dotnet test src/Gaia.Sdk.Tests -c Release
dotnet pack src/Gaia.Sdk -c Release -p:Version=1.3.0-rc.1 -o artifacts/sdk
./eng/test-sdk-package.ps1 -PackagePath artifacts/sdk/Gaia.Sdk.1.3.0-rc.1.nupkg
```

### Enable NuGet publishing at launch

- In the final GitHub repository, create the `nuget` environment, restrict it to SDK release tags and protect who can create or move `sdk-v*` tags. In that environment, create an Actions secret named `NUGET_USER` containing the publishing account's NuGet.org profile name. GitHub masks the secret value in the publish job's logs.
- In NuGet.org, set up [Trusted Publishing](https://learn.microsoft.com/en-us/nuget/nuget-org/trusted-publishing) for the final GitHub owner and repository, workflow filename `sdk-release.yml`, and environment `nuget`. Scope the policy to `Gaia.Sdk` and allow creating the package for its first release. The publish job obtains a short-lived credential through GitHub OIDC.
- Set `NUGET_PUBLISH_ENABLED=true` when ready for the first public release. Enabling it alone does not start a release. If a publish reports an existing version, check NuGet.org before retrying. Use a new version for changed bytes.

## Personal pins and transcript windows

On servers that return a conversation with `PinRevision`, call `IConversationsClient.SetPinAsync(id, desiredState, revision, mutationId, cancellationToken)`. Use the returned conversation, including the server timestamp. Re-read the conversation on conflict or timeout before another change. A metadata event without pin fields leaves the last known preference intact.

When `MessagePagingSupported` is true, request `GetMessagePageAsync(id, new MessagePageRequest(), cancellationToken)` for the latest 50 messages. Pass a single opaque `Before` or `After` cursor for adjacent pages, or `AroundMessageId` to focus a persisted message. Keep `IncludeIntermediate` consistent across requests. A stale cursor requires a new anchor. The existing array method remains available for legacy servers.

For a conversation source, include the originating `SourceConversationId` and `AnswerMessageId` on the anchor request. A denial ends the lookup. Read receipts use the displayed persisted message sequence. Run event counters and voice positions are independent.
