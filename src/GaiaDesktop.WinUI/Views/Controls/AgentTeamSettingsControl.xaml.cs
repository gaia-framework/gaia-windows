using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;
using GaiaDesktop.Shared.Services.Models;
using System.Threading;
using Gaia.Sdk.Subagents;
using GaiaDesktop.Shared.Services.Assistants;
using GaiaDesktop.Shared.ViewModels.Subagents;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GaiaDesktop.WinUI.Views.Controls;

public sealed partial class AgentTeamSettingsControl : UserControl
{
    public static readonly DependencyProperty DelegationEnabledProperty = DependencyProperty.Register(
        nameof(DelegationEnabled), typeof(bool), typeof(AgentTeamSettingsControl),
        new PropertyMetadata(false, (sender, _) => ((AgentTeamSettingsControl)sender).SyncMode()));

    private Task<List<string>>? modelCatalog;
    private CancellationTokenSource? pending;
    private CancellationTokenSource? loadingProjects;
    private AgentTeamSettingsViewModel? settings;
    private bool syncing;

    public bool DelegationEnabled
    {
        get => (bool)GetValue(DelegationEnabledProperty);
        set => SetValue(DelegationEnabledProperty, value);
    }

    public bool Management { get; set; }

    public AgentTeamSettingsControl()
    {
        InitializeComponent();
        Loaded += Load;
        Unloaded += (_, _) => Detach();
    }

    private void Detach()
    {
        modelCatalog = null;
        pending?.Cancel();
        loadingProjects?.Cancel();
        loadingProjects = null;
        if (settings != null) settings.PropertyChanged -= SettingsChanged;
        settings = null;
    }

    private async void Load(object sender, RoutedEventArgs args)
    {
        Detach();
        if (DataContext is not AgentTeamSettingsViewModel model) return;
        settings = model;
        if (Management)
        {
            ModePicker.Visibility = Visibility.Collapsed;
            TeamChooser.Visibility = Visibility.Collapsed;
            Library.Visibility = Visibility.Visible;
            Help.Visibility = Visibility.Collapsed;
            model.UseTeam = true;
            DelegationEnabled = true;
        }
        settings.PropertyChanged += SettingsChanged;
        SyncMode();
        using var source = new CancellationTokenSource();
        pending = source;
        var services = App.Current.ServiceHost.Services;
        await model.LoadAsync(services.GetRequiredService<IAgentTeamsClient>(), source.Token,
            services.GetService<IAssistantService>());
        if (Management && !model.Available && !source.IsCancellationRequested)
        {
            Help.Text = "Agent Teams is unavailable on this deployment.";
            Help.Visibility = Visibility.Visible;
        }
        if (Management && model.SavedTeams.Any(item => item.Preset.ProjectId != null) && !source.IsCancellationRequested)
            await model.LoadProjectsAsync(services.GetRequiredService<Gaia.Sdk.Projects.ProjectsClient>(), source.Token);
        if (ReferenceEquals(pending, source)) pending = null;
    }

    private void SettingsChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName is nameof(settings.Available) or nameof(settings.UseTeam)) SyncMode();
        if (args.PropertyName == nameof(settings.Editing) && settings?.Editing == true)
            DispatcherQueue.TryEnqueue(() =>
            {
                if (settings?.Editing == true) TeamName.Focus(FocusState.Programmatic);
            });
        if (args.PropertyName == nameof(settings.Notice) && settings?.Editing == true && !string.IsNullOrEmpty(settings.Notice))
            DispatcherQueue.TryEnqueue(() => NoticeText.StartBringIntoView());
    }

    private void OpenSavedTeam(object sender, RoutedEventArgs args)
    {
        if (settings == null || sender is not Button { DataContext: TeamLibraryItem item }) return;
        settings.Selected = item.Preset;
        settings.EditPresetCommand.Execute(null);
    }

    private void SyncMode()
    {
        if (settings == null || syncing) return;
        syncing = true;
        int index;
        if (!DelegationEnabled)
            index = 0;
        else if (settings.UseTeam)
            index = 2;
        else
            index = 1;
        TeamOption.Visibility = settings.Available || index == 2 ? Visibility.Visible : Visibility.Collapsed;
        TeamOption.IsEnabled = settings.Available;
        ModePicker.SelectedIndex = index;
        TeamPanel.Visibility = index == 2 && settings.Available ? Visibility.Visible : Visibility.Collapsed;
        Help.Text = index switch
        {
            2 => "The lead can plan tasks, assign roles and review results. Teamwork can use more model requests.",
            1 => "The lead can delegate individual tasks to subagents.",
            _ => "Only the lead responds. No tasks are delegated."
        };
        syncing = false;
    }

    private void ModeChanged(object sender, SelectionChangedEventArgs args)
    {
        if (syncing || settings == null || ModePicker.SelectedIndex < 0) return;
        var index = ModePicker.SelectedIndex;
        if (index == 2 && !settings.Available) return;
        syncing = true;
        settings.UseTeam = index == 2;
        DelegationEnabled = index != 0;
        syncing = false;
        SyncMode();
    }

    private async void OpenFallbacks(Expander sender, ExpanderExpandingEventArgs args)
    {
        if (sender.DataContext is not TeamRoleEditor { SupportsFallbacks: true } role) return;
        var service = App.Current.ServiceHost.Services.GetRequiredService<IModelManagerService>();
        var catalog = modelCatalog ??= service.FetchModelsFromApi();
        try
        {
            var ids = await catalog;
            if (catalog != modelCatalog || sender.DataContext != role) return;
            role.LoadModels(ids.Select(service.FindModel).OfType<Gaia.Sdk.Contracts.Models.Model.ModelInfo>());
            if (ids.Count == 0) modelCatalog = null;
        }
        catch (Exception)
        {
            if (catalog == modelCatalog)
            {
                modelCatalog = null;
                role.LoadModels([]);
            }
        }
    }

    private void OpenProjects(object sender, object args)
    {
        if (settings == null || loadingProjects != null) return;

        var projects = App.Current.ServiceHost.Services.GetRequiredService<Gaia.Sdk.Projects.ProjectsClient>();
        _ = LoadProjectChoicesAsync(settings, projects);
    }

    private async Task LoadProjectChoicesAsync(AgentTeamSettingsViewModel model, Gaia.Sdk.Projects.ProjectsClient projects)
    {
        using var source = new CancellationTokenSource();
        loadingProjects = source;
        try
        {
            await model.LoadProjectsAsync(projects, source.Token);
        }
        finally
        {
            if (ReferenceEquals(loadingProjects, source)) loadingProjects = null;
        }
    }

    private void RemoveTask_Click(object sender, RoutedEventArgs args)
    {
        if (sender is Button { DataContext: TeamTemplateTaskEditor task }) settings?.RemoveTemplateTaskCommand.Execute(task);
    }

    private void RemoveRole_Click(object sender, RoutedEventArgs args)
    {
        if (sender is Button { DataContext: TeamRoleEditor role }) settings?.RemoveRoleCommand.Execute(role);
    }
}
