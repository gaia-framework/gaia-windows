# Scheduled tasks on Windows

Tasks in the navigation pane shows the signed-in user's backend-owned scheduled
tasks, including those created by GAIA tools. The Windows app does not schedule
work locally and does not need to remain open for a task to execute.

## Using Tasks

- Filter Upcoming, Paused, History or All tasks, and search task text.
- Select a row to edit, pause, resume or view its execution history. Open
  conversation, Cancel task and Delete task are available in the command bar's
  overflow menu. Narrow windows move more commands into that menu.
- Create a reminder (no generation) or an AI task (normal usage and approvals).
  Choose a one-time date, daily/weekday/weekly repeat, or a six-field cron schedule.
  All entered times use the displayed timezone; the backend validates the schedule.
- Choose a new task conversation or separately select an existing conversation.
  Existing tasks retain their original routing and delivery channels.
- The optional model comes from discovery. Leaving it unset uses the existing
  conversation/server default; it does not change any global model preference.

Only paused tasks offer Resume. Failed tasks remain in History and can be edited,
cancelled or deleted according to the existing backend contract. Pausing/cancelling
stops future occurrences; an AI Run already in progress may continue. Open its
conversation to manage that Run or answer approvals.

## Architecture and recovery

`Gaia.Sdk/Tasks/ScheduledTasksClient` uses the existing authenticated `/tasks`
endpoints, shared token renewal, cancellation and error handling. It implements
the shared `IScheduledTasksService` port directly, like the existing realtime-media
adapter; no extra forwarding service or scheduler is introduced.

`TasksPageViewModel` owns reads, filters and mutations. `ScheduledTaskDraft` owns
request mapping and edit conflict checks. XAML owns layout; code-behind handles
native dialog and navigation lifecycles. Native theme resources and the shared
dialog viewport behavior keep actions reachable in smaller windows.

Editing fetches the latest definition before saving, preserves unedited payload
fields, and rejects conflicting local text/model/schedule changes. Schedule
comparison retains exact instants across the repeated DST hour and sub-minute
changes. The backend has no atomic version precondition: another writer can still
race after this read, as with the React editor. No backend API contract changes
are made here.

Text edits preserve a single text part's metadata and all surrounding attachments
in their original order. Multiple plain text parts can be replaced with the edited
text. If multiple text parts also contain metadata or are interleaved with other
content, the editor rejects text changes rather than losing hidden information;
model and schedule edits remain available. Unchanged content is preserved exactly.

Reads refresh every 15 seconds while the page is loaded; obsolete results and
failures are ignored. Unloading clears rows and cancels pending work. Mutation
controls prevent duplicate submission, errors retain the editor draft, and the app
does not automatically retry a failed creation. After uncertain connection errors,
check Tasks before submitting again.
