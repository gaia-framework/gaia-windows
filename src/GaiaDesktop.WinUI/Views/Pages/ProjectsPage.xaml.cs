using Gaia.Sdk.Assistants;
using GaiaDesktop.Shared.ViewModels;
using Gaia.Sdk.Projects;
using Gaia.Sdk.Contracts.Dto.Conversations;
using GaiaDesktop.Shared.Enums;
using GaiaDesktop.Shared.Services.Common.Navigation;
using GaiaDesktop.Shared.Services.Models;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading;
using System.Threading.Tasks;
using Windows.Storage.Pickers;

namespace GaiaDesktop.WinUI.Views.Pages;

public sealed partial class ProjectsPage : Page, IDisposable
{
    private const string DeleteLabel = "Delete";
    private const string ProjectOnlyScope = "project-only";

    private readonly IServiceProvider _services = App.Current.ServiceHost.Services;
    private ProjectsClient Api => _services.GetRequiredService<ProjectsClient>();
    private CancellationTokenSource? _session;
    private ContentDialog? _dialog;
    private GaiaProject? _project;
    private List<GaiaProject> _projects = [];
    private List<ConversationDto> _chats = [];
    private bool _busy;

    private readonly bool _personalKnowledge;

    public ProjectsPage() : this(false) { }

    internal ProjectsPage(bool personalKnowledge)
    {
        _personalKnowledge = personalKnowledge;
        InitializeComponent();
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        _session = new CancellationTokenSource();
        Section.SelectedItem = ChatTab;
        await Run(ct => Load(null, ct));
    }

    private void OnUnloaded(object sender, RoutedEventArgs e) => Dispose();

    public void Dispose()
    {
        _session?.Cancel();
        _session?.Dispose();
        _session = null;
        _busy = false;
        _dialog?.Hide();
    }

    private async Task Run(Func<CancellationToken, Task> operation)
    {
        if (_busy || _session is null) return;
        var token = _session.Token;
        _busy = true;
        SetActionsEnabled(false);
        Progress.Visibility = Visibility.Visible;
        Error.IsOpen = false;
        try { await operation(token); }
        catch (Exception) when (token.IsCancellationRequested)
        {
            // Navigation cancelled the project operation.
        }
        catch (Exception ex)
        {
            Error.Message = ex.Message;
            Error.IsOpen = true;
        }
        finally
        {
            if (!token.IsCancellationRequested)
            {
                _busy = false;
                SetActionsEnabled(true);
                Progress.Visibility = Visibility.Collapsed;
            }
        }
    }

    private void SetActionsEnabled(bool enabled)
    {
        Back.IsEnabled = NewProject.IsEnabled = Refresh.IsEnabled = ProjectMenu.IsEnabled = enabled;
        ProjectSearch.IsEnabled = Section.IsEnabled = Create.IsEnabled = Rows.IsEnabled = enabled;
    }

    private async Task Load(string? id, CancellationToken ct)
    {
        if (_personalKnowledge)
        {
            Heading.Text = "Knowledge";
            Description.Text = "Review the references available to GAIA across your projects and personal chats.";
            Description.Visibility = Visibility.Visible;
            ProjectMenu.Visibility = SectionBar.Visibility = SearchBar.Visibility = Visibility.Collapsed;
            NewProject.Content = "Upload reference";
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(Refresh, "Refresh references");
            ToolTipService.SetToolTip(Refresh, "Refresh references");
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(Rows, "Knowledge references");
            _projects = await Api.ListAsync(ct);
            await ShowDocuments(null, ct);
            return;
        }
        var projects = await Api.ListAsync(ct);
        ct.ThrowIfCancellationRequested();
        _projects = projects;
        var project = projects.Find(p => p.Id == id);
        if (_project?.Id != project?.Id)
        {
            Section.SelectedItem = ChatTab;
            ProjectSearch.Text = "";
        }
        _project = project;
        UpdateProjectHeading(project);
        Rows.Items.Clear();
        SetEmpty("");
        if (project is null)
        {
            _chats.Clear();
            ShowProjects();
        }
        else if (Section.SelectedItem == ChatTab)
        {
            _chats = await Api.ChatsAsync(ct);
            ct.ThrowIfCancellationRequested();
            ShowChats(project);
        }
        else if (Section.SelectedItem == KnowledgeTab)
        {
            await ShowDocuments(project, ct);
        }
        else
        {
            var entries = await Api.MemoriesAsync(project, ct);
            ct.ThrowIfCancellationRequested();
            foreach (var entry in entries)
                Rows.Items.Add(new ProjectPageRow(entry.Title, Symbol.Library,
                    () => Run(token => ManageEntry(project, entry, false, token)), entry.Status));
            if (entries.Count == 0) SetEmpty("No saved memories in this project.");
        }
    }

