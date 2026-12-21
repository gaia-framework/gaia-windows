# Inspect a chat run on Windows

Choose **Inspect run** below an assistant message, from its context menu or on a run status row. When status rows are enabled, an unsuccessful run with a visible user turn can still be inspected without a saved assistant reply. The button appears when the server advertises inspection and the run is identifiable.

The inspector opens beside wide chats. Drag the divider or focus it and press the arrow keys to adjust its width. In smaller windows the inspector uses the chat area. Choose **Close** or press **Esc** to return. **Refresh** fetches a new snapshot. There is no polling for inspection details.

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

Reports contain the platform, stage names and integer milliseconds. They carry no conversation or run IDs, user content, media or tool details. Batches are capped at 24 samples and sent in the background after a short delay. Dropped samples are never retried or persisted. These measurements describe client experience and should not be used for billing.
