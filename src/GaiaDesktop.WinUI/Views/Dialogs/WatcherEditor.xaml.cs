using Gaia.Sdk.Core;
using Gaia.Sdk.Watchers;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System;
using System.Text.Json.Nodes;
using System.Linq;
using System.Text.Json;

namespace GaiaDesktop.WinUI.Views.Dialogs;

public sealed partial class WatcherEditor : ContentDialog
{
    private readonly Watcher? original;
    private readonly Watcher? seed;

    private readonly Func<JsonObject, Task> save;
    private bool saving;

    public WatcherEditor(Watcher? item, bool watchAgain, Func<JsonObject, Task> save)
    {
        this.save = save;
        original = watchAgain ? null : item;
        seed = item;
        InitializeComponent();
        if (watchAgain)
            Title = "Watch again";
        else if (item is null)
            Title = "New watcher";
        else
            Title = "Edit watcher";
        if (watchAgain)
        {
            PrimaryButtonText = "Create watcher";
            CompletedNotice.Text = "The new watcher starts with a quiet baseline. The original keeps its history.";
        }
        CompletedNotice.Visibility = item?.Status == "completed" ? Visibility.Visible : Visibility.Collapsed;
        WatcherName.Text = item?.Name ?? "";
        Instruction.Text = item?.Instruction ?? "";
        Kind.SelectedIndex = item?.Observe["kind"]?.ToString() == "device_event" ? 1 : 0;

        Arguments.Text = item?.Observe["arguments"]?.ToJsonString() ?? "{}";

        StreamKey.Text = item?.Observe["streamKey"]?.ToString() ?? "";
        Cadence.Text = item is null ? "300" : item.Schedule?["intervalSeconds"]?.ToString() ?? "";
        Ongoing.IsChecked = item?.Repeat != "once";
        Behavior.SelectedIndex = item?.MatchBehavior switch { "transition" => 1, "new_match" => 2, _ => 0 };
        Baseline.IsChecked = watchAgain || item?.FirstCheck == "baseline";
        Baseline.IsEnabled = !watchAgain;
        Behavior.SelectionChanged += (_, _) => Baseline.IsChecked = watchAgain || Behavior.SelectedIndex > 0;
        FollowUp.IsChecked = item?.OnMatch == "run";
        Conversation.Text = item?.ConversationId ?? "";
        Conversation.IsReadOnly = original is not null;
        Lookups.Text = string.Join(", ", item?.LookupTools ?? []);
        Actions.Text = string.Join(", ", item?.ActionTools ?? []);
        Cooldown.Text = (item?.CooldownSeconds ?? 0).ToString(System.Globalization.CultureInfo.InvariantCulture);
        Calendar.Text = item?.Schedule?["recurrenceRule"]?.ToString() ?? "";
        Zone.Text = item?.Schedule?["timezone"]?.ToString() ?? "UTC";
        Comparison.Text = item?.Comparison?.ToJsonString() ?? "";
        ModelName.Text = item?.Model ?? "";
        Closing += (_, args) => args.Cancel = saving;
        Opened += async (_, _) => await LoadSourceCatalogAsync();
    }

    private void KindChanged(object sender, SelectionChangedEventArgs args)
    {
        if (Source is null) return;
        var isEvent = Kind.SelectedIndex == 1;
        Source.Visibility = isEvent ? Visibility.Visible : Visibility.Collapsed;
        FunctionSearch.Visibility = isEvent ? Visibility.Collapsed : Visibility.Visible;
        Source.PlaceholderText = isEvent ? "Choose an event" : "Choose a function";
        Device.Visibility = StreamKey.Visibility = isEvent ? Visibility.Visible : Visibility.Collapsed;
        if (catalogStarted)
        {
            StreamKey.Text = "";
            Cadence.Text = isEvent ? "" : "300";
            Arguments.Text = "{}";
            RefreshSources("");
        }
        Cadence.Header = isEvent ? "Window in seconds (empty for each event)" : "Check interval in seconds";
    }

    private void AddMatchSettings(JsonObject patch)
    {
        var behavior = (string)((ComboBoxItem)Behavior.SelectedItem).Tag;
        if (behavior != (original?.MatchBehavior ?? "condition")) patch["matchBehavior"] = behavior;
        var first = Baseline.IsChecked ?? false ? "baseline" : "evaluate";
        if (first != (original?.FirstCheck ?? "evaluate") || patch.ContainsKey("matchBehavior")) patch["firstCheck"] = first;
        var followUp = FollowUp.IsChecked ?? false;
        if (followUp != (original?.OnMatch == "run")) patch["onMatch"] = followUp ? "run" : "notify";
        if (original is null && !string.IsNullOrWhiteSpace(Conversation.Text)) patch["conversationId"] = Conversation.Text.Trim();
        if (!int.TryParse(Cooldown.Text, out var cooldown) || cooldown < 0) throw new FormatException("Enter a non-negative cooldown in seconds.");
        if (cooldown != (original?.CooldownSeconds ?? 0)) patch["cooldownSeconds"] = cooldown;
        AddModelAndComparison(patch);
        SetFunctions(patch, "lookupTools", Lookups.Text, original?.LookupTools);
        SetFunctions(patch, "actionTools", followUp ? Actions.Text : "", original?.ActionTools);
    }

