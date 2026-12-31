using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Gaia.Sdk.Assistants;
using Gaia.Sdk.ConnectedDevices;
using Gaia.Sdk.Integrations;
using Gaia.Sdk.Models;
using Gaia.Sdk.Protocol;
using Gaia.Sdk.Watchers;
using GaiaDesktop.Shared.ViewModels.Pages;
using GaiaDesktop.WinUI.Views.Controls;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GaiaDesktop.WinUI.Views.Pages;

public sealed partial class WorkflowsPage
{
    private const string DeviceKind = "device";
    private const string InstallationIdKey = "installationId";

    private static readonly string[] ResourceKinds = [DeviceKind, "account"];
    private static readonly WorkflowChoice[] AccountSources =
    [
        new("github-installation", "GitHub installation"),
        new("spotify-account", "Spotify account"),
        new("mcp-connection", "MCP connection")
    ];

    private static IServiceProvider Services => App.Current.ServiceHost.Services;

    private static bool HasCatalogPicker(string? kind, string key) => (kind, key) switch
    {
        (DeviceKind, "deviceId" or "action") or ("device_event", "id" or "event") => true,
        ("watcher", "id") or ("agent", "assistantId" or "model") => true,
        ("github_webhook", InstallationIdKey or "repositoryId" or "repository") => true,
        _ => false
    };

    private static async Task<IReadOnlyList<WorkflowChoice>> TrustedDevices(CancellationToken token, bool? events = null)
    {
        var devices = await Services.GetRequiredService<IConnectedDevicesClient>().ListDevicesAsync(token);
        return devices.Where(item => WorkflowSourceCatalog.IsTrusted(item)
            && (events is null || WorkflowSourceCatalog.Advertised(item, events.Value).Any()))
            .Select(item => new WorkflowChoice(item.Id, item.Label ?? item.DeviceName ?? item.Id)).ToArray();
    }

    private async void ResourceSlotsClick(object sender, RoutedEventArgs args) => await Act(EditResourceSlotAsync);

    private async Task EditResourceSlotAsync(CancellationToken token)
    {
        var bindings = WorkflowDraftEditor.Parse(model.ResourceBindings);
        var slot = new TextBox { Header = "Slot name", PlaceholderText = "review_account" };
        var kind = new ComboBox { Header = "Resource kind", ItemsSource = ResourceKinds, SelectedIndex = 0 };
        var provider = new ComboBox { Header = "Account source", DisplayMemberPath = "Label", ItemsSource = AccountSources, SelectedIndex = 0 };
        var resource = new TextBox { Header = "Resource ID" };
        var existing = new ComboBox { Header = "Existing slot", ItemsSource = bindings.Select(pair => pair.Key).Order().ToArray() };
        existing.SelectionChanged += (_, _) =>
        {
            if (existing.SelectedItem is not string key || bindings[key] is not JsonObject binding) return;
            slot.Text = key;
            kind.SelectedItem = binding["kind"]?.ToString();
            resource.Text = binding["resourceId"]?.ToString() ?? "";
        };
        provider.Visibility = Visibility.Collapsed;
        kind.SelectionChanged += (_, _) =>
        {
            provider.Visibility = kind.SelectedItem as string == "account" ? Visibility.Visible : Visibility.Collapsed;
            resource.Text = "";
        };
        var choose = new WorkflowChoicePicker("Choose connected resource", () => kind.SelectedItem as string == DeviceKind
            ? TrustedDevices(token) : DiscoverAccounts(((WorkflowChoice)provider.SelectedItem).Id, token), id => resource.Text = id);
        kind.SelectionChanged += (_, _) => choose.InvalidateChoices();
        provider.SelectionChanged += (_, _) =>
        {
            choose.InvalidateChoices();
            resource.Text = "";
        };
        var panel = new StackPanel { Spacing = 8 };
        if (bindings.Count > 0) panel.Children.Add(existing);
        foreach (var field in new UIElement[] { slot, kind, provider, resource, choose }) panel.Children.Add(field);
        var result = await Show("Resource slots", new ScrollViewer { Content = panel, MaxHeight = 440 },
            "Save slot", bindings.Count > 0 ? "Remove slot" : null, token);
        if (result == ContentDialogResult.None) return;
        UpdateSlot(bindings, slot.Text.Trim(), result, resource, kind);
        model.ResourceBindings = WorkflowDraftEditor.Show(bindings);
    }

