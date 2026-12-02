using System;
using System.Threading.Tasks;
using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using Gaia.Sdk.Contracts.Services.Common;
using GaiaDesktop.Shared.Services.Common;
using GaiaDesktop.Shared.Services.ConnectedDevices;
using GaiaDesktop.WinUI.Services.Tray;

namespace GaiaDesktop.WinUI.ViewModels
{
    public sealed class TrayIconViewModel : CommunityToolkit.Mvvm.ComponentModel.ObservableObject, IDisposable
    {
        private readonly ITrayIconService _trayIconService;
        private readonly ILocalAgentProcessService _localAgentProcessService;
        private readonly ILocalAgentStartOptionsProvider _localAgentStartOptionsProvider;
        private readonly IDispatcherService _dispatcherService;
        private readonly ILoggerService _loggerService;
        private readonly AsyncRelayCommand _startLocalAgentCommand;
        private readonly AsyncRelayCommand _stopLocalAgentCommand;
        private readonly IAsyncRelayCommand _quitCommand;
        private bool _isDisposed;
        private LocalAgentProcessStateChangedEventArgs? _lastStateChangedEvent;

        public TrayIconViewModel(
            ITrayIconService trayIconService,
            ILocalAgentProcessService localAgentProcessService,
            ILocalAgentStartOptionsProvider localAgentStartOptionsProvider,
            IDispatcherService dispatcherService,
            ILoggerService loggerService)
        {
            _trayIconService = trayIconService;
            _localAgentProcessService = localAgentProcessService;
            _localAgentStartOptionsProvider = localAgentStartOptionsProvider;
            _dispatcherService = dispatcherService;
            _loggerService = loggerService;

            OpenGaiaCommand = new CommunityToolkit.Mvvm.Input.RelayCommand(_trayIconService.ShowMainWindow);
            OpenConnectedDevicesCommand = new CommunityToolkit.Mvvm.Input.RelayCommand(_trayIconService.OpenConnectedDevices);
            _startLocalAgentCommand = new AsyncRelayCommand(StartLocalAgentAsync, CanStartLocalAgent);
            _stopLocalAgentCommand = new AsyncRelayCommand(StopLocalAgentAsync, CanStopLocalAgent);
            _quitCommand = new AsyncRelayCommand(_trayIconService.QuitAsync);

            _localAgentProcessService.StateChanged += LocalAgentProcessService_StateChanged;
        }

        public ICommand OpenGaiaCommand { get; }
        public ICommand OpenConnectedDevicesCommand { get; }
        public ICommand StartLocalAgentCommand => _startLocalAgentCommand;
        public ICommand StopLocalAgentCommand => _stopLocalAgentCommand;
        public ICommand QuitCommand => _quitCommand;

        public string LocalAgentStatusText => $"Local Agent: {MapLocalAgentState(_localAgentProcessService.State, _lastStateChangedEvent)}";

        public string ToolTipText => $"GAIA Desktop - {LocalAgentStatusText}";

        private async Task StartLocalAgentAsync()
        {
            var result = await _localAgentProcessService.StartAsync(_localAgentStartOptionsProvider.GetSavedOptions());

            if (!result.Success)
            {
                _loggerService.Warn($"Tray Local Agent start failed: {result.Message}");
            }
        }

        private Task StopLocalAgentAsync()
        {
            return _localAgentProcessService.StopAsync();
        }

        private bool CanStartLocalAgent()
        {
            return _localAgentProcessService.State is LocalAgentProcessState.Stopped or LocalAgentProcessState.Error;
        }

        private bool CanStopLocalAgent()
        {
            return _localAgentProcessService.State is LocalAgentProcessState.Running or LocalAgentProcessState.Starting or LocalAgentProcessState.Reconnecting or LocalAgentProcessState.Error;
        }

        private void LocalAgentProcessService_StateChanged(object? sender, LocalAgentProcessStateChangedEventArgs e)
        {
            _lastStateChangedEvent = e;
            _ = _dispatcherService.RunOnUIThreadAsync(RefreshState);
        }

        private void RefreshState()
        {
            OnPropertyChanged(nameof(LocalAgentStatusText));
            OnPropertyChanged(nameof(ToolTipText));
            _startLocalAgentCommand.NotifyCanExecuteChanged();
            _stopLocalAgentCommand.NotifyCanExecuteChanged();
        }

        private static string MapLocalAgentState(LocalAgentProcessState state, LocalAgentProcessStateChangedEventArgs? lastEvent)
        {
            if (lastEvent?.Severity is LocalAgentProcessSeverity.Warning or LocalAgentProcessSeverity.Error)
            {
                return lastEvent.Reason switch
                {
                    LocalAgentProcessReason.AuthFailed or LocalAgentProcessReason.AuthMissing => "Needs sign-in",
                    LocalAgentProcessReason.BackendUnreachable => "Backend unreachable",
                    LocalAgentProcessReason.HelperMissing => "Unavailable",
                    LocalAgentProcessReason.DeviceRevoked => "Device revoked",
                    LocalAgentProcessReason.SessionExpired => "Session expired",
                    LocalAgentProcessReason.SessionVerificationFailed => "Session verify failed",
                    LocalAgentProcessReason.WebSocketClosed => "Disconnected",
                    LocalAgentProcessReason.WebSocketError => "WebSocket error",
                    LocalAgentProcessReason.ProcessExited => "Exited unexpectedly",
                    _ => "Needs attention",
                };
            }

            return state switch
            {
                LocalAgentProcessState.Unavailable => "Unavailable",
                LocalAgentProcessState.Starting => "Starting",
                LocalAgentProcessState.Running => "Running",
                LocalAgentProcessState.Reconnecting => "Reconnecting",
                LocalAgentProcessState.Stopping => "Stopping",
                LocalAgentProcessState.Error => "Needs attention",
                _ => "Stopped",
            };
        }

        public void Dispose()
        {
            if (_isDisposed)
            {
                return;
            }

            _isDisposed = true;
            _localAgentProcessService.StateChanged -= LocalAgentProcessService_StateChanged;
        }
    }
}
