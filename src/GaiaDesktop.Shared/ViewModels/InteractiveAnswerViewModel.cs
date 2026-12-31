using CommunityToolkit.Mvvm.ComponentModel;
using Gaia.Sdk.Contracts.Dto.Chat;
using Gaia.Sdk.Core;
using GaiaDesktop.Shared.Models.Chat.Interactive;
using System.Net;

namespace GaiaDesktop.Shared.ViewModels;

public sealed record AnswerPart(string Invocation, AnswerDocument Document);

public sealed class InteractiveAnswerViewModel : ObservableObject
{
    private const string SavingLabel = "Saving…";

    private readonly Dictionary<string, string> inputs = new(StringComparer.Ordinal);
    private readonly Dictionary<string, AnswerState> remote = new(StringComparer.Ordinal);
    private Func<IAnswerStateClient>? client;
    private int edits;
    private bool writing;
    private string status = "";
    private InteractiveAnswerViewModel? newer;

    public required string Conversation { get; init; }
    public required string Message { get; init; }
    public AnswerDocument? Document { get; private set; }
    public string Fallback { get; private init; } = "";
    public List<AnswerPart> Parts { get; } = [];
    public IReadOnlyDictionary<string, string> Inputs => inputs;
    public bool HasChoices => Document?.Nodes.Any(node => node.Choice && inputs.ContainsKey(node.Id)) == true;

    public string Status
    {
        get => status;
        private set => SetProperty(ref status, value);
    }

    public InteractiveAnswerViewModel? Previous { get; private set; }

    public InteractiveAnswerViewModel? Newer
    {
        get => newer;
        private set => SetProperty(ref newer, value);
    }

    public static List<InteractiveAnswerViewModel> Build(IEnumerable<MessageContentItem> content, string conversation,
        string message, IReadOnlyList<InteractiveAnswerViewModel>? existing = null)
    {
        int calls = 0, nodes = 0, items = 0, bytes = 0;
        var result = new List<InteractiveAnswerViewModel>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        InteractiveAnswerViewModel? group = null;
        foreach (var item in content)
        {
            if (!AnswerDocument.Completed(item) || item.PendingApproval != null)
            {
                group = null;
                continue;
            }

            if (++calls > 4)
            {
                result.Add(new() { Conversation = conversation, Message = message, Fallback = "Additional interactive results omitted." });
                break;
            }

            var doc = AnswerDocument.Parse(item);
            if (doc == null || item.ToolInvocationId is not { Length: > 0 } id || !seen.Add(id))
            {
                result.Add(new() { Conversation = conversation, Message = message, Fallback = "Interactive result unavailable." });
                group = null;
                continue;
            }

            nodes += doc.Nodes.Length;
            items += doc.ItemCount;
            bytes += doc.Bytes;
            if (nodes > 64 || items > 160 || bytes > 32768)
            {
                result.Add(new() { Conversation = conversation, Message = message, Fallback = "Additional interactive results omitted." });
                break;
            }

            if (group?.Document?.Append(doc) is { } combined) group.Document = combined;
            else
            {
                group = new() { Conversation = conversation, Message = message, Document = doc };
                result.Add(group);
            }

            group.AddPart(id, doc, existing);
        }

        ReuseControls(result, existing);
        return result;
    }

    private void AddPart(string id, AnswerDocument doc, IReadOnlyList<InteractiveAnswerViewModel>? existing)
    {
        Parts.Add(new(id, doc));
        var old = existing?.FirstOrDefault(g => g.Conversation == Conversation &&
            (g.Message == Message || g.Message.Length == 0) && g.Parts.Any(p => p.Invocation == id));
        if (old == null) return;
        var previous = old.Parts.First(p => p.Invocation == id).Document.Nodes;
        foreach (var node in doc.Nodes)
        {
            // Live results can be replaced by the authoritative replay. A free text
            // input must never become a savable choice because an id was reused.
            if (old.inputs.TryGetValue(node.Id, out var edit) && previous.Any(prior => SameNode(prior, node)))
                inputs[node.Id] = edit;
        }
    }

    private static void ReuseControls(List<InteractiveAnswerViewModel> result,
        IReadOnlyList<InteractiveAnswerViewModel>? existing)
    {
        // An equivalent replay or a trailing text block must leave focus, the active
        // tab, unsent drafts and any pending state write on the existing controls.
        if (existing != null)
        {
            for (int index = 0; index < Math.Min(existing.Count, result.Count); index++)
                if (existing[index].SameAnswer(result[index])) result[index] = existing[index];
        }
    }

    private bool SameAnswer(InteractiveAnswerViewModel next) =>
        Conversation == next.Conversation && Message == next.Message && Fallback == next.Fallback &&
        Parts.Count == next.Parts.Count && Parts.Zip(next.Parts).All(pair =>
            pair.First.Invocation == pair.Second.Invocation && SameDocument(pair.First.Document, pair.Second.Document));

    private static bool SameDocument(AnswerDocument prior, AnswerDocument next) =>
        prior.Version == next.Version && prior.Title == next.Title && prior.Revises == next.Revises &&
        prior.Nodes.Length == next.Nodes.Length && prior.Nodes.Zip(next.Nodes).All(pair => SameNode(pair.First, pair.Second));

    private static bool SameNode(AnswerNode prior, AnswerNode node) =>
        prior.Id == node.Id && prior.Kind == node.Kind && prior.Parent == node.Parent && prior.Label == node.Label &&
        prior.Value == node.Value && prior.Items.SequenceEqual(node.Items);

