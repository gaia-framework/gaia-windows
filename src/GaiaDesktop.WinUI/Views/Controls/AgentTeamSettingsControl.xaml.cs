using System.ComponentModel;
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

    private CancellationTokenSource? pending;
    private AgentTeamSettingsViewModel? settings;
    private bool syncing;

    public bool DelegationEnabled
    {
        get => (bool)GetValue(DelegationEnabledProperty);
        set => SetValue(DelegationEnabledProperty, value);
    }

    public AgentTeamSettingsControl()
    {
        InitializeComponent();
        Loaded += Load;
        Unloaded += (_, _) => Detach();
    }

    private void Detach()
    {
        pending?.Cancel();
        if (settings != null) settings.PropertyChanged -= SettingsChanged;
        settings = null;
    }

    private async void Load(object sender, RoutedEventArgs args)
    {
        Detach();
        if (DataContext is not AgentTeamSettingsViewModel model) return;
        settings = model;
        settings.PropertyChanged += SettingsChanged;
        SyncMode();
        using var source = new CancellationTokenSource();
        pending = source;
        var services = App.Current.ServiceHost.Services;
        await model.LoadAsync(services.GetRequiredService<IAgentTeamsClient>(), source.Token,
            services.GetService<IAssistantService>());
        if (ReferenceEquals(pending, source)) pending = null;
    }

    private void SettingsChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName is nameof(settings.Available) or nameof(settings.UseTeam)) SyncMode();
    }

    private void SyncMode()
    {
        if (settings == null || syncing) return;
        syncing = true;
        var index = !DelegationEnabled ? 0 : settings.UseTeam ? 2 : 1;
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

    private void RemoveRole_Click(object sender, RoutedEventArgs args)
    {
        if (sender is Button { DataContext: TeamRoleEditor role }) settings?.RemoveRoleCommand.Execute(role);
    }
}
