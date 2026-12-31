using System;
using System.Threading.Tasks;
using System.Threading;
using Gaia.Sdk.Contracts.Services.Common;
using GaiaDesktop.Shared.Services.Common;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;
using Microsoft.Windows.AppNotifications;
using Microsoft.Windows.PushNotifications;
using GaiaDesktop.Shared.Services.Notifications;
using WinRT.Interop;
using GaiaDesktop.Shared.Services.Auth;
using GaiaDesktop.Shared.Services.ConnectedDevices;
using GaiaDesktop.WinUI.Services;
using GaiaDesktop.WinUI.Services.Startup;
using GaiaDesktop.WinUI.Services.Tray;

namespace GaiaDesktop.WinUI
{
    public partial class App : Application, IDisposable
    {
        public IHost ServiceHost { get; set; }
        public new static App Current => (App)Application.Current;
        public static Window? MainWindow { get; private set; }

        private CancellationTokenSource? _backgroundLocalAgentStartCts;
        private readonly TaskCompletionSource _notificationsReady = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private bool _disposed;

        public App()
        {
            this.InitializeComponent();

            ServiceHost = ServiceConfiguration.BuildServiceHost();
            AppDomain.CurrentDomain.UnhandledException += CurrentDomain_UnhandledException;
            TaskScheduler.UnobservedTaskException += TaskScheduler_UnobservedTaskException;

            AppInstance.GetCurrent().Activated += OnAppActivated;
        }

        protected override async void OnLaunched(Microsoft.UI.Xaml.LaunchActivatedEventArgs args)
        {
            var launchIntent = AppLaunchIntent.FromArguments(args.Arguments);

            if (!launchIntent.HasAnyIntent)
            {
                launchIntent = Program.InitialLaunchIntent;
            }

            try
            {
                if (MainWindow == null)
                {
                    MainWindow = new MainWindow();
                    if (!launchIntent.Push)
                        MainWindow.Activate();
                    await InitializeApplication();
                }

                (MainWindow as MainWindow)?.NavigateToInitialPage();
                InitializeNotifications();
                await ApplyLaunchIntentSafelyAsync(launchIntent);
            }
            catch (Exception ex)
            {
                LogException("Launch", ex);

                if (launchIntent.Background)
                {
                    var trayIconService = ServiceHost.Services.GetService<ITrayIconService>();
                    trayIconService?.HideMainWindowToTray();
                }
            }
        }

        // Handle subsequent activation events (from forwarded activations).
        private void OnAppActivated(object? sender, AppActivationArguments args)
        {
            if (args.Kind is ExtendedActivationKind.Push or ExtendedActivationKind.AppNotification)
            {
                _ = RouteNotificationAsync(args);
                return;
            }

            var launchIntent = AppLaunchIntent.FromActivation(args);
            if (launchIntent.Push)
                return;

            var deepLinkService = ServiceHost.Services.GetRequiredService<IDeepLinkService>();

            if (MainWindow != null)
            {
                deepLinkService.HandleActivation(args, MainWindow);
            }

            var trayIconService = ServiceHost.Services.GetService<ITrayIconService>();

            if (launchIntent.Background)
            {
                trayIconService?.HideMainWindowToTray();
            }
            else
            {
                trayIconService?.ShowMainWindow();

                var windowManagerService = ServiceHost.Services.GetRequiredService<IWindowManagerService>();
                windowManagerService.BringToForeground();
            }

            _ = ApplyLaunchIntentSafelyAsync(launchIntent);
        }

        private void CurrentDomain_UnhandledException(object sender, System.UnhandledExceptionEventArgs e)
        {
            if (e.ExceptionObject is Exception ex)
            {
                LogException("Unhandled Exception", ex);
            }
        }

        private void TaskScheduler_UnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
        {
            LogException("Unobserved Task Exception", e.Exception);
            e.SetObserved();
        }

        private void LogException(string context, Exception ex)
        {
            var logger = ServiceHost?.Services.GetService<ILoggerService>();
            logger?.Error(ex, context);

            Console.WriteLine($"[{context}] {ex.Message}");
            Console.WriteLine($"Stack Trace: {ex.StackTrace}");
        }

        private async Task InitializeApplication()
        {
            if (MainWindow == null)
            {
                throw new InvalidOperationException("The main window must exist before application services are initialized.");
            }

            var windowHandleService = ServiceHost.Services.GetRequiredService<IWindowHandleService>();
            windowHandleService.SetWindowHandle(WindowNative.GetWindowHandle(MainWindow));

            ConfigureLogger();

            var authService = ServiceHost.Services.GetRequiredService<IAuthService>();
            await authService.InitializeAsync();
        }

        private void InitializeNotifications()
        {
            try
            {
                ServiceHost.Services.GetRequiredService<IWindowsPushChannelService>().Initialize();
            }
            catch (Exception ex)
            {
                LogException("Windows push setup", ex);
            }

            try
            {
                ServiceHost.Services.GetRequiredService<IAppNotificationService>().Initialize();
                // Both COM handlers must be registered before reading the cold activation.
                _ = RouteNotificationAsync(AppInstance.GetCurrent().GetActivatedEventArgs());
            }
            catch (InvalidOperationException ex)
            {
                LogException("Windows notification setup", ex);
            }
            finally
            {
                _notificationsReady.TrySetResult();
            }
        }