    private void UpdateProjectHeading(GaiaProject? project)
    {
        Heading.Text = project?.Name ?? "Projects";
        if (project is null)
            Description.Text = "Keep related chats, knowledge and memories together.";
        else if (project.MemoryMode == ProjectOnlyScope)
            Description.Text = "Project-only context";
        else
            Description.Text = "Default context";
        Description.Visibility = Visibility.Visible;
        Instructions.Visibility = string.IsNullOrWhiteSpace(project?.Instructions) ? Visibility.Collapsed : Visibility.Visible;

        NewProject.Visibility = Refresh.Visibility = project is null ? Visibility.Visible : Visibility.Collapsed;
        SearchBar.Visibility = project is null || Section.SelectedItem == ChatTab ? Visibility.Visible : Visibility.Collapsed;
        ProjectSearch.PlaceholderText = project is null ? "Search projects" : "Search chats in this project";
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(ProjectSearch, ProjectSearch.PlaceholderText);
        SectionBar.Visibility = Back.Visibility = ProjectMenu.Visibility = project is null ? Visibility.Collapsed : Visibility.Visible;
        Pin.Text = project?.Pinned == true ? "Unpin project" : "Pin project";
        UpdateSectionCommands(project);
    }

    private async Task ShowDocuments(GaiaProject? project, CancellationToken ct)
    {
        var entries = await Api.DocumentsAsync(project, ct);
        ct.ThrowIfCancellationRequested();
        Rows.Items.Clear();
        foreach (var entry in entries)
        {
            var scope = entry.ProjectId is null ? "Personal" : _projects.Find(p => p.Id == entry.ProjectId)?.Name ?? "Project";
            var detail = KnowledgeImportStatus.Describe(entry);
            Rows.Items.Add(new ProjectPageRow(entry.Title, Symbol.Document,
                () => Run(token => ManageEntry(project, entry, true, token)), _personalKnowledge ? $"{scope} · {detail}" : detail));
        }
        SetEmpty(entries.Count == 0 ? "No references yet." : "");
    }

    private void ShowChats(GaiaProject project)
    {
        Rows.Items.Clear();
        var query = ProjectSearch.Text.Trim();
        foreach (var chat in _chats.Where(c => c.ProjectId == project.Id && c.Title.Contains(query, StringComparison.OrdinalIgnoreCase)))
            Rows.Items.Add(new ProjectPageRow(chat.Title, Symbol.Message, () =>
            {
                Open(chat);
                return Task.CompletedTask;
            }, Chat: chat));
        var emptyText = query.Length == 0 ? "No chats in this project." : "No matching chats.";
        SetEmpty(Rows.Items.Count > 0 ? "" : emptyText);
    }

    private void Search_Changed(object sender, TextChangedEventArgs e)
    {
        if (Rows is null || _busy || _personalKnowledge) return;
        if (_project is null) ShowProjects();
        else if (Section.SelectedItem == ChatTab) ShowChats(_project);
    }

    private void ShowProjects()
    {
        Rows.Items.Clear();
        var query = ProjectSearch.Text.Trim();
        foreach (var item in _projects.Where(p => p.Name.Contains(query, StringComparison.OrdinalIgnoreCase)))
            Rows.Items.Add(new ProjectPageRow(item.Name, Symbol.Folder, () => Run(token => Load(item.Id, token)),
                item.MemoryMode == ProjectOnlyScope ? "Project-only context" : "Default context", item.Pinned));

        var emptyText = _projects.Count == 0 ? "No projects yet." : "No matching projects.";
        SetEmpty(Rows.Items.Count > 0 ? "" : emptyText);
    }

    private void UpdateSectionCommands(GaiaProject? project)
    {
        Move.Visibility = project is not null && Section.SelectedItem == ChatTab ? Visibility.Visible : Visibility.Collapsed;
        if (Section.SelectedItem == KnowledgeTab)
            Create.Content = "Upload reference";
        else if (Section.SelectedItem == MemoriesTab)
            Create.Content = "Add memory";
        else
            Create.Content = "New chat";
    }

    private async Task ManageEntry(GaiaProject? project, ProjectEntry entry, bool document, CancellationToken ct)
    {
        var projects = await Api.ListAsync(ct);
        var (actions, destinations) = EntryOptions(project, entry, document, projects);
        var action = Picker("Action", actions);
        var destination = Picker("Move to", destinations);
        void Update() => destination.Visibility = (action.SelectedItem as Option)?.Id == "move" ? Visibility.Visible : Visibility.Collapsed;
        action.SelectionChanged += (_, _) => Update();
        Update();
        var form = new StackPanel { Spacing = 8, Children = { action, destination } };
        if (!await Confirm(entry.Title, form, "Continue")) return;
        switch (((Option)action.SelectedItem).Id)
        {
            case "move":
                var to = (Option)destination.SelectedItem;
                if (!await Confirm("Move to " + to.Name + "?", "This changes where GAIA can retrieve this item.", "Move")) return;
                await Api.MoveEntryAsync(entry.Id, document, to.Id, ct);
                break;
            case "delete":
                if (!await Confirm("Delete this item?", entry.Title, DeleteLabel)) return;
                await Api.DeleteEntryAsync(entry.Id, document, ct);
                break;
            case "download":
                await SaveEntryAsync(entry, ct);
                break;
            case "retry":
                if (entry.Provider == "azure" && !await Confirm("Retry Azure analysis?", "Retrying may start another billable Azure analysis.", "Retry")) return;
                await Api.RetryAsync(entry.Id, ct);
                break;
        }
        await Load(project?.Id, ct);
    }

