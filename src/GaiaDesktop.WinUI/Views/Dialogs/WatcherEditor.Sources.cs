using Gaia.Sdk.Contracts.Models.ConnectedDevices;
using Gaia.Sdk.Contracts.Models.Tools;
using Gaia.Sdk.Tools;
using GaiaDesktop.Shared.Services.ConnectedDevices;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;

namespace GaiaDesktop.WinUI.Views.Dialogs;

public sealed partial class WatcherEditor
{
    private const string BooleanType = "boolean";

    private IReadOnlyList<FunctionToolSchema> functions = [];
    private IReadOnlyList<ConnectedDevice> devices = [];
    private bool catalogStarted;
    private string selectedName = "";
    private bool populating;
    private string? toolError;
    private string? deviceError;
    private readonly Dictionary<string, Func<string>> fieldValues = new();

    private static string Choice(ComboBox box) => (box.SelectedItem as ComboBoxItem)?.Tag as string ?? "";

    private static void Populate(ComboBox box, IEnumerable<(string Id, string Label)> choices, string selected)
    {
        box.Items.Clear();
        foreach (var (id, label) in choices)
        {
            var item = new ComboBoxItem { Tag = id, Content = label };
            box.Items.Add(item);
            if (id == selected) box.SelectedItem = item;
        }
        if (selected.Length > 0 && box.SelectedItem is null)
        {
            var saved = new ComboBoxItem { Tag = selected, Content = selected };
            box.Items.Add(saved);
            box.SelectedItem = saved;
        }
    }

    private async Task LoadSourceCatalogAsync()
    {
        var services = App.Current.ServiceHost.Services;
        async Task LoadTools()
        {
            try
            {
                var catalog = await services.GetRequiredService<IToolsClient>().ListToolsAsync();
                functions = catalog?.Tools.Where(group => group.Provider == "gaia-framework")
                    .SelectMany(group => group.Functions).OrderBy(fn => fn.Name).ToList() ?? [];
            }
            catch (Exception) { toolError = "Couldn’t load functions. Reopen the editor to retry."; }
        }

        async Task LoadDevices()
        {
            try { devices = await services.GetRequiredService<IConnectedDevicesService>().ListDevicesAsync(); }
            catch (Exception) { deviceError = "Couldn’t load devices. Reopen the editor to retry."; }
        }

        await Task.WhenAll(LoadTools(), LoadDevices());
        populating = true;
        Populate(Device, devices.Where(d => d.Status != "revoked").Select(d => (d.Id, d.Label ?? d.DeviceName ?? d.Id)),
            seed?.Observe["deviceId"]?.ToString() ?? "");
        populating = false;
        catalogStarted = true;
        RefreshSources((seed?.Observe[Kind.SelectedIndex == 1 ? "eventType" : "function"])?.ToString() ?? "");
    }

    private void DeviceChanged(object sender, SelectionChangedEventArgs args)
    {
        if (populating || !catalogStarted || Kind.SelectedIndex != 1) return;
        StreamKey.Text = "";
        RefreshSources("");
    }

    private void RefreshSources(string selected)
    {
        var isEvent = Kind.SelectedIndex == 1;
        populating = true;
        if (isEvent)
        {
            var device = devices.FirstOrDefault(d => d.Id == Choice(Device));
            var descriptors = device?.LatestConnection?.EventDescriptors ?? device?.EventDescriptors ?? [];
            var names = device?.LatestConnection?.SupportedEvents ?? device?.SupportedEvents ?? [];
            Populate(Source, names.Concat(descriptors.Select(d => d.Event)).Distinct().OrderBy(n => n)
                .Select(name => (name, descriptors.FirstOrDefault(d => d.Event == name)?.Label ?? name)), selected);
        }
        else
        {
            selectedName = selected;
            FunctionSearch.Text = selected;
            FunctionSearch.ItemsSource = functions;
        }
        populating = false;
        ShowFields();
    }

