using Gaia.Sdk.Contracts.Dto.Conversations;
using GaiaDesktop.Shared.Enums;
using GaiaDesktop.Shared.Services.Common.Navigation;
using Gaia.Sdk.Contracts.Services.ConnectedDevices;
using GaiaDesktop.Shared.Services.ConnectedDevices;
using GaiaDesktop.Shared.Services.Conversations;
using GaiaDesktop.Shared.ViewModels.ConnectedDevices;
using GaiaDesktop.WinUI.Views.Dialogs;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System;
using System.Threading.Tasks;

namespace GaiaDesktop.WinUI.Views.Controls;

public sealed partial class RealtimeMediaFleetView : UserControl, IDisposable
{
    public event EventHandler<string>? DeviceRequested;
    private void Device_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: RealtimeMediaSourceViewModel row }) DeviceRequested?.Invoke(this, row.DeviceId);
    }
    private bool _viewerOpen;
    private RealtimeMediaDialog? _viewerDialog;
    private RealtimeMediaFleetViewModel? _viewModel;
    public static readonly DependencyProperty IsActiveProperty = DependencyProperty.Register(nameof(IsActive), typeof(bool), typeof(RealtimeMediaFleetView), new PropertyMetadata(false, ActiveChanged));
    public bool IsActive { get => (bool)GetValue(IsActiveProperty); set => SetValue(IsActiveProperty, value); }
    public RealtimeMediaFleetView()
    {
        InitializeComponent();
        Loaded += (_, _) => UpdateActive();
        Unloaded += (_, _) => Release();
    }
    private static void ActiveChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args) => ((RealtimeMediaFleetView)sender).UpdateActive();
    private void UpdateActive()
    {
        if (!IsLoaded || !IsActive) { Release(); return; }
        if (_viewModel != null) return;
        var services = App.Current.ServiceHost.Services;
        _viewModel = new RealtimeMediaFleetViewModel(services.GetRequiredService<IRealtimeMediaService>(), services.GetRequiredService<IConnectedDevicesService>());
        DataContext = _viewModel;
        _ = _viewModel.PollAsync();
    }
    private void Release() { _viewerDialog?.Hide(); _viewModel?.Dispose(); _viewModel = null; DataContext = null; }
    public void Dispose() => Release();
    private async Task ActAsync(object sender, Func<RealtimeMediaFleetViewModel, RealtimeMediaSourceViewModel, Task> action)
    {
        if (_viewModel != null && sender is FrameworkElement { DataContext: RealtimeMediaSourceViewModel row }) await action(_viewModel, row);
    }
    private async void Refresh_Click(object sender, RoutedEventArgs e) { if (_viewModel != null) await _viewModel.RefreshAsync(); }
    private async void Start_Click(object sender, RoutedEventArgs e) => await ActAsync(sender, (vm, row) => vm.StartAsync(row));
    private async void Snapshot_Click(object sender, RoutedEventArgs e) => await ActAsync(sender, (vm, row) => vm.SnapshotAsync(row));
    private async void Record_Click(object sender, RoutedEventArgs e) => await ActAsync(sender, (vm, row) => vm.RecordAsync(row));
    private async void Finish_Click(object sender, RoutedEventArgs e) => await ActAsync(sender, (vm, row) => vm.FinishRecordingAsync(row));
    private async void Analyze_Click(object sender, RoutedEventArgs e) => await ActAsync(sender, (vm, row) => vm.AnalyzeAsync(row));
    private async void Stop_Click(object sender, RoutedEventArgs e) => await ActAsync(sender, (vm, row) => vm.StopAsync(row));
    private async void View_Click(object sender, RoutedEventArgs e)
    {
        if (_viewerOpen || sender is not FrameworkElement { DataContext: RealtimeMediaSourceViewModel row } || row.Session == null) return;
        _viewerOpen = true;
        try
        {
            _viewerDialog = new RealtimeMediaDialog(row.Session.Id, row.Title) { XamlRoot = XamlRoot };
            await _viewerDialog.ShowAsync();
        }
        catch { _viewModel?.ReportError("The live viewer could not open. Close any other dialog and try again."); }
        finally { _viewerDialog?.Dispose(); _viewerDialog = null; _viewerOpen = false; }
    }
    private void Media_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string mediaId } && !string.IsNullOrEmpty(mediaId))
            App.Current.ServiceHost.Services.GetRequiredService<INavigationService>().NavigateTo(NavigationPageKeys.LibraryPage, mediaId);
    }
    private async void Conversation_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: RealtimeMediaSourceViewModel row } || row.Analysis?.ConversationId is not string conversationId) return;
        try
        {
            var services = App.Current.ServiceHost.Services;
            var conversation = await services.GetRequiredService<IConversationService>().GetConversationByIdAsync(conversationId);
            if (conversation != null && IsLoaded) services.GetRequiredService<INavigationService>().NavigateTo(NavigationPageKeys.ChatPage, ConversationDto.FromConversation(conversation));
        }
        catch { _viewModel?.ReportError("The analysis conversation could not be opened. Refresh its status and try again."); }
    }
}
