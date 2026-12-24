using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Gaia.Sdk.Contracts.Dto.Subagents;

namespace GaiaDesktop.Shared.ViewModels.Subagents;

public sealed partial class TeamResultField : ObservableObject
{
    public IReadOnlyList<string> Types { get; } = ["string", "integer", "number", "boolean"];

    [ObservableProperty]
    public partial string Name { get; set; } = "";

    [ObservableProperty]
    public partial string? Type { get; set; } = "string";

    [ObservableProperty]
    public partial bool Required { get; set; } = true;
}

public sealed partial class TeamTaskRules
{
    private const int FieldLimit = 12;

    public ObservableCollection<TeamResultField> Fields { get; private init; } = [];

    [ObservableProperty]
    public partial string RequestLimit { get; set; } = "";

    public bool CanUseSchema => string.IsNullOrWhiteSpace(ExpectedResult);

    public bool CanUseExactResult => Fields.Count == 0;

    public string SchemaLabel => CanUseExactResult ? "Structured result" : $"Structured result ({Fields.Count})";

    private bool CanAddField() => CanUseSchema && Fields.Count < FieldLimit;

    private void NotifyFieldsChanged()
    {
        OnPropertyChanged(nameof(CanUseExactResult));
        OnPropertyChanged(nameof(SchemaLabel));
        AddFieldCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand(CanExecute = nameof(CanAddField))]
    private void AddField()
    {
        if (!CanAddField()) return;
        Fields.Add(new());
        NotifyFieldsChanged();
    }

    [RelayCommand]
    private void RemoveField(TeamResultField field)
    {
        Fields.Remove(field);
        NotifyFieldsChanged();
    }

    private int? ReadRequestLimit()
    {
        if (string.IsNullOrWhiteSpace(RequestLimit)) return null;
        if (!int.TryParse(RequestLimit, out var requests) || requests is < 1 or > 1000)
            throw new FormatException("Enter a model request limit between 1 and 1,000.");
        return requests;
    }

    private TeamResultSchema? ReadSchema()
    {
        if (Fields.Count == 0) return null;
        if (!string.IsNullOrWhiteSpace(ExpectedResult))
            throw new FormatException("Choose either an exact result or structured fields for this task.");
        var properties = new Dictionary<string, TeamResultProperty>(StringComparer.Ordinal);
        var required = new List<string>();
        foreach (var field in Fields)
        {
            var key = field.Name.Trim();
            if (key is "constructor" or "prototype" || !TeamRoleEditor.ValidKey(key))
                throw new FormatException("Enter a valid field key. The names constructor and prototype are reserved.");
            if (field.Type == null || !field.Types.Contains(field.Type))
                throw new FormatException($"Select the result type for {key}.");
            if (!properties.TryAdd(key, new(field.Type)))
                throw new FormatException("Choose a different name for each result field.");
            if (field.Required) required.Add(key);
        }

        return new("object", properties, required);
    }
}
