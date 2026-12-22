using CommunityToolkit.Mvvm.ComponentModel;
using GaiaDesktop.Shared.Models.Settings;
using GaiaDesktop.Shared.Services.Common;
using GaiaDesktop.Shared.Services.Tools;
using GaiaDesktop.Shared.ViewModels.Settings;

namespace GaiaDesktop.Shared.ViewModels.Desk;

/// <summary>Explicit opt-ins for existing chat and voice tools. Provider grants are managed separately.</summary>
public sealed partial class DeskMailTools(IToolService catalog, IUserSettingsService settings, Func<bool> current) : ObservableObject
{
    private static readonly (string Group, string Name, string Label)[] Options =
    [
        ("integrations", "list_integrations", "Identify connected accounts"),
        ("integrations", "find_desk_items", "Find contacts, messages, drafts and files"),
        ("integrations", "prepare_desk_mail", "Draft and revise email for review"),
        ("integrations", "prepare_desk_action", "Summarize mail and prepare changes to messages, contacts or files"),
        ("integrations", "prepare_desk_item", "Prepare private contacts, drafts and documents"),
        ("insights", "list_mail_tracking", "List follow-ups and briefings"),
        ("insights", "track_mail_reply", "Request a reply follow-up"),
        ("insights", "schedule_mail_briefing", "Request a scheduled inbox count"),
        ("insights", "cancel_mail_tracking", "Request removal of a follow-up or briefing"),
        ("gmail", "gmail_search", "Search Gmail"),
        ("gmail", "gmail_read_message", "Read a Gmail message"),
        ("gmail", "gmail_read_thread", "Read a Gmail thread"),
        ("gmail", "gmail_get_attachment", "Retrieve a Gmail attachment"),
        ("outlook", "outlook_search", "Search Outlook"),
        ("outlook", "outlook_read_message", "Read an Outlook message"),
        ("outlook", "outlook_read_conversation", "Read an Outlook conversation"),
        ("outlook", "outlook_get_attachment", "Retrieve an Outlook attachment")
    ];

    [ObservableProperty]
    private bool loading;

    [ObservableProperty]
    private string notice = "";

    [ObservableProperty]
    private ToolFunctionSelectionViewModel[] functions = [];

    public string Heading => !Enabled ? "Mail tools · Tools are off"
        : Selected().Contains("prepare_desk_mail", StringComparer.Ordinal) ? "Mail tools" : "Mail tools · Choose tools";

    public bool Enabled
    {
        get => settings.Get<bool>(UserSettings.ToolsEnabled);
        set
        {
            if (!current() || value == Enabled)
                return;

            settings.Set(UserSettings.ToolsEnabled, value);
            OnPropertyChanged();
            OnPropertyChanged(nameof(Heading));
        }
    }

    public async Task LoadAsync()
    {
        if (!current() || Loading)
            return;

        Loading = true;
        Notice = "";
        Functions = [];
        try
        {
            var result = await catalog.ListToolsAsync();
            if (!current())
                return;

            if (result == null)
            {
                Notice = "Couldn’t load tools. Reopen this section to retry.";
                return;
            }

            var available = result.Tools.Where(group => group.Provider == "gaia-framework")
                .SelectMany(group => group.Functions.Select(function => (group.Id, function.Name))).ToHashSet();
            var selected = Selected().ToHashSet(StringComparer.Ordinal);
            Functions = Options.Where(tool => available.Contains((tool.Group, tool.Name)))
                .Select(tool => new ToolFunctionSelectionViewModel(tool.Name, tool.Label, tool.Group,
                    "gaia-framework", selected.Contains(tool.Name), () => Save(tool.Name))).ToArray();
            if (!available.Contains(("integrations", "prepare_desk_mail")))
                Notice = "This server doesn’t offer email review preparation. Other available tools are listed here.";
        }
        catch (Exception)
        {
            if (current())
                Notice = "Couldn’t load tools. Reopen this section to retry.";
        }
        finally
        {
            Loading = false;
        }
    }

    private string[] Selected() => (settings.Get<string>(UserSettings.SelectedTools) ?? "")
        .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private void Save(string name)
    {
        if (!current() || Loading)
            return;

        var tool = Functions.FirstOrDefault(option => option.FunctionName == name);
        if (tool == null)
            return;

        var next = Selected().Where(entry => entry != name);
        settings.Set(UserSettings.SelectedTools, string.Join(',', tool.IsSelected ? next.Append(name) : next));
        OnPropertyChanged(nameof(Heading));
    }
}
