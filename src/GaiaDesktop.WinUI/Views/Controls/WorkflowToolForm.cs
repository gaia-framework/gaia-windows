using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Text.Json.Nodes;
using Gaia.Sdk.Workflows;
using GaiaDesktop.Shared.ViewModels.Pages;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GaiaDesktop.WinUI.Views.Controls;

public sealed class WorkflowToolForm : StackPanel
{
    private readonly JsonObject node;
    private readonly IReadOnlyList<WorkflowFunction> functions;
    private readonly IReadOnlyList<WorkflowValueSource> upstream;
    private readonly JsonObject? inputSchema;
    private readonly Func<string, Task<IReadOnlyList<WorkflowChoice>>> accounts;
    private readonly ComboBox function = new() { Header = "Function", HorizontalAlignment = HorizontalAlignment.Stretch, IsEditable = true };
    private readonly TextBox label = new() { Header = "Step label" };
    private readonly TextBox account = new() { Header = "Account or slot reference", PlaceholderText = "slot:review" };
    private readonly CheckBox approval = new() { Content = "Always require approval" };
    private readonly StackPanel fields = new() { Spacing = 8 };
    private readonly List<(string Key, WorkflowExpressionForm Field)> values = [];
    private string currentName;
    private JsonObject arguments;

    public WorkflowToolForm(JsonObject node, IReadOnlyList<WorkflowFunction> functions, IReadOnlyList<WorkflowValueSource> upstream,
        JsonObject? inputSchema, JsonObject bindings, Func<string, Task<IReadOnlyList<WorkflowChoice>>> accounts)
    {
        this.node = node;
        this.functions = functions;
        this.upstream = upstream;
        this.inputSchema = inputSchema;
        this.accounts = accounts;
        currentName = node["function"]?["name"]?.ToString() ?? "";
        arguments = (node["arguments"] as JsonObject)?.DeepClone().AsObject() ?? new();
        Spacing = 8;
        label.Text = node["label"]?.ToString() ?? "";
        account.Text = node["accountSlot"]?.ToString() ?? "";
        approval.IsChecked = node["requireApproval"]?.GetValue<bool>() == true;
        function.ItemsSource = functions.Select(f => f.Name).Append(currentName).Where(f => f.Length > 0).Distinct().OrderBy(f => f).ToList();
        function.SelectedItem = currentName;
        function.Text = currentName;
        Children.Add(label);
        Children.Add(function);
        Children.Add(account);
        WorkflowChoicePicker.AddSlots(this, bindings, "account", value => account.Text = value);
        Children.Add(approval);
        Children.Add(fields);
        function.SelectionChanged += (_, _) =>
        {
            if (function.SelectedItem is string name && name != currentName)
            {
                currentName = name;
                arguments = new();
                account.Text = "";
                Render();
            }
        };
        function.TextSubmitted += (_, args) =>
        {
            var name = args.Text.Trim();
            args.Handled = true;
            if (name.Length == 0) return;
            if (!function.Items.Contains(name))
                function.ItemsSource = functions.Select(item => item.Name).Append(name).Distinct().Order().ToList();
            function.SelectedItem = name;
            function.Text = name;
        };
        Render();
    }

