#nullable enable
using System;
using GaiaDesktop.Shared.Models.Notifications;
using System.Threading;
using System.Threading.Tasks;
using Gaia.Sdk.Contracts.Models.Notifications;
using Gaia.Sdk.Contracts.Services.Common;
using GaiaDesktop.Shared.Services.Common;
using GaiaDesktop.Shared.Services.Notifications;
using Microsoft.Windows.PushNotifications;

namespace GaiaDesktop.Services.WinUI.Notification
{
    public class WindowsPushChannelService : IWindowsPushChannelService, IInsightPushEvents, IActivityPushEvents
    {
        private readonly IAppSettingsService _appSettingsService;
        private readonly ILoggerService _loggerService;
        private bool _isRegistered;

        public WindowsPushChannelService(
            IAppSettingsService appSettingsService,
            ILoggerService loggerService)
        {
            _appSettingsService = appSettingsService;
            _loggerService = loggerService;
        }

        public event Func<string, Task>? InsightReceived;

        public event Func<string, Task>? ActivityReceived;

        public bool IsSupported => PushNotificationManager.IsSupported();

        public void Initialize()
        {
            if (IsSupported && Guid.TryParse(_appSettingsService.GetSetting("Notifications:WindowsPush:ObjectId"), out _))
                EnsureRegistered();
        }

        public async Task<WindowsPushChannelInfo?> TryCreateChannelAsync(CancellationToken cancellationToken = default)
        {
            if (!IsSupported)
            {
                return null;
            }

            var remoteIdValue = _appSettingsService.GetSetting("Notifications:WindowsPush:ObjectId");
            if (!Guid.TryParse(remoteIdValue, out var remoteId))
            {
                return null;
            }

            EnsureRegistered();

            try
            {
                var createChannelResult = await PushNotificationManager.Default.CreateChannelAsync(remoteId).AsTask(cancellationToken);
                if (createChannelResult == null || createChannelResult.Status != PushNotificationChannelStatus.CompletedSuccess)
                {
                    return null;
                }

                return new WindowsPushChannelInfo
                {
                    Uri = createChannelResult.Channel.Uri.ToString(),
                    ExpiresAt = createChannelResult.Channel.ExpirationTime,
                };
            }
            catch (Exception ex)
            {
                _loggerService.Warn($"Failed to create Windows push channel: {ex.Message}");
                return null;
            }
        }

        private void EnsureRegistered()
        {
            if (_isRegistered)
            {
                return;
            }

            PushNotificationManager.Default.PushReceived += OnPushReceived;
            try
            {
                PushNotificationManager.Default.Register();
            }
            catch
            {
                PushNotificationManager.Default.PushReceived -= OnPushReceived;
                throw;
            }
            _isRegistered = true;
        }

        public Task ReceiveAsync(ReadOnlyMemory<byte> payload)
        {
            if (InsightPush.AssignmentNotificationId(payload) is { } notice && ActivityReceived is { } activity)
                return activity(notice);

            return InsightPush.NotificationId(payload) is { } id && InsightReceived is { } receive
                ? receive(id) : Task.CompletedTask;
        }

        private async void OnPushReceived(PushNotificationManager sender, PushNotificationReceivedEventArgs args)
        {
            try
            {
                await ReceiveAsync(args.Payload);
            }
            catch (Exception)
            {
                _loggerService.Warn("Failed to process Windows push payload.");
            }
        }
    }
}
