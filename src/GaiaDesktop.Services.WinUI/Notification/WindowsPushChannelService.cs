#nullable enable
using System;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Gaia.Sdk.Contracts.Models.Notifications;
using Gaia.Sdk.Contracts.Services.Common;
using GaiaDesktop.Shared.Services.Common;
using GaiaDesktop.Shared.Services.Notifications;
using Microsoft.Windows.PushNotifications;

namespace GaiaDesktop.Services.WinUI.Notification
{
    public class WindowsPushChannelService : IWindowsPushChannelService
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

        public bool IsSupported => PushNotificationManager.IsSupported();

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
            PushNotificationManager.Default.Register();
            _isRegistered = true;
        }

        private void OnPushReceived(PushNotificationManager sender, PushNotificationReceivedEventArgs args)
        {
            try
            {
                var payload = args.Payload;
                var payloadText = payload == null || payload.Length == 0
                    ? string.Empty
                    : Encoding.UTF8.GetString(payload);

                if (!string.IsNullOrWhiteSpace(payloadText))
                {
                    _loggerService.Info($"Windows push payload received: {payloadText}");
                }
            }
            catch (Exception ex)
            {
                _loggerService.Warn($"Failed to process Windows push payload: {ex.Message}");
            }
        }
    }
}