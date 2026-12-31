using CommunityToolkit.WinUI.Controls;
using Gaia.Sdk.Computers;
using Gaia.Sdk.Core;
using Gaia.Sdk.Users;
using GaiaDesktop.Shared.Services.Common;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Gaia.Sdk.Conversations;
using GaiaDesktop.Shared.Enums;
using GaiaDesktop.Shared.Models.Chat;
using GaiaDesktop.Shared.Services.Common.Navigation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace GaiaDesktop.WinUI.Views.Pages;

public sealed partial class ComputersPage : Page, IDisposable
{
    private readonly IServiceProvider _services = App.Current.ServiceHost.Services;
    private ComputersClient Client => _services.GetRequiredService<ComputersClient>();
    private CancellationTokenSource? _lifetime;
    private readonly List<Computer> _computers = [];
    private readonly List<ComputerWorkspace> _workspaces = [];
    private ComputerInventory? _inventory;
    private Computer? _selected;
    private string? _workspaceCursor;
    private sealed record Operation(string ComputerId, string Action, Guid Id);
    private Operation? _pending;
    private string? _ownerKey;
    private IUserSettingsService Settings => _services.GetRequiredService<IUserSettingsService>();
    private bool _busy;
    private bool _actionInProgress;

    public ComputersPage() => InitializeComponent();

    private async void OnLoaded(object sender, RoutedEventArgs args)
    {
        if (_lifetime is not null) return;
        _lifetime = new CancellationTokenSource();
        await RunAsync(RefreshAsync);
    }

    private void OnUnloaded(object sender, RoutedEventArgs args) => Dispose();

    public void Dispose()
    {
        _lifetime?.Cancel();
        _lifetime?.Dispose();
        _lifetime = null;
        _computers.Clear();
        _workspaces.Clear();
        _inventory = null;
        _selected = null;
        _pending = null;
        _ownerKey = null;
        ContentList.Children.Clear();
    }

    private async void Refresh_Click(object sender, RoutedEventArgs args) => await RunAsync(RefreshAsync);

    private async Task RefreshAsync(CancellationToken token)
    {
        _ownerKey = await OwnerKeyAsync(token);
        _pending = ReadPending(_ownerKey);
        var inventory = await Client.ListAsync(cancellationToken: token);
        token.ThrowIfCancellationRequested();
        _inventory = inventory;
        _computers.Clear();
        _computers.AddRange(inventory.Computers);
        if (_selected is not null) await SelectAsync(_selected.Id, token);
    }

    private async Task SelectAsync(string id, CancellationToken token)
    {
        var computer = await Client.InspectAsync(id, token);
        var page = await Client.WorkspacesAsync(id, cancellationToken: token);
        token.ThrowIfCancellationRequested();
        _selected = computer;
        _workspaceCursor = page.NextCursor;
        _workspaces.Clear();
        _workspaces.AddRange(page.Workspaces);
    }

    private async Task RunAsync(Func<CancellationToken, Task> action)
    {
        if (_busy || _lifetime is null) return;

        var token = _lifetime.Token;
        _busy = true;
        Notice.IsOpen = false;
        ContentList.IsHitTestVisible = false;
        RefreshButton.IsEnabled = false;
        LoadingProgress.Visibility = Visibility.Visible;
        try
        {
            await action(token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // Leaving Computers cancels pending actions.
        }
        catch (Exception) when (!token.IsCancellationRequested)
        {
            Notice.Severity = InfoBarSeverity.Error;
            Notice.Message = "The Computer request could not be completed.";
            Notice.IsOpen = true;
        }
        finally
        {
            _busy = false;
            ContentList.IsHitTestVisible = true;
            RefreshButton.IsEnabled = true;
            LoadingProgress.Visibility = Visibility.Collapsed;
            if (!token.IsCancellationRequested) Render();
        }
    }

    private void Render()
    {
        ContentList.Children.Clear();
        Heading.Text = _selected?.Name ?? "Computers";
        Introduction.Visibility = _selected is null ? Visibility.Visible : Visibility.Collapsed;
        if (_pending is { } pending)
            AddButton($"Retry original {pending.Action} request", () => RunAsync(SendOperationAsync));

        if (_selected is { } computer)
        {
            RenderComputer(computer);
            return;
        }

        AddSectionHeading("Your Computers");
        if (_inventory is not null)
            AddButton("Add Computer", () => ConfirmCreateAsync(null, null));
        if (_inventory is not null && _computers.Count == 0)
            AddSupportingText(ContentList, "Add a Computer to run tools and reopen retained workspaces.");
        foreach (var row in _computers)
        {
            var card = AddCard(row.Name);
            AddComputerState(card, row);
            AddResources(card, row.Resources);
            if (row.Id == _inventory?.DefaultComputerId)
                AddSupportingText(card, "Account default");
            var details = AddButton("View details", () => RunAsync(token => SelectAsync(row.Id, token)), card);
            AutomationProperties.SetName(details, $"View details for {row.Name}");
        }

        if (_inventory?.DefaultComputerId is not null)
            AddButton("Clear account default", () => SetDefaultAsync(null));

        var offers = (_inventory?.PersonalProfiles ?? []).Where(
            offer => _computers.All(row => row.DefaultProfileId != offer.Id)).ToList();
        if (offers.Count != 0)
            AddSectionHeading("Available Computers");
        foreach (var offer in offers)
        {
            var card = AddCard(offer.Name);
            AddSupportingText(card, offer.Location);
            AddResources(card, offer.Resources);
            AddSupportingText(card, offer.CostEstimate);
            AddButton($"Set up {offer.Name}", () => ConfirmCreateAsync(offer.Id, offer.Name, offer), card);
        }

        if (_inventory?.WorkspacePools is { Count: > 0 })
            AddSectionHeading("Workspace pools");
        foreach (var pool in _inventory?.WorkspacePools ?? [])
        {
            var card = AddCard(pool.Id);
            AddResources(card, pool.Resources);
            AddButton("Use workspace pool", () => ConfirmCreateAsync(pool.Id, pool.Id), card);
        }

        if (_inventory?.NextCursor is { } cursor)
            AddButton("Load more Computers", () => RunAsync(async token =>
            {
                var page = await Client.ListAsync(cursor: cursor, cancellationToken: token);
                token.ThrowIfCancellationRequested();
                _computers.AddRange(page.Computers.Where(item => _computers.All(row => row.Id != item.Id)));
                _inventory = page;
            }));
    }

    private void RenderComputer(Computer computer)
    {
        AddButton("Back to Computers", () =>
        {
            _selected = null;
            _workspaces.Clear();
            Render();
            return Task.CompletedTask;
        });
        var details = AddCard("Computer details");
        AddComputerState(details, computer);
        AddResources(details, computer.Resources);
        if (computer.Id == _inventory?.DefaultComputerId)
            AddSupportingText(details, "Account default");

        var actions = new WrapPanel { HorizontalSpacing = 8, VerticalSpacing = 8 };
        if (computer.CanSelect)
        {
            AddButton("Use in chat", () => OpenChatAsync(new ComputerChatTarget(null, computer.Id)), actions, accent: true);
            if (computer.Id != _inventory?.DefaultComputerId)
                AddButton("Make account default", () => SetDefaultAsync(computer.Id), actions);
        }

        if (_pending is null)
            foreach (var action in AllowedActions(computer))
                AddButton(LifecycleLabel(computer, action), () => ConfirmOperationAsync(computer, action), actions);
        if (actions.Children.Count != 0)
            details.Children.Add(actions);

        var placement = new StackPanel { Spacing = 8 };
        AddDetail(placement, "Computer ID", computer.Id);
        AddDetail(placement, "Execution profile", computer.Placement.ProfileId);
        AddDetail(placement, "Provider", computer.Placement.Provider);
        AddDetail(placement, "Profile revision", computer.Placement.ProfileRevision);
        AddDetail(placement, "Computer revision", computer.Revision.ToString(CultureInfo.CurrentCulture));
        AddDetail(placement, "Assignment generation", computer.AssignmentGeneration?.ToString(CultureInfo.CurrentCulture));
        AddDetail(placement, "Last updated", computer.UpdatedAt?.ToLocalTime().ToString("g", CultureInfo.CurrentCulture));
        details.Children.Add(new Expander
        {
            Header = "Technical details",
            Content = placement,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
        });

        AddSectionHeading("Workspaces");
        if (_workspaces.Count == 0)
            AddSupportingText(ContentList, "Workspaces from your chats will appear here.");
        foreach (var workspace in _workspaces)
        {
            AddWorkspace(computer, workspace);
        }

        if (_workspaceCursor is { } cursor)
            AddButton("Load more workspaces", () => RunAsync(async token =>
            {
                var page = await Client.WorkspacesAsync(computer.Id, cursor, token);
                token.ThrowIfCancellationRequested();
                _workspaces.AddRange(page.Workspaces.Where(item => _workspaces.All(row => row.Id != item.Id)));
                _workspaceCursor = page.NextCursor;
            }));
    }

    private void AddWorkspace(Computer computer, ComputerWorkspace workspace)
    {
        var card = AddCard(workspace switch
        {
            { RecoveryReason: not null } => "Recovery required",
            { WaitingForCapacitySince: not null } => "Waiting for workspace capacity",
            _ => DisplayName(workspace.Status)
        });
        var detail = workspace switch
        {
            { RecoveryReason: "writer_unconfirmed" } => "Waiting to confirm the previous workspace stopped. Its storage is reserved.",
            { RecoveryReason: "storage_unavailable" } => "The original workspace storage needs an operator’s attention.",
            { WaitingForCapacitySince: { } since } => $"Queued since {since.ToLocalTime():g}",
            { Status: "deleted" } => null,
            { StorageProvisioned: false } => "Workspace storage has not been confirmed.",
            { Durable: true } => "Retained storage",
            _ => null,
        };
        if (detail is not null) AddSupportingText(card, detail);
        AddSupportingText(card, $"Created {workspace.CreatedAt.ToLocalTime():g}");
        if (workspace.FinishedAt is { } finished)
            AddSupportingText(card, $"Finished {finished.ToLocalTime():g}");
        AddDetail(card, "Workspace ID", workspace.Id);

        if (workspace is { Durable: true, Status: "running" } && workspace.Gui != false)
            AddButton("Open desktop", () => OpenDesktopAsync(workspace.Id), card);

        if (workspace is { Durable: true, RecoveryReason: null, Status: "retained", ConversationId: { } conversation })
            AddButton("Continue in chat", () => OpenChatAsync(new ComputerChatTarget(conversation, computer.Id, workspace.Id)), card);
    }

    private void AddDetail(StackPanel parent, string label, string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return;

        var row = new StackPanel { Spacing = 2 };
        AddSupportingText(row, label);
        row.Children.Add(new TextBlock { Text = value, IsTextSelectionEnabled = true, TextWrapping = TextWrapping.Wrap });
        parent.Children.Add(row);
    }

    private async Task ConfirmCreateAsync(string? profileId, string? defaultName, ComputerOffer? offer = null)
    {
        if (_busy) return;
        var name = new TextBox { Header = "Name", Text = defaultName ?? "", MaxLength = 80 };
        var profile = new ComboBox { Header = "Execution profile", HorizontalAlignment = HorizontalAlignment.Stretch };
        var content = new StackPanel { Spacing = 12 };
        AddSupportingText(content, offer?.CostEstimate);

        if (offer is null)
            content.Children.Add(name);

        if (profileId is null)
        {
            profile.Items.Add(new ComboBoxItem { Content = "Installation default" });
            var profiles = _inventory?.ExecutionProfiles ?? _inventory?.WorkspacePools?.Select(pool => pool.Id).ToArray() ?? [];
            foreach (var id in profiles)
                profile.Items.Add(new ComboBoxItem { Content = id, Tag = id });
            profile.SelectedIndex = 0;
            content.Children.Add(profile);
        }

        var dialog = new ContentDialog
        {
            Title = offer is null ? "Add Computer" : $"Set up {offer.Name}", Content = content,
            PrimaryButtonText = offer is null ? "Create" : "Set up",
            CloseButtonText = "Cancel", XamlRoot = XamlRoot, RequestedTheme = ActualTheme, IsPrimaryButtonEnabled = !string.IsNullOrWhiteSpace(name.Text),
            Style = (Style)Application.Current.Resources["DefaultContentDialogStyle"],
        };
        name.TextChanged += (_, _) => dialog.IsPrimaryButtonEnabled = !string.IsNullOrWhiteSpace(name.Text);
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        await RunAsync(async token =>
        {
            var submittedProfile = profileId ?? (profile.SelectedItem as ComboBoxItem)?.Tag as string;
            var created = await Client.CreateAsync(name.Text.Trim(), submittedProfile, token);
            await RefreshAsync(token);
            await SelectAsync(created.Id, token);
        });
    }

    private Task SetDefaultAsync(string? id) => RunAsync(async token =>
    {
        await Client.SetPreferenceAsync(id, null, token);
        await RefreshAsync(token);
    });

    private async Task ConfirmOperationAsync(Computer computer, string action)
    {
        if (_busy || _pending is not null) return;
        var cancelStart = action == "stop" && CanCancelStart(computer);
        var dialog = new ContentDialog
        {
            Title = cancelStart
                ? $"Cancel the start for {computer.Name}?"
                : $"{DisplayName(action)} {computer.Name}?",
            Content = action switch
            {
                _ when cancelStart => "Cancels the pending start before Azure provisions a VM.",
                "stop" when computer.Hosted != null => "Azure will deallocate the VM. Retained files stay on its disk.",
                _ => null
            },
            PrimaryButtonText = LifecycleLabel(computer, action),
            CloseButtonText = cancelStart ? "Keep waiting" : "Cancel",
            XamlRoot = XamlRoot,
            RequestedTheme = ActualTheme,
            Style = (Style)Application.Current.Resources["DefaultContentDialogStyle"],
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;

        await RunAsync(async token =>
        {
            var key = await OwnerKeyAsync(token);
            if (key != _ownerKey) throw new InvalidOperationException("The signed-in owner changed.");
            _pending = ReadPending(key);
            if (_pending is not null) return;

            var operation = new Operation(computer.Id, action, Guid.NewGuid());
            Settings.Set(key, JsonSerializer.Serialize(operation));
            _pending = operation;
            await ExecuteOperationAsync(key, operation, token);
        });
    }

    private async Task SendOperationAsync(CancellationToken token)
    {
        if (_pending is not { } operation) return;
        var key = await OwnerKeyAsync(token);
        if (key != _ownerKey || ReadPending(key) != operation) throw new InvalidOperationException("The original request changed.");
        await ExecuteOperationAsync(key, operation, token);
    }

    private async Task<string> OwnerKeyAsync(CancellationToken token)
    {
        var endpoint = _services.GetRequiredService<IGaiaEndpointProvider>();
        var authorization = _services.GetRequiredService<IGaiaTokenProvider>() as IGaiaAuthorizationNotifications;
        var generation = authorization?.AuthorizationGeneration;
        var identity = endpoint.ConfirmedIssuer + "\0" + endpoint.ApiBaseUrl;
        var owner = await _services.GetRequiredService<IUsersClient>().GetCurrentAsync(token);
        token.ThrowIfCancellationRequested();
        if (authorization?.AuthorizationGeneration != generation || identity != endpoint.ConfirmedIssuer + "\0" + endpoint.ApiBaseUrl)
            throw new InvalidOperationException("The signed-in owner or server changed.");
        ArgumentException.ThrowIfNullOrWhiteSpace(owner.Id);
        return "computer-operation-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity + "\0" + owner.Id)));
    }

    private Operation? ReadPending(string key)
    {
        var value = Settings.Get(key, string.Empty);
        return value.Length == 0 ? null : JsonSerializer.Deserialize<Operation>(value) ?? throw new JsonException();
    }

    private async Task ExecuteOperationAsync(string key, Operation operation, CancellationToken token)
    {
        try
        {
            await Client.OperateAsync(operation.ComputerId, operation.Action, operation.Id, token);
        }
        catch (GaiaApiException error) when (error.StatusCode == HttpStatusCode.Conflict && error.Code == "computer_has_workspaces")
        {
            if (ReadPending(key) == operation) Settings.Set(key, string.Empty);
            token.ThrowIfCancellationRequested();
            _pending = null;
            Notice.Severity = InfoBarSeverity.Warning;
            Notice.Message = "This Computer still has active or unresolved work. Check its workspaces before trying again.";
            Notice.IsOpen = true;
            return;
        }

        if (ReadPending(key) == operation) Settings.Set(key, string.Empty);
        token.ThrowIfCancellationRequested();
        _pending = null;
        if (operation.Action == "delete") _selected = null;
        await RefreshAsync(token);
    }

    private async Task OpenDesktopAsync(string workspaceId)
    {
        using var dialog = new GaiaDesktop.WinUI.Views.Dialogs.ComputerDesktopDialog(workspaceId) { XamlRoot = XamlRoot, RequestedTheme = ActualTheme };
        await dialog.ShowAsync();
    }

    private Task OpenChatAsync(ComputerChatTarget target)
    {
        _services.GetRequiredService<INavigationService>().NavigateTo(NavigationPageKeys.ChatPage, target);
        return Task.CompletedTask;
    }

    private Button AddButton(string caption, Func<Task> action, Panel? parent = null, bool accent = false)
    {
        var button = new Button { Content = caption };
        if (accent)
            button.Style = (Style)Resources["ComputerPrimaryActionStyle"];
        button.Click += async (_, _) =>
        {
            if (_actionInProgress || _lifetime is null) return;

            var token = _lifetime.Token;
            _actionInProgress = true;
            try
            {
                await action();
            }
            catch (Exception)
            {
                if (token.IsCancellationRequested) return;

                Notice.Severity = InfoBarSeverity.Error;
                Notice.Message = $"Could not complete ‘{caption}’. Try again.";
                Notice.IsOpen = true;
            }
            finally
            {
                _actionInProgress = false;
            }
        };
        (parent ?? ContentList).Children.Add(button);
        return button;
    }

    private void AddSectionHeading(string caption)
    {
        var text = new TextBlock
        {
            Text = caption, FontSize = 20, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            Margin = new Thickness(0, 6, 0, 0),
        };
        AutomationProperties.SetHeadingLevel(text, AutomationHeadingLevel.Level2);
        ContentList.Children.Add(text);
    }

    private StackPanel AddCard(string title)
    {
        var content = new StackPanel { Spacing = 8 };
        content.Children.Add(new TextBlock
        {
            Text = title, FontSize = 16, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap,
        });
        ContentList.Children.Add(new Border { Style = (Style)Resources["ComputerCardStyle"], Child = content });
        return content;
    }

    private void AddSupportingText(Panel parent, string? text)
    {
        if (!string.IsNullOrWhiteSpace(text))
            parent.Children.Add(new TextBlock { Text = text, Style = (Style)Resources["ComputerSupportingTextStyle"] });
    }

    private void AddComputerState(Panel parent, Computer computer)
    {
        (string label, string? help) = computer.DisplayState switch
        {
            "offline" => ("Computer offline", "Check that the VM and its GAIA agent are running, then refresh."),
            "revoked" => ("Machine access revoked", "Ask your operator about retained files or choose another Computer."),
            "recovery_required" => ("Recovery required", "Give your operator the Computer ID and affected Run so they can check the agent and retained disk."),
            _ => (computer.HostedCapacityLimit is not null ? "Waiting for capacity" : DisplayName(computer.Status), null),
        };

        AddSupportingText(parent, computer.Hosted is { } hosted ? $"{label} · {hosted.Location}" : label);
        AddSupportingText(parent, help);
    }

    private void AddResources(Panel parent, ComputerResources? resources)
    {
        if (resources is null) return;

        var cpu = resources.WorkspaceCpuMillis / 1000d;
        var memory = resources.WorkspaceMemoryBytes / (1024d * 1024 * 1024);
        AddSupportingText(parent, $"Per workspace · {cpu:g} vCPU · {memory:g} GiB RAM");

        var machine = resources.Hardware is { } hardware
            ? $"{hardware.Vcpus} vCPU · {hardware.MemoryGiB:g} GiB RAM"
            : resources.VmSize;
        string? storage;
        if (resources.DataDisk is { } disk)
            storage = $"{disk.SizeGiB} GiB retained disk";
        else if (resources.WorkspaceStorageGiB is { } size)
            storage = $"{size} GiB workspace storage";
        else
            storage = null;
        AddSupportingText(parent, string.Join(" · ", new[] { machine, storage }.Where(value => !string.IsNullOrEmpty(value))));
    }

    private static string DisplayName(string value) =>
        value.Length == 0 ? value : char.ToUpperInvariant(value[0]) + value[1..].Replace('_', ' ');

    private static bool CanCancelStart(Computer computer) =>
        computer.Status == "starting" && computer.HostedCapacityLimit == "provisioned_computers";

    private static string LifecycleLabel(Computer computer, string action) =>
        action == "stop" && CanCancelStart(computer) ? "Cancel start" : DisplayName(action);

    private static string[] AllowedActions(Computer computer) => computer.Status switch
    {
        "ready" => ["drain", "stop"],
        "starting" when CanCancelStart(computer) => ["stop"],
        "draining" => ["start", "stop"],
        "stopped" when computer.Hosted is null => ["start", "delete"],
        "stopped" => ["start"],
        _ => [],
    };
}
