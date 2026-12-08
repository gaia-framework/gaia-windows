# Workflows

Open **Groups → Create group** in the designer, enter a name, and select the steps to include. Search by step name or ID. Selections carry across searches. Use **Groups → Edit group** to rename it, change its members, or choose **Ungroup steps**. Save the draft to share the change across clients. Grouping changes how the canvas displays the steps. The executable graph keeps the same connections.

In execution history, **Open originating Watcher check** opens the check that admitted the execution, including for archived workflows. When an older per-item delivery has no recorded check ID, **Open originating Watcher** opens recent history and explains the missing link.

The **Designer** opens inline and can expand to fill the page. Select a card to inspect it. To connect steps, choose an outcome and then its destination. Drag the card’s handle or focus the card and use the arrow keys to reposition it. Right-drag the canvas to pan at any zoom. **Auto arrange** lays the graph out from its entry. **Fit** centers all visible steps. **Step outline and graph definition** provides keyboard-accessible editing. Unknown definitions remain available for inspection.

On large graphs, **Fit** shows the full route map. Click a step in the overview to center its full-size card. **Find step** searches all labels and step IDs, including steps outside the viewport. **100%** centers the current selection at actual size. Panning and zooming change the view without changing the saved layout.

To measure desktop responsiveness, open a published example in the expanded designer and run `scripts/workflows/Measure-DesignerLatency.ps1 -ProcessId <pid> -WorkflowName '<exact name>' -IncludePan`. Keep that window visible during the physical drag. The script samples UI-thread message latency while invoking Fit, 100% and both zoom commands, and reports the sample count, latency percentiles, CPU time and working set.

Tool arguments offer literal, execution-input and upstream-result mappings. The selected tool’s schema provides available fields and allowed values. The tool’s account source determines which connected resources the account picker can show. **Connected resources** stores the draft’s symbolic account and device slot assignments with its revision. The selected published version determines which definition a run or binding uses.

Subworkflow and ForEach steps can search active, published workflows in the same project and choose a version. Each parallel branch has its own workflow, version and input mapping. **Versions** shows which version is published. Use **Publish first version** to review, save and validate a draft before its first run. Select a published version to inspect its steps, compare its graph and resource slots with the draft or restore an editable copy. Restoring opens the designer with unsaved changes.

The execution timeline shows the mapped inputs, reviewed arguments, operation target and receipt where GAIA provides them. You can inspect parent, child and original executions and load more results. Uncertain operations require evidence before recording an outcome. Explicit repeats require confirmation of duplicate risk. Running a published execution again creates a new execution with its own history.

Select **Workflows** in the navigation pane to create or open a draft. Type a name in **Search workflows** to see matching definitions. Choose a result to open it or press Enter to filter **Saved workflows**. **Load more workflows** adds the next page for that search. Insert configured steps before a destination, add output steps for alternate results and select a connection to change its destination. The graph editor supports the full definition, including expressions and schemas. **Validate and publish** creates a version that existing executions can continue using.

The library opens on **Active**. Use **Archived** or **All** to include archived definitions. Changing the status searches from the first page with the current name filter. **Archive workflow** asks you to confirm the saved revision. Archiving is permanent. You can still inspect the graph and execution history and export the saved draft or a published version as a template.

Choose a published version, runtime and input under **Run**. A new execution opens in **History**. Select an execution and a step to review a pending decision or exact tool approval, open the originating agent conversation or view a completed step’s details. A step with an uncertain external outcome can be resolved after you enter the evidence for the verified outcome.

**Triggers** connects a published version to a Watcher, schedule, device, webhook or signed GitHub pull-request event. For a GitHub trigger, choose a connected installation and then a repository available through that installation. **Workflow templates** exports published definitions to JSON and imports them as new private drafts. Import prompts for every declared slot.