    private void Render()
    {
        fields.Children.Clear();
        values.Clear();
        var descriptor = functions.FirstOrDefault(f => f.Name == currentName);
        if (descriptor?.AccountSource is { } source)
            fields.Children.Add(new WorkflowChoicePicker("Choose connected account", () => accounts(source), value => account.Text = value));
        if (descriptor?.Description is { Length: > 0 } description)
            fields.Children.Add(new TextBlock { Text = description, TextWrapping = TextWrapping.Wrap });
        if (descriptor?.ApprovalMode is { Length: > 0 } policy)
            fields.Children.Add(new TextBlock { Text = "Approval policy: " + policy });
        var properties = descriptor?.Parameters?["properties"] as JsonObject ?? new();
        var required = (descriptor?.Parameters?["required"] as JsonArray ?? []).Select(item => item?.ToString()).ToHashSet();
        foreach (var key in properties.Select(p => p.Key).Union(arguments.Select(p => p.Key)))
        {
            var editor = new WorkflowExpressionForm(key, properties[key] as JsonObject, arguments[key], upstream, required.Contains(key), inputSchema);
            values.Add((key, editor));
            fields.Children.Add(editor);
        }
        var custom = new TextBox { Header = "Additional argument", PlaceholderText = "Argument name" };
        var add = new Button { Content = "Add argument" };
        add.Click += (_, _) =>
        {
            var key = custom.Text.Trim();
            if (key.Length == 0 || values.Any(value => value.Key == key)) return;
            var editor = new WorkflowExpressionForm(key, null, null, upstream, true, inputSchema);
            values.Add((key, editor));
            fields.Children.Insert(fields.Children.IndexOf(custom), editor);
            custom.Text = "";
        };
        fields.Children.Add(custom);
        fields.Children.Add(add);
    }

    public void Commit()
    {
        var name = function.SelectedItem as string;
        if (string.IsNullOrEmpty(name)) throw new FormatException("Choose a registered function.");
        if (name != currentName || function.Text.Trim() != name)
            throw new FormatException("Press Enter to select the function before configuring its arguments.");
        var args = new JsonObject();
        foreach (var (key, editor) in values)
            if (editor.Value() is { } value) args[key] = value;
        node["function"] = new JsonObject { ["kind"] = "registered", ["name"] = name };
        node["arguments"] = args;
        if (string.IsNullOrWhiteSpace(account.Text)) node.Remove("accountSlot");
        else node["accountSlot"] = account.Text.Trim();
        node["label"] = label.Text;
        node["requireApproval"] = approval.IsChecked == true;
    }
}

public sealed class WorkflowExpressionForm : StackPanel
{
    private readonly string name;
    private readonly string type;
    private readonly CheckBox include;
    private readonly ComboBox mode = new() { Header = "Value source", ItemsSource = new[] { "Literal", "Execution input", "Prior step", "Expression JSON" } };
    private readonly ComboBox step;
    private readonly ComboBox typedPath = new() { Header = "Available fields" };
    private readonly IReadOnlyList<WorkflowValueSource> prior;
    private readonly JsonObject? inputSchema;
    private readonly TextBox path = new() { Header = "Field path", PlaceholderText = "customer.id" };
    private readonly TextBox literal = new();
    private readonly CheckBox boolean = new() { Content = "True" };
    private readonly ComboBox choices = new() { Header = "Allowed value" };
    private readonly TextBox advanced = new() { Header = "Expression JSON", AcceptsReturn = true, TextWrapping = TextWrapping.Wrap };
    private readonly List<JsonNode?> allowed;
    private readonly JsonNode? original;
    private bool edited;