    public static void Link(IEnumerable<ChatMessageViewModel> messages)
    {
        InteractiveAnswerViewModel? last = null;
        var links = new Dictionary<InteractiveAnswerViewModel, InteractiveAnswerViewModel>();
        foreach (var message in messages)
        {
            var before = last;
            foreach (var answer in message.Answers.Where(a => a.Document != null))
            {
                answer.Previous = null;
                if (before != null && before.Conversation == answer.Conversation &&
                    answer.Document!.Revises && links.TryAdd(before, answer)) answer.Previous = before;
                last = answer;
            }
        }

        foreach (var answer in messages.SelectMany(m => m.Answers))
            answer.Newer = links.GetValueOrDefault(answer);
    }

    private IEnumerable<AnswerPart> SavedParts => Parts.Where(part => part.Document.Nodes.Any(n => n.Choice));
    private AnswerKey Key(AnswerPart part) => new(Conversation, Message, part.Invocation);

    public async Task LoadAsync(Func<IAnswerStateClient> state)
    {
        if (Message.Length == 0 || Conversation.Length == 0 || !SavedParts.Any() || Status != "") return;
        Status = "Loading choices…";
        client = state;
        try
        {
            foreach (var part in SavedParts)
                remote[part.Invocation] = await state().GetAsync(Key(part));

            var prior = await LoadPriorChoicesAsync(state);
            _ = state();
            RestoreChoices(prior);
            OnPropertyChanged(nameof(Inputs));
        }
        catch
        {
            remote.Clear();
            Status = "Couldn’t load choices.";
            return;
        }

        await FlushAsync();
    }

    private async Task<Dictionary<string, (AnswerNode Node, string Value)>> LoadPriorChoicesAsync(Func<IAnswerStateClient> state)
    {
        var prior = new Dictionary<string, (AnswerNode Node, string Value)>(StringComparer.Ordinal);
        if (Previous is { Message.Length: > 0 } previous && remote.Values.Any(row => row.Revision == 0))
        {
            foreach (var old in previous.SavedParts)
            {
                var saved = await state().GetAsync(previous.Key(old));
                foreach (var node in old.Document.Nodes)
                    if (AnswerChoices.Decode(node, saved.Values.GetValueOrDefault(node.Id)) is { } value)
                        prior[node.Id] = (node, value);
            }
        }
        return prior;
    }

    private void RestoreChoices(Dictionary<string, (AnswerNode Node, string Value)> prior)
    {
        foreach (var part in SavedParts)
        {
            var row = remote[part.Invocation];
            foreach (var node in part.Document.Nodes.Where(n => n.Choice))
            {
                var value = row.Revision == 0 && prior.TryGetValue(node.Id, out var old)
                    ? AnswerChoices.Carry(old.Node, node, old.Value)
                    : AnswerChoices.Decode(node, row.Values.GetValueOrDefault(node.Id));
                if (value != null) inputs.TryAdd(node.Id, value);
            }
        }
    }

    public void Change(string id, string value)
    {
        if (Document?.Nodes.FirstOrDefault(n => n.Id == id) is not { } node) return;
        inputs[id] = value[..Math.Min(180, value.Length)];
        OnPropertyChanged(nameof(Inputs));
        if (node.Choice && Status is "Saved" or SavingLabel or "Save choices privately")
            _ = ScheduleAsync(++edits);
    }

    private async Task ScheduleAsync(int change)
    {
        Status = SavingLabel;
        await Task.Delay(220);
        if (change == edits && Status == SavingLabel) await FlushAsync();
    }

    public async Task RetryAsync()
    {
        if (client == null || writing) return;
        if (Status == "Couldn’t save choices.")
        {
            await FlushAsync();
            return;
        }

        if (Status == "Choices changed elsewhere.") ClearChoices();
        Status = "";
        await LoadAsync(client);
    }

    private void ClearChoices()
    {
        foreach (var node in Parts.SelectMany(p => p.Document.Nodes).Where(n => n.Choice))
            inputs.Remove(node.Id);
        OnPropertyChanged(nameof(Inputs));
    }

    public void Reset()
    {
        if (Status is not ("Saved" or "Save choices privately" or SavingLabel)) return;
        ClearChoices();
        _ = ScheduleAsync(++edits);
    }

    private async Task FlushAsync()
    {
        if (writing || client == null) return;
        writing = true;
        try
        {
            int snapshot;
            do
            {
                snapshot = edits;
                foreach (var part in SavedParts)
                {
                    var row = remote[part.Invocation];
                    var next = AnswerChoices.Encode(part.Document.Nodes, inputs);
                    if (next.Count == row.Values.Count && next.All(pair => row.Values.GetValueOrDefault(pair.Key) == pair.Value)) continue;
                    Status = SavingLabel;
                    remote[part.Invocation] = await client().PutAsync(Key(part), new(row.Revision, next));
                }
            }
            while (snapshot != edits);
            Status = remote.Values.Any(row => row.Revision > 0) ? "Saved" : "Save choices privately";
        }
        catch (GaiaApiException error) when (error.StatusCode == HttpStatusCode.Conflict)
        {
            Status = "Choices changed elsewhere.";
        }
        catch
        {
            Status = "Couldn’t save choices.";
        }
        finally
        {
            writing = false;
        }
    }
}