    private void AddModelAndComparison(JsonObject patch)
    {
        if (!string.IsNullOrEmpty(original?.Model) && string.IsNullOrWhiteSpace(ModelName.Text))
            throw new FormatException("Enter a model ID to replace the existing override.");
        if (ModelName.Text.Trim() is { Length: > 0 } model && original?.Model != model) patch["model"] = model;
        var comparison = string.IsNullOrWhiteSpace(Comparison.Text) ? null :
            JsonNode.Parse(Comparison.Text) as JsonObject ?? throw new FormatException("Enter a comparison object.");
        if (!JsonNode.DeepEquals(original?.Comparison, comparison)) patch["comparison"] = comparison;
    }

    private static void SetFunctions(JsonObject patch, string key, string value, string[]? previous)
    {
        var names = value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct().ToArray();
        if (!names.SequenceEqual(previous ?? [])) patch[key] = JsonSerializer.SerializeToNode(names);
    }

    private async void SaveClick(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        args.Cancel = true;
        if (saving) return;

        var deferral = args.GetDeferral();
        saving = true;
        Fields.IsEnabled = IsPrimaryButtonEnabled = false;
        Validation.Text = "";
        try
        {
            await save(ReadFields());
            args.Cancel = false;
        }
        catch (Exception error)
        {
            Validation.Text = error switch
            {
                FormatException => error.Message,
                JsonException => "Enter a valid JSON object.",
                GaiaApiException api when (int)api.StatusCode is >= 400 and < 500 && api.Uncertain != true => api.Message,
                _ => "Couldn’t confirm the save. Refresh Watchers before trying again."
            };
            Validation.StartBringIntoView();
        }
        finally
        {
            saving = false;
            Fields.IsEnabled = IsPrimaryButtonEnabled = true;
            deferral.Complete();
        }
    }

    private JsonObject ReadFields()
    {
        if (string.IsNullOrWhiteSpace(Instruction.Text) || string.IsNullOrWhiteSpace(Kind.SelectedIndex == 1 ? Choice(Source) : FunctionSearch.Text))
            throw new FormatException("Enter the condition and an observation source.");

        var isEvent = Kind.SelectedIndex == 1;
        var observation = ReadObservation(isEvent);

        var before = original?.Observe.DeepClone().AsObject();
        before?.Remove("toolId");
        var patch = new JsonObject();
        if (!JsonNode.DeepEquals(before, observation)) patch["observe"] = observation;
        if (!string.IsNullOrEmpty(original?.Name) && string.IsNullOrWhiteSpace(WatcherName.Text))
            throw new FormatException("Enter a name to replace the current watcher name.");
        if (WatcherName.Text.Trim() is { Length: > 0 } name && original?.Name != name) patch["name"] = name;
        if (original?.Instruction != Instruction.Text.Trim()) patch["instruction"] = Instruction.Text.Trim();
        var repeat = Ongoing.IsChecked ?? false ? "ongoing" : "once";
        if (original?.Repeat != repeat) patch["repeat"] = repeat;

        AddSchedule(patch, observation, isEvent);
        AddMatchSettings(patch);
        return patch;
    }

    private JsonObject ReadObservation(bool isEvent)
    {
        var observation = new JsonObject { ["kind"] = isEvent ? "device_event" : "tool" };
        if (isEvent)
        {
            if (string.IsNullOrWhiteSpace(Choice(Device))) throw new FormatException("Enter a device ID.");
            observation["deviceId"] = Choice(Device);
            observation["eventType"] = Choice(Source);
            if (!string.IsNullOrWhiteSpace(StreamKey.Text)) observation["streamKey"] = StreamKey.Text.Trim();
        }
        else
        {
            if (FunctionSearch.Text.Trim() != selectedName)
            {
                if (functions.Any(f => f.Name == FunctionSearch.Text.Trim())) SetFunction(FunctionSearch.Text.Trim(), preserveArguments: true);
                else throw new FormatException("Choose a function from the catalog.");
            }
            observation["function"] = selectedName;
            observation["arguments"] = ReadArguments();
        }
        return observation;
    }

    private void AddSchedule(JsonObject patch, JsonObject observation, bool isEvent)
    {
        if (!string.IsNullOrWhiteSpace(Calendar.Text))
        {
            var schedule = new JsonObject { ["recurrenceRule"] = Calendar.Text.Trim(), ["timezone"] = Zone.Text.Trim() };
            if (!JsonNode.DeepEquals(original?.Schedule, schedule)) patch["schedule"] = schedule;
        }
        else if (original is null || original.Schedule?["recurrenceRule"] is not null || Cadence.Text != (original.Schedule?["intervalSeconds"]?.ToString() ?? "") ||
            original.Observe["kind"]?.ToString() != observation["kind"]?.ToString())
        {
            if (int.TryParse(Cadence.Text, out var seconds) && seconds > 0)
                patch["schedule"] = new JsonObject { ["intervalSeconds"] = seconds };
            else if (isEvent && string.IsNullOrWhiteSpace(Cadence.Text))
            {
                if (original?.Schedule is not null) patch["schedule"] = null;
            }
            else throw new FormatException("Enter a positive interval in seconds.");
        }
    }
}
