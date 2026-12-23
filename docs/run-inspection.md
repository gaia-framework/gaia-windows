# Inspect chat conversations and runs on Windows

Choose **Inspect run** below an assistant message, from its context menu or on a run status row. When status rows are enabled, an unsuccessful run with a visible user turn can still be inspected without a saved assistant reply. The button appears when the server advertises inspection and the run is identifiable.

The inspector opens beside wide chats. Drag the divider or focus it and press the arrow keys to adjust its width. In smaller windows the inspector uses the chat area. Choose **Close** or press **Esc** to return. **Refresh** fetches a new snapshot. There is no polling for inspection details.

## Compare turns

In a saved chat, choose **Chat actions → Inspect conversation** when the server supports it. Select a turn to open **Inspect run**, then use **Back** to return to the same page. **Older** and **Newer** move between pages of up to 100 turns, newest first. Refresh the newest page to see recent work.

- Each summary covers the current page. It counts child runs once. **Usage and cost** shows their contribution separately, and **Usage by model** groups requests by model.
- A model switch compares neighboring turns with known models. A reservation records capacity set aside for a model request. Reservations can outnumber completed calls. Tool requests can also be rejected.
- Costs use micro-units. Reported amounts and estimates for unreported requests stay separate. A dash means unavailable. Warnings identify missing records, missing token reports or requests without a price.
- Context tokens show the first retained input measurement for the turn. History counts show how many messages the run started with. Either can be missing. In **Inspect run → Versions**, compare the release, agent, instructions, tools and settings labels recorded at the start. This section only appears when the server has revision data. It does not reveal instruction text.

## Inspect an agent team

On compatible servers, team turns in **Inspect conversation** show plan status, accepted tasks and attempts. Select the turn to open **Inspect run → Agent team**. The section is absent for ordinary runs and on older servers.

- Expand a task under **Tasks and prerequisites** to see its attempts, models, costs and waits. **Review history** lists decisions in board order, including repeated reviews of an attempt and decisions made before assignment. Review wait ends at the first recorded review. Older servers may supply only the last decision per attempt.
- **Inspect child run** opens that exact attempt. A link appears only for a unique matching child of the selected run. Conflicting attempt references are omitted from the cost breakdown and timeline. **Back** returns to the lead.
- In **Worker timeline**, compare start offsets on a shared axis. An attempt spans admission to completion, including time queued or waiting for approval. Peak overlap counts concurrent attempts. An open approval is marked separately from measured waits. Missing timestamps leave a dash.
- **Usage by worker** separates the lead from each numbered worker. Numbers apply within this team. Each attempt shows its role at assignment when recorded. If an older server omits a worker number, usage stays under the task. Requested revisions are a subset of those attempts. Combined usage includes each run in the returned tree once. Incomplete token reports and unpriced requests are flagged. **Shared budget** shows used and remaining reservation limits when configured.
- **Peer messages** identifies sending and receiving attempts and shows when each message was queued and retrieved. A worker can finish without retrieving a message. Retrieval records an inbox read and leaves open whether the worker acted on it. Message text remains private.

The evaluation sample keeps its separate summary of counts and coverage. Its top-level usage belongs to the lead. The optional team tree already includes the lead, so never add those totals together. A partial evaluation tree omits usage totals.

## Read the evidence

- **Execution timing** shows recorded operations on one time axis. Read each row as start offset, duration and outcome. Work can overlap. Retry, wait and HTTP details appear when recorded.
- **Execution tree** separates the selected run from delegated work. Open a subagent with **Inspect** and use **Back** to return. Combined totals cover the returned tree. Partial trees are flagged.
- **Timeline** shows retained state changes, approvals, tools, subagents and budget reservations. Choose **Show all events** for a long history.
- **Usage and cost** keeps reported cost separate from additional estimates. A reservation is a hold. A dash means the server did not return a value. A zero is a reported zero. Cached input and reasoning output are already included in their respective totals.
- **Context and identifiers** includes a run ID, the admission trace ID and a Loki query when available. Use the query in Grafana Explore over the run’s time range to find worker traces. Overlapping approval waits are counted once when all intervals are available. Remaining time can include queuing and retries.
- **Was this helpful?** submits or replaces your rating on a terminal run if the deployment enables feedback. The optional negative reason comes from a fixed list.

**More actions → Export evaluation sample** saves the server's version 1 evaluation summary as JSON. It excludes conversation text, tool arguments and results, IDs, and personal feedback. Review the file before sharing. Treat identifiers and queries copied separately as private.

## Optional client timings

Deployment administrators control sampling with `observability.runDiagnostics.clientSampleRate` (default `0`) and feedback with `observability.runDiagnostics.feedbackEnabled`. The client caches the authenticated capability response per backend and sign-in. On incompatible servers or failed discovery these controls stay off. Normal chat does not wait for the response.

For sampled turns the Windows app uses monotonic local time. Measurements are best effort and can be absent when a view is hidden, a session changes or a signal cannot be observed.

| Stage | Windows measurement |
| --- | --- |
| `first_activity` | Send to the first matching visible run activity, including status or typing |
| `first_text` | Send to visible assistant answer layout |
| `approval_visible` | Receipt of an actionable approval to visible form layout |
| `approval_resume` | Decision submission to the first confirmed resumption, completion or distinct approval request, including recovered state. Paused runs, unacknowledged submissions and duplicate prompts do not signal resumption. |
| `caught_up` | Reconnection start to the stream reporting recovery |
| `final_render` | Send to the terminal reply's visible layout |
| `voice_playback` | First PCM queue to the first observed playback-counter advance in a live session. This includes the reporting interval. Room audio without this local counter is excluded. |

Reports contain the platform, stage names and integer milliseconds. If the server also advertises `coverageEnabled`, the client counts sampled stages that started, stages discarded before a usable measurement and completed measurements dropped when the queue was full. The server counts timings it actually receives. Unsampled turns send no counts.

Each background batch holds up to 24 timings and 21 grouped counts. A stage can start in one batch and finish in another. The app schedules delivery after two seconds and never retries or persists a batch. Network failures, a session change or closing the app can lose unsent data. These counts describe measurement coverage and cannot prove that every timing was delivered.

Reports carry no conversation or run IDs, user content, media or tool details. These measurements describe client experience and should not be used for billing.