    private static void UpdateSlot(JsonObject bindings, string name, ContentDialogResult result, TextBox resource, ComboBox kind)
    {
        if (result == ContentDialogResult.Secondary)
        {
            if (!bindings.Remove(name)) throw new FormatException("Choose an existing slot to remove.");
        }
        else
        {
            if (name.Length is 0 or > 160 || !name.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-') ||
                name is "__proto__" or "prototype" or "constructor") throw new FormatException("Enter a valid slot name.");
            if (string.IsNullOrWhiteSpace(resource.Text)) throw new FormatException("Choose a connected resource or enter its ID.");
            bindings[name] = new JsonObject { ["kind"] = (string)kind.SelectedItem, ["resourceId"] = resource.Text.Trim() };
        }
    }

    private static async Task<IReadOnlyList<WorkflowChoice>> DiscoverAccounts(string source, CancellationToken token)
    {
        var protocol = Services.GetRequiredService<GaiaProtocolClient>();
        if (source == "mcp-connection")
        {
            var endpoints = await protocol.IntegrationsListMcpEndpointsAsync(token);
            return endpoints.Servers.Select(item => new WorkflowChoice(item.Id, item.Label)).ToArray();
        }
        if (source == "spotify-account")
        {
            var linked = await protocol.IntegrationsListConnectedAsync(token);
            return linked.Integrations.Where(item => item.Provider == "spotify" && item.ProviderAccountId.Length > 0)
                .Select(item => new WorkflowChoice(item.ProviderAccountId, item.ProviderAccountUsername.Value ?? item.ProviderAccountId)).ToArray();
        }
        if (source == "github-installation")
        {
            var installations = await Services.GetRequiredService<IIntegrationsClient>().GetLinkedGithubAppInstallationsAsync(token);
            return installations.Select(item => new WorkflowChoice(item.Id.ToString(CultureInfo.InvariantCulture),
                item.AccountLogin ?? item.Id.ToString(CultureInfo.InvariantCulture))).ToArray();
        }
        return [];
    }

    private void AddDiscovery(StackPanel panel, JsonObject source, Dictionary<string, TextBox> fields, CancellationToken token)
    {
        var kind = source["kind"]?.ToString();
        if (kind is DeviceKind or "device_event") AddDeviceDiscovery(panel, kind, fields, token);
        if (kind == "watcher")
            panel.Children.Add(new WorkflowChoicePicker("Choose watcher", async () =>
                (await Services.GetRequiredService<IWatchersService>().ListAsync(token))
                .Where(item => WorkflowSourceCatalog.IsWatcherInProject(item, model.Current?.ProjectId))
                .Select(item => new WorkflowChoice(item.Id, item.Name)).ToArray(), value => fields["id"].Text = value));
        if (kind == "agent")
        {
            panel.Children.Add(new WorkflowChoicePicker("Choose model", async () =>
                (await Services.GetRequiredService<IModelsClient>().GetLanguageModelsAsync(token))
                .Select(item => new WorkflowChoice(item.Id, item.DisplayName.Length > 0 ? item.DisplayName : item.Name)).ToArray(), value => fields["model"].Text = value));
            panel.Children.Add(new WorkflowChoicePicker("Choose assistant", async () =>
                (await Services.GetRequiredService<IAssistantsClient>().GetAssistantsAsync(token))
                .Select(item => new WorkflowChoice(item.Id, item.Name)).ToArray(), value => fields["assistantId"].Text = value));
        }
        if (kind == "github_webhook") AddRepositoryDiscovery(panel, fields, token);
    }

    private void AddDeviceDiscovery(StackPanel panel, string kind, Dictionary<string, TextBox> fields, CancellationToken token)
    {
        var key = kind == DeviceKind ? "deviceId" : "id";
        var descriptor = kind == DeviceKind ? "action" : "event";
        void PickDevice(string value)
        {
            if (fields[key].Text == value) return;
            fields[key].Text = value;
            fields[descriptor].Text = "";
        }

        panel.Children.Add(new WorkflowChoicePicker("Choose trusted device", () => TrustedDevices(token, kind == "device_event"), PickDevice));
        if (kind == DeviceKind)
        {
            var slots = WorkflowDraftEditor.Parse(model.ResourceBindings);
            WorkflowChoicePicker.AddSlots(panel, slots, DeviceKind, PickDevice);
        }

        var descriptorPicker = new WorkflowChoicePicker("Choose advertised " + descriptor,
            () => DiscoverDescriptors(fields[key], descriptor == "event", token), value => fields[descriptor].Text = value);
        fields[key].TextChanged += (_, _) =>
        {
            descriptorPicker.InvalidateChoices();
            fields[descriptor].Text = "";
        };
        panel.Children.Add(descriptorPicker);
    }

    private async Task<IReadOnlyList<WorkflowChoice>> DiscoverDescriptors(TextBox deviceId, bool events, CancellationToken token)
    {
        var devices = await Services.GetRequiredService<IConnectedDevicesClient>().ListDevicesAsync(token);
        var id = deviceId.Text;
        if (id.StartsWith("slot:", StringComparison.Ordinal))
            id = WorkflowDraftEditor.Parse(model.ResourceBindings)[id[5..]]?["resourceId"]?.ToString() ?? "";
        var device = devices.FirstOrDefault(item => item.Id == id);
        if (device is null) return [];
        string? Label(string option) => events
            ? device.EventDescriptors?.Find(item => item.Event == option)?.Label
                ?? device.LatestConnection?.EventDescriptors?.Find(item => item.Event == option)?.Label
            : device.ActionDescriptors?.Find(item => item.Action == option)?.Label
                ?? device.LatestConnection?.ActionDescriptors?.Find(item => item.Action == option)?.Label;
        return WorkflowSourceCatalog.Advertised(device, events)
            .Select(option => new WorkflowChoice(option, Label(option) is { Length: > 0 } label ? label : option)).ToArray();
    }

    private static void AddRepositoryDiscovery(StackPanel panel, Dictionary<string, TextBox> fields, CancellationToken token)
    {
        panel.Children.Add(new WorkflowChoicePicker("Choose GitHub installation",
            () => DiscoverAccounts("github-installation", token), value => fields[InstallationIdKey].Text = value));
        var names = new Dictionary<string, string>();
        var repositoriesPicker = new WorkflowChoicePicker("Choose repository", async () =>
        {
            var installation = fields[InstallationIdKey].Text;
            if (installation.Length == 0) throw new InvalidOperationException("Choose a GitHub installation first.");
            var repositories = await Services.GetRequiredService<IIntegrationsClient>().GetGithubAppRepositoriesAsync(installation, token);
            names = repositories.ToDictionary(repo => repo.Id, repo => repo.FullName);
            return repositories.Select(repo => new WorkflowChoice(repo.Id, repo.FullName)).ToArray();
        }, id =>
        {
            fields["repositoryId"].Text = id;
            fields["repository"].Text = names[id];
        });
        fields[InstallationIdKey].TextChanged += (_, _) =>
        {
            repositoriesPicker.InvalidateChoices();
            fields["repositoryId"].Text = "";
            fields["repository"].Text = "";
        };
        panel.Children.Add(repositoriesPicker);
    }
}