    public WorkflowExpressionForm(string key, JsonObject? schema, JsonNode? value, IReadOnlyList<WorkflowValueSource> upstream, bool required, JsonObject? inputSchema)
    {
        name = key;
        original = value?.DeepClone();
        prior = upstream;
        this.inputSchema = inputSchema;
        type = schema?["type"]?.ToString() ?? "json";
        allowed = (schema?["enum"] as JsonArray ?? []).ToList();
        Spacing = 4;
        include = new CheckBox { Content = key + (required ? " (required)" : " (optional)"), IsChecked = required || value is not null, IsEnabled = !required };
        step = new ComboBox { Header = "Prior step", ItemsSource = upstream.Select(n => n.NodeId).ToArray(), SelectedItem = value?["nodeId"]?.ToString() };
        literal.Header = "Literal " + type;
        var supplied = value?["literal"];
        literal.Text = type == "string" ? supplied?.ToString() ?? "" : supplied?.ToJsonString() ?? "";
        boolean.IsChecked = supplied is JsonValue scalar && scalar.TryGetValue<bool>(out var flag) && flag;
        choices.ItemsSource = allowed.Select(item => item?.ToString() ?? "null").ToList();
        choices.SelectedIndex = allowed.FindIndex(item => JsonNode.DeepEquals(item, supplied));
        path.Text = WorkflowMappings.DisplayPath((value?["path"] as JsonArray ?? []).Select(item => item?.ToString() ?? "").ToArray());
        advanced.Text = value?.ToJsonString() ?? "{}";
        mode.SelectedIndex = value?["from"]?.ToString() switch { "input" => 1, "step" => 2, _ when value?["op"] is not null => 3, _ => 0 };
        Children.Add(include);
        if (schema?["description"]?.ToString() is { Length: > 0 } description)
            Children.Add(new TextBlock { Text = description, TextWrapping = TextWrapping.Wrap, Opacity = 0.8 });
        Children.Add(mode);
        Children.Add(literal);
        Children.Add(boolean);
        Children.Add(choices);
        Children.Add(step);
        Children.Add(typedPath);
        Children.Add(path);
        Children.Add(advanced);
        mode.SelectionChanged += SourceChanged;
        include.Checked += (_, _) => UpdateVisibility();
        include.Unchecked += (_, _) => UpdateVisibility();
        step.SelectionChanged += SourceChanged;
        typedPath.SelectionChanged += (_, _) => { if (typedPath.SelectedItem is string field) path.Text = field; };
        choices.SelectionChanged += (_, _) => edited = true;
        path.TextChanged += (_, _) => edited = true;
        literal.TextChanged += (_, _) => edited = true;
        advanced.TextChanged += (_, _) => edited = true;
        boolean.Click += (_, _) => edited = true;
        UpdateVisibility();
    }

    private void SourceChanged(object sender, SelectionChangedEventArgs args)
    {
        edited = true;
        UpdateVisibility();
    }

    private void UpdateVisibility()
    {
        var index = include.IsChecked == true ? mode.SelectedIndex : -1;
        var source = index == 1 ? inputSchema : prior.FirstOrDefault(n => n.NodeId == step.SelectedItem as string)?.Schema;
        var paths = WorkflowMappings.FieldPaths(source);
        typedPath.ItemsSource = paths;
        typedPath.Visibility = index is 1 or 2 && paths.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        mode.Visibility = index < 0 ? Visibility.Collapsed : Visibility.Visible;
        literal.Visibility = index == 0 && allowed.Count == 0 && type != "boolean" ? Visibility.Visible : Visibility.Collapsed;
        boolean.Visibility = index == 0 && allowed.Count == 0 && type == "boolean" ? Visibility.Visible : Visibility.Collapsed;
        choices.Visibility = index == 0 && allowed.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        step.Visibility = index == 2 ? Visibility.Visible : Visibility.Collapsed;
        path.Visibility = index is 1 or 2 ? Visibility.Visible : Visibility.Collapsed;
        advanced.Visibility = index == 3 ? Visibility.Visible : Visibility.Collapsed;
    }

    public JsonNode? Value()
    {
        if (include.IsChecked != true) return null;
        if (!edited && original is not null) return original.DeepClone();
        if (mode.SelectedIndex == 3) return JsonNode.Parse(advanced.Text) as JsonObject ?? throw new FormatException("Enter an expression object for " + name + ".");
        if (mode.SelectedIndex is 1 or 2)
        {
            var result = new JsonObject { ["from"] = mode.SelectedIndex == 1 ? "input" : "step" };
            if (mode.SelectedIndex == 2) result["nodeId"] = step.SelectedItem?.ToString() ?? throw new FormatException("Choose a prior step for " + name + ".");
            if (path.Text.Length > 0) result["path"] = new JsonArray(WorkflowMappings.ParsePath(path.Text).Select(segment => (JsonNode?)JsonValue.Create(segment)).ToArray());
            return result;
        }
        if (allowed.Count == 0) return WorkflowDraftEditor.LiteralExpression(type, literal.Text, boolean.IsChecked == true);
        if (choices.SelectedIndex < 0) throw new FormatException("Choose an allowed value for " + name + ".");
        return new JsonObject { ["literal"] = allowed[choices.SelectedIndex]?.DeepClone() };
    }
}