    private FunctionToolSchema? SelectedFunction => functions.FirstOrDefault(fn => fn.Name == selectedName);

    private void FunctionFocused(object sender, RoutedEventArgs args)
    {
        if (catalogStarted && FunctionSearch.Text.Length == 0) FunctionSearch.IsSuggestionListOpen = true;
    }

    private void FunctionSearchChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        if (args.Reason != AutoSuggestionBoxTextChangeReason.UserInput) return;
        var query = sender.Text.Trim();
        sender.ItemsSource = functions.Where(f => f.Name.Contains(query, StringComparison.OrdinalIgnoreCase)
            || f.Description?.Contains(query, StringComparison.OrdinalIgnoreCase) == true).ToList();
        sender.IsSuggestionListOpen = true;
    }

    private void FunctionChosen(AutoSuggestBox sender, AutoSuggestBoxSuggestionChosenEventArgs args)
    {
        if (args.SelectedItem is FunctionToolSchema function) SetFunction(function.Name);
    }

    private void FunctionSubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
    {
        if (args.ChosenSuggestion is FunctionToolSchema function) SetFunction(function.Name);
        else if (functions.Any(f => f.Name == args.QueryText.Trim())) SetFunction(args.QueryText.Trim());
    }

    private void SetFunction(string name, bool preserveArguments = false)
    {
        if (selectedName == name) return;
        selectedName = FunctionSearch.Text = name;
        if (!preserveArguments) Arguments.Text = "{}";
        Raw.IsChecked = false;
        ShowFields();
    }

    private void SourceChanged(object sender, SelectionChangedEventArgs args)
    {
        if (populating || !catalogStarted) return;
        Arguments.Text = "{}";
        StreamKey.Text = "";
        Raw.IsChecked = false;
        ShowFields();
    }

    private void ShowFields()
    {
        fieldValues.Clear();
        ArgumentFields.Children.Clear();
        var isEvent = Kind.SelectedIndex == 1;
        var fn = isEvent ? null : SelectedFunction;
        SourceHelp.Text = isEvent ? deviceError ?? "" : toolError ?? fn?.Description ?? "";
        SourceHelp.Visibility = SourceHelp.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        var schema = fn?.Parameters;
        var values = ParseArguments(Arguments.Text);
        if (!isEvent && values is null) Validation.Text = "Enter a JSON object for function arguments.";
        var simple = SupportsFields(schema, values);
        Raw.Visibility = simple ? Visibility.Visible : Visibility.Collapsed;
        var fields = simple && !(Raw.IsChecked ?? false);
        Arguments.Visibility = !isEvent && !fields ? Visibility.Visible : Visibility.Collapsed;
        ArgumentFields.Visibility = fields ? Visibility.Visible : Visibility.Collapsed;
        InsertRequired.Visibility = !isEvent && !fields && schema?.Required.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (!fields || schema is null || values is null) return;

        PopulateFields(schema, values);
    }

    private static JsonObject? ParseArguments(string text)
    {
        try
        {
            return JsonNode.Parse(text) as JsonObject;
        }
        catch (JsonException)
        {
            // Keep the raw draft editable while its JSON is incomplete.
            return null;
        }
    }

    private static bool SupportsFields(FunctionToolParameters? schema, JsonObject? values) =>
        schema?.Properties.Count > 0 && schema.Properties.All(p =>
            p.Value.Type is "string" or "integer" or "number" or BooleanType) && values is not null
            && values.All(p => schema.Properties.ContainsKey(p.Key) && p.Value is JsonValue && p.Value.ToString().Length > 0);

    private void PopulateFields(FunctionToolParameters schema, JsonObject values)
    {
        foreach (var (key, field) in schema.Properties)
        {
            var header = key + (schema.Required.Contains(key) ? " (required)" : " (optional)");
            var current = values[key]?.ToString() ?? "";
            var options = field.Type == BooleanType ? new List<string> { "true", "false" } : field.Enum;
            if (options?.Count > 0)
            {
                var picker = new ComboBox { Header = header, HorizontalAlignment = HorizontalAlignment.Stretch };
                Populate(picker, new[] { ("", "Choose a value") }.Concat(options.Select(v => (v, v))), field.Type == BooleanType ? current.ToLowerInvariant() : current);
                ArgumentFields.Children.Add(picker);
                fieldValues[key] = () => Choice(picker);
            }
            else
            {
                var input = new TextBox { Header = header, Text = current, PlaceholderText = field.Type };
                ArgumentFields.Children.Add(input);
                fieldValues[key] = () => input.Text;
            }
            if (!string.IsNullOrEmpty(field.Description))
                ArgumentFields.Children.Add(new TextBlock { Text = field.Description, TextWrapping = TextWrapping.Wrap });
        }
    }

    private JsonObject ReadArguments(bool validate = true)
    {
        var schema = SelectedFunction?.Parameters;
        var result = ArgumentFields.Visibility == Visibility.Visible && schema is not null
            ? ReadArgumentFields(schema)
            : JsonNode.Parse(Arguments.Text) as JsonObject ?? throw new FormatException("Enter a JSON object for function arguments.");

        if (validate && schema is not null)
            ValidateArguments(schema, result);

        return result;
    }

    private JsonObject ReadArgumentFields(FunctionToolParameters schema)
    {
        var result = new JsonObject();
        foreach (var (key, read) in fieldValues)
        {
            var value = read();
            if (value.Length == 0)
                continue;

            var type = schema.Properties[key].Type;
            try
            {
                result[key] = type == "string" ? JsonValue.Create(value) : JsonNode.Parse(value);
            }
            catch (JsonException)
            {
                throw new FormatException($"Enter a valid {type} for {key}.");
            }
        }

        return result;
    }

    private static void ValidateArguments(FunctionToolParameters schema, JsonObject result)
    {
        if (schema.Required.FirstOrDefault(key => !result.ContainsKey(key)) is string missing)
            throw new FormatException($"Enter a value for {missing}.");

        foreach (var (key, value) in result)
        {
            if (!schema.Properties.TryGetValue(key, out var field))
                continue;

            var kind = value?.GetValueKind() ?? JsonValueKind.Null;
            var valid = field.Type switch
            {
                "string" => kind == JsonValueKind.String,
                BooleanType => kind is JsonValueKind.True or JsonValueKind.False,
                "number" => kind == JsonValueKind.Number,
                "integer" => kind == JsonValueKind.Number && decimal.TryParse(value!.ToJsonString(),
                    System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture,
                    out var number) && decimal.Truncate(number) == number,
                "array" => kind == JsonValueKind.Array,
                "object" => kind == JsonValueKind.Object,
                _ => true
            };
            if (!valid)
                throw new FormatException($"Enter a valid {field.Type} for {key}.");
        }
    }

    private void InsertRequiredClick(object sender, RoutedEventArgs args)
    {
        try
        {
            var values = ReadArguments(false);
            var required = SelectedFunction?.Parameters.Required ?? [];
            foreach (var key in required.Where(key => !values.ContainsKey(key)))
                values[key] = null;
            Arguments.Text = values.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
            Validation.Text = "";
        }
        catch (Exception e) when (e is FormatException or JsonException)
        {
            Validation.Text = "Enter a valid JSON object before inserting keys.";
        }
    }

    private void RawClick(object sender, RoutedEventArgs args)
    {
        try
        {
            Arguments.Text = ReadArguments(false).ToJsonString(new JsonSerializerOptions { WriteIndented = true });
            ShowFields();
            Validation.Text = "";
        }
        catch (Exception e) when (e is FormatException or JsonException)
        {
            Raw.IsChecked = ArgumentFields.Visibility != Visibility.Visible;
            Validation.Text = "Enter valid arguments before switching editors.";
        }
    }
}