        private async Task RouteNotificationAsync(AppActivationArguments args)
        {
            try
            {
                if (args.Kind == ExtendedActivationKind.Push && args.Data is PushNotificationReceivedEventArgs push)
                {
                    var deferral = push.GetDeferral();
                    try
                    {
                        await _notificationsReady.Task;
                        await ServiceHost.Services.GetRequiredService<IWindowsPushChannelService>().ReceiveAsync(push.Payload);
                    }
                    finally
                    {
                        deferral.Complete();
                    }
                }
                else if (args.Kind == ExtendedActivationKind.AppNotification && args.Data is AppNotificationActivatedEventArgs click)
                {
                    await _notificationsReady.Task;
                    await ServiceHost.Services.GetRequiredService<IAppNotificationService>().ActivateAsync(click.Argument);
                }
            }
            catch (Exception)
            {
                ServiceHost.Services.GetService<ILoggerService>()?.Warn("Could not process Windows notification activation.");
            }
        }

        private async Task ApplyLaunchIntentAsync(AppLaunchIntent launchIntent)
        {
            if (launchIntent.StartLocalAgent)
            {
                if (launchIntent.Background)
                {
                    StartBackgroundLocalAgentWithRetry();
                }
                else
                {
                    await StartLocalAgentOnceAsync(CancellationToken.None);
                }
            }

            if (launchIntent.Background)
            {
                var trayIconService = ServiceHost.Services.GetService<ITrayIconService>();
                trayIconService?.HideMainWindowToTray();
            }
        }

        private void StartBackgroundLocalAgentWithRetry()
        {
            _backgroundLocalAgentStartCts?.Cancel();
            _backgroundLocalAgentStartCts?.Dispose();
            _backgroundLocalAgentStartCts = new CancellationTokenSource();
            var cancellationToken = _backgroundLocalAgentStartCts.Token;

            _ = Task.Run(async () =>
            {
                var logger = ServiceHost.Services.GetService<ILoggerService>();
                logger?.Info("Background Local Agent start requested.");

                try
                {
                    for (var attempt = 1; !cancellationToken.IsCancellationRequested; attempt++)
                    {
                        var result = await StartLocalAgentOnceAsync(cancellationToken);

                        if (result.Success)
                        {
                            logger?.Info($"Background Local Agent start succeeded on attempt {attempt}.");
                            return;
                        }

                        logger?.Warn($"Background Local Agent start attempt {attempt} failed: {result.Message}");

                        if (IsPermanentLocalAgentStartFailure(result.Message))
                        {
                            return;
                        }

                        await Task.Delay(TimeSpan.FromSeconds(30), cancellationToken);
                    }
                }
                catch (OperationCanceledException)
                {
                    logger?.Debug("Background Local Agent start retry loop cancelled.");
                }
                catch (Exception ex)
                {
                    logger?.Error(ex, "Background Local Agent start retry loop failed.");
                }
            }, cancellationToken);
        }

        private async Task<LocalAgentStartResult> StartLocalAgentOnceAsync(CancellationToken cancellationToken)
        {
            var optionsProvider = ServiceHost.Services.GetRequiredService<ILocalAgentStartOptionsProvider>();
            var localAgentProcessService = ServiceHost.Services.GetRequiredService<ILocalAgentProcessService>();

            return await localAgentProcessService.StartAsync(optionsProvider.GetSavedOptions(), cancellationToken);
        }

        private static bool IsPermanentLocalAgentStartFailure(string message)
        {
            return message.Contains("Sign in", StringComparison.OrdinalIgnoreCase)
                || message.Contains("not available", StringComparison.OrdinalIgnoreCase)
                || message.Contains("runtime was not found", StringComparison.OrdinalIgnoreCase);
        }

        private async Task ApplyLaunchIntentSafelyAsync(AppLaunchIntent launchIntent)
        {
            try
            {
                await ApplyLaunchIntentAsync(launchIntent);
            }
            catch (Exception ex)
            {
                LogException("Launch Intent", ex);
            }
        }

        private void ConfigureLogger()
        {
            var logger = ServiceHost.Services.GetService<ILoggerService>();
            logger?.Info("Starting GaiaDesktop.WinUI...");
        }

        public void Dispose()
        {
            Dispose(true);
            GC.SuppressFinalize(this);
        }

        protected virtual void Dispose(bool disposing)
        {
            if (!disposing || _disposed)
            {
                return;
            }

            _disposed = true;
            AppDomain.CurrentDomain.UnhandledException -= CurrentDomain_UnhandledException;
            TaskScheduler.UnobservedTaskException -= TaskScheduler_UnobservedTaskException;
            AppInstance.GetCurrent().Activated -= OnAppActivated;

            _backgroundLocalAgentStartCts?.Cancel();
            _backgroundLocalAgentStartCts?.Dispose();
            _backgroundLocalAgentStartCts = null;

            ServiceHost.Dispose();
        }

    }
}