    private async Task SaveEntryAsync(ProjectEntry entry, CancellationToken ct)
    {
        var bytes = await Api.DownloadAsync(entry.Id, ct);
        ct.ThrowIfCancellationRequested();
        var picker = new FileSavePicker { SuggestedFileName = Path.GetFileNameWithoutExtension(entry.Title) };
        var ext = Path.GetExtension(entry.Title);
        picker.FileTypeChoices.Add("Original document", [string.IsNullOrEmpty(ext) ? ".txt" : ext]);
        WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(App.MainWindow!));
        var file = await picker.PickSaveFileAsync();
        if (file is not null)
            await SaveOriginalAsync(file, bytes, ct);
    }

    private static (List<Option> Actions, List<Option> Destinations) EntryOptions(GaiaProject? project, ProjectEntry entry,
        bool document, List<GaiaProject> projects)
    {
        var actions = new List<Option> { new("move", "Move"), new("delete", DeleteLabel) };
        if (document && entry.OriginalAvailable) actions.Insert(0, new("download", "Save original"));
        if (document && KnowledgeImportStatus.CanRetry(entry)) actions.Insert(0, new("retry", "Retry processing"));
        var ownerId = document ? entry.ProjectId ?? project?.Id : project?.Id;
        var destinations = projects.Where(p => p.Id != ownerId).Select(p => new Option(p.Id, p.Name)).ToList();
        if (ownerId is not null) destinations.Insert(0, new Option(null, "Personal"));
        if (destinations.Count == 0 || document && entry.Status is not ("ready" or "failed"))
            actions.RemoveAll(option => option.Id == "move");

        return (actions, destinations);
    }

    internal static async Task SaveOriginalAsync(Windows.Storage.StorageFile file, byte[] bytes, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        using var transaction = await file.OpenTransactedWriteAsync();
        ct.ThrowIfCancellationRequested();
        var stream = transaction.Stream;
        stream.Size = 0;
        var offset = 0;
        while (offset < bytes.Length)
        {
            ct.ThrowIfCancellationRequested();
            var written = await stream.WriteAsync(bytes.AsBuffer(offset, bytes.Length - offset));
            if (written == 0)
                throw new IOException("Windows could not finish writing the document.");

            offset += checked((int)written);
        }

        ct.ThrowIfCancellationRequested();
        await transaction.CommitAsync();
    }

    private void SetEmpty(string message)
    {
        Empty.Text = message;
        Empty.Visibility = message.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private void SectionBar_SizeChanged(object sender, SizeChangedEventArgs args)
    {
        var compact = args.NewSize.Width < 480;
        Grid.SetColumnSpan(Section, compact ? 2 : 1);
        Grid.SetColumn(Create, compact ? 0 : 1);
        Grid.SetRow(Create, compact ? 1 : 0);
        Create.Margin = compact ? new Thickness(0, 6, 0, 0) : new Thickness(8, 0, 0, 0);
    }

    private async void Row_Click(object sender, ItemClickEventArgs args)
    {
        if (!_busy && args.ClickedItem is ProjectPageRow row)
            await row.Open();
    }

    private async void Detach_Click(object sender, RoutedEventArgs args)
    {
        if (sender is not Button { DataContext: ProjectPageRow { Chat: { } chat } } || _project is not { } project)
            return;

        await Run(async token =>
        {
            if (!await Confirm("Move chat out of project?", "Future messages use ordinary chat context. The existing messages stay in this chat.", "Move")) return;
            await Api.MoveAsync(chat.Id, null, token);
            await Load(project.Id, token);
        });
    }

    private async void Instructions_Click(object sender, RoutedEventArgs args)
    {
        if (_project?.Instructions is { } instructions)
            await Confirm("Project instructions", new ScrollViewer
            {
                Style = (Style)Application.Current.Resources["FormScrollViewerStyle"],
                Content = new TextBlock { Text = instructions, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true }
            });
    }

    private async Task<bool> Confirm(string title, object content, string? primary = null)
    {
        if (_session is null || _session.IsCancellationRequested) return false;
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            RequestedTheme = ActualTheme,
            Title = title,
            Content = content,
            PrimaryButtonText = primary ?? "",
            CloseButtonText = primary is null ? "Close" : "Cancel",
            DefaultButton = primary is null or DeleteLabel or "Move" or "Make Project-only"
                ? ContentDialogButton.Close : ContentDialogButton.Primary,
        };
        _dialog = dialog;
        try { return await dialog.ShowAsync() == ContentDialogResult.Primary; }
        finally { dialog.Content = null; _dialog = null; }
    }

    private sealed record Option(string? Id, string Name, string? Model = null)
    {
        public override string ToString() => Name;
    }

    private static ComboBox Picker(string header, IEnumerable<Option> choices, string? selected = null)
    {
        var items = choices.ToList();
        var box = new ComboBox { Header = header, ItemsSource = items, HorizontalAlignment = HorizontalAlignment.Stretch };
        box.SelectedItem = items.Find(i => i.Id == selected) ?? items.FirstOrDefault();
        return box;
    }

    private async Task Edit(GaiaProject? project, CancellationToken ct)
    {
        var assistants = await _services.GetRequiredService<IAssistantsClient>().GetAssistantsAsync(ct);
        var name = new TextBox { Header = "Project name", Text = project?.Name ?? "", MaxLength = 120 };
        var instructions = new TextBox
        {
            Header = "Project instructions",
            Text = project?.Instructions ?? "",
            AcceptsReturn = true,
            MaxLength = 32768,
            MinHeight = 104,
            TextWrapping = TextWrapping.Wrap
        };
        var defaults = Picker("Default Assistant", new[] { new Option(null, "No Assistant") }.Concat(assistants.Select(a => new Option(a.Id, a.Name))), project?.DefaultAssistantId);
        Option[] memoryModes = [new("default", "Default"), new(ProjectOnlyScope, "Project-only")];
        var mode = Picker("Memory", memoryModes, project?.MemoryMode ?? "default");
        var form = new StackPanel { Spacing = 10 };
        form.Children.Add(name);
        form.Children.Add(instructions);
        mode.IsEnabled = project?.MemoryMode != ProjectOnlyScope;
        form.Children.Add(mode);
        form.Children.Add(new TextBlock
        {
            Text = "Project-only keeps memory and adaptive identity within this project. This choice is permanent.",
            TextWrapping = TextWrapping.Wrap,
        });
        form.Children.Add(defaults);
        var editor = new ScrollViewer
        {
            Style = (Style)Application.Current.Resources["FormScrollViewerStyle"],
            Content = form
        };
        while (await Confirm(project is null ? "New project" : "Project settings", editor, "Save"))
        {
            if (string.IsNullOrWhiteSpace(name.Text)) { name.Header = "Project name (required)"; continue; }
            var selectedMode = ((Option)mode.SelectedItem).Id!;
            if (project?.MemoryMode == "default" && selectedMode == ProjectOnlyScope &&
                !await Confirm("Make this project Project-only?",
                    "Chats outside this project will lose access to its memories and adaptive identity entries. You cannot switch back.",
                    "Make Project-only"))
            {
                continue;
            }

            var saved = await Api.SaveAsync(project, name.Text, instructions.Text, selectedMode, ((Option)defaults.SelectedItem).Id, ct);
            await Load(saved.Id, ct);
            return;
        }
    }

    private async Task NewChat(GaiaProject project, CancellationToken ct)
    {
        var assistants = await _services.GetRequiredService<IAssistantsClient>().GetAssistantsAsync(ct);
        var models = await _services.GetRequiredService<IModelService>().GetModelsAsync();
        ct.ThrowIfCancellationRequested();
        var defaultModel = assistants.FirstOrDefault(a => a.Id == project.DefaultAssistantId)?.Model;
        var assistant = Picker("Assistant", new[] { new Option("inherit", "Project default", defaultModel), new Option(null, "No Assistant") }
            .Concat(assistants.Select(a => new Option(a.Id, a.Name, a.Model))), "inherit");
        var model = Picker("Model", models.Select(m => new Option(m.Id, m.DisplayName)));
        void ShowModel() => model.Visibility = ((Option)assistant.SelectedItem).Model is null ? Visibility.Visible : Visibility.Collapsed;
        assistant.SelectionChanged += (_, _) => ShowModel();
        ShowModel();
        var form = new StackPanel { Spacing = 10, Children = { assistant, model } };
        if (!await Confirm("New project chat", form, "Create chat")) return;
        var choice = (Option)assistant.SelectedItem;
        var modelId = choice.Model ?? (model.SelectedItem as Option)?.Id;
        if (modelId is null) throw new InvalidOperationException("Choose an available model or Assistant.");
        var chat = await Api.CreateChatAsync(project, modelId, choice.Id == "inherit", choice.Id, ct);
        ct.ThrowIfCancellationRequested();
        Open(chat);
    }

    private void Open(ConversationDto chat) => _services.GetRequiredService<INavigationService>().NavigateTo(NavigationPageKeys.ChatPage, chat);

    private async Task Upload(GaiaProject? project, CancellationToken ct)
    {
        var picker = new FileOpenPicker { FileTypeFilter = { ".pdf", ".md", ".txt" } };
        WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(App.MainWindow!));
        var file = await picker.PickSingleFileAsync();
        if (file is null) return;
        using var stream = await file.OpenStreamForReadAsync();
        if (stream.Length > 20 * 1024 * 1024) throw new IOException("Choose a document under 20 MiB.");
        var bytes = new byte[checked((int)stream.Length)];
        await stream.ReadExactlyAsync(bytes.AsMemory(), ct);
        await Api.UploadAsync(project, file.Name, bytes, ct);
        await Load(project?.Id, ct);
    }

    private async void Create_Click(object sender, RoutedEventArgs e) => await Run(async ct =>
    {
        if (_personalKnowledge) { await Upload(null, ct); return; }
        if (_project is not { } project) { await Edit(null, ct); return; }
        if (Section.SelectedItem == ChatTab) { await NewChat(project, ct); return; }
        if (Section.SelectedItem == KnowledgeTab) { await Upload(project, ct); return; }
        var input = new TextBox { Header = "Memory", AcceptsReturn = true, TextWrapping = TextWrapping.Wrap };
        if (await Confirm("Add project memory", input, "Save") && !string.IsNullOrWhiteSpace(input.Text))
        {
            await Api.AddMemoryAsync(project, input.Text.Trim(), ct);
            await Load(project.Id, ct);
        }
    });

    private async void Move_Click(object sender, RoutedEventArgs e) => await Run(async ct =>
    {
        if (_project is not { } project) return;
        var picker = Picker("Conversation", _chats.Where(c => c.ProjectId != project.Id).Select(c => new Option(c.Id, c.Title)));
        if (picker.Items.Count == 0) { SetEmpty("No other chats available to move."); return; }
        if (!await Confirm("Move a chat into " + project.Name, picker, "Move")) return;
        await Api.MoveAsync(((Option)picker.SelectedItem).Id!, project, ct);
        await Load(project.Id, ct);
    });

    private async void Pin_Click(object sender, RoutedEventArgs e) => await Run(async ct =>
    {
        if (_project is not { } project) return;
        await Api.PinAsync(project, ct);
        await Load(project.Id, ct);
    });

    private async void Delete_Click(object sender, RoutedEventArgs e) => await Run(async ct =>
    {
        if (_project is not { } project || !await Confirm("Delete project?", "Default-project chats are retained. Move project references, memories and Project-only chats first.", DeleteLabel)) return;
        await Api.DeleteAsync(project, ct);
        await Load(null, ct);
    });

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await Run(ct => Load(_project?.Id, ct));
    private void Insights_Click(object sender, RoutedEventArgs e)
    {
        if (_project is { } project)
            InsightsPageVisit.Open(projectId: project.Id);
    }

    private async void Settings_Click(object sender, RoutedEventArgs e) => await Run(ct => Edit(_project, ct));
    private async void Back_Click(object sender, RoutedEventArgs e) => await Run(ct => Load(null, ct));
    private async void Section_Changed(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        if (_project is null || _busy) return;

        UpdateSectionCommands(_project);
        Rows.Items.Clear();
        SetEmpty("");
        await Run(ct => Load(_project.Id, ct));
    }
}

public sealed record ProjectPageRow(string Title, Symbol Icon, Func<Task> Open, string? Subtitle = null,
    bool Pinned = false, ConversationDto? Chat = null)
{
    public Visibility SubtitleVisibility => string.IsNullOrEmpty(Subtitle) ? Visibility.Collapsed : Visibility.Visible;
    public Visibility PinVisibility => Pinned ? Visibility.Visible : Visibility.Collapsed;
    public Visibility MoveVisibility => Chat is null ? Visibility.Collapsed : Visibility.Visible;
    public string MoveLabel => $"Move {Title} out of project";
    public override string ToString() => Pinned ? $"{Title}, pinned" : Title;
}
