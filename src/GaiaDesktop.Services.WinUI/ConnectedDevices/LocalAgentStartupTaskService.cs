using Gaia.Sdk.Contracts.Services.Common;
using GaiaDesktop.Shared.Services.ConnectedDevices;
using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Windows.ApplicationModel;

namespace GaiaDesktop.Services.WinUI.ConnectedDevices
{
    public sealed class LocalAgentStartupTaskService : ILocalAgentStartupTaskService
    {
        private const string LegacyScheduledTaskName = @"\GAIA\Desktop Local Agent";
        private static readonly TimeSpan LegacyCleanupTimeout = TimeSpan.FromSeconds(10);

        private readonly ILoggerService _loggerService;

        public LocalAgentStartupTaskService(ILoggerService loggerService)
        {
            _loggerService = loggerService;
        }

        public async Task<bool> IsEnabledAsync()
        {
            _ = TryDeleteLegacyScheduledTaskAsync();
            return await ReadStartupRegistrationAsync();
        }

        // Identity handoff probes must not trigger scheduled-task cleanup.
        public async Task<bool> ReadStartupRegistrationAsync()
        {
            var startupTask = await GetStartupTaskAsync();
            return startupTask.State == StartupTaskState.Enabled;
        }

        public async Task EnableAsync()
        {
            _ = TryDeleteLegacyScheduledTaskAsync();

            var startupTask = await GetStartupTaskAsync();
            if (startupTask.State == StartupTaskState.Enabled)
            {
                return;
            }

            if (startupTask.State == StartupTaskState.DisabledByUser)
            {
                throw new InvalidOperationException("Local Agent startup is disabled in Windows Startup apps. Re-enable it in Windows Settings or Task Manager, then try again.");
            }

            if (startupTask.State == StartupTaskState.DisabledByPolicy)
            {
                throw new InvalidOperationException("Local Agent startup is blocked by Windows policy.");
            }

            var state = await startupTask.RequestEnableAsync();
            if (state != StartupTaskState.Enabled)
            {
                throw new InvalidOperationException(GetEnableFailureMessage(state));
            }
        }

        public async Task DisableAsync()
        {
            _ = TryDeleteLegacyScheduledTaskAsync();

            var startupTask = await GetStartupTaskAsync();
            if (startupTask.State == StartupTaskState.Enabled)
            {
                startupTask.Disable();
            }
        }

        private static string GetEnableFailureMessage(StartupTaskState state)
        {
            return state switch
            {
                StartupTaskState.DisabledByUser => "Local Agent startup was disabled in Windows Startup apps. Re-enable it in Windows Settings or Task Manager, then try again.",
                StartupTaskState.DisabledByPolicy => "Local Agent startup is blocked by Windows policy.",
                _ => "Could not enable Local Agent startup at Windows login.",
            };
        }

        private static async Task<StartupTask> GetStartupTaskAsync()
        {
            try
            {
                return await StartupTask.GetAsync(ILocalAgentStartupTaskService.LocalAgentStartupTaskId);
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException
                || ex is InvalidOperationException
                || ex is ArgumentException
                || ex is NotImplementedException
                || ex is TypeLoadException
                || ex is global::System.Runtime.InteropServices.COMException)
            {
                throw new InvalidOperationException(
                    "Local Agent startup at Windows login is only available when GAIA Desktop is running as an installed packaged app.",
                    ex);
            }
        }

        private async Task TryDeleteLegacyScheduledTaskAsync()
        {
            try
            {
                using var process = new Process
                {
                    StartInfo = new ProcessStartInfo
                    {
                        FileName = Path.GetFullPath("schtasks.exe", Environment.SystemDirectory),
                        UseShellExecute = false,
                        CreateNoWindow = true,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                    },
                };

                process.StartInfo.ArgumentList.Add("/Delete");
                process.StartInfo.ArgumentList.Add("/TN");
                process.StartInfo.ArgumentList.Add(LegacyScheduledTaskName);
                process.StartInfo.ArgumentList.Add("/F");

                process.Start();

                using var cts = new CancellationTokenSource(LegacyCleanupTimeout);
                await process.WaitForExitAsync(cts.Token);

                if (process.ExitCode == 0)
                {
                    _loggerService.Info("Removed legacy Local Agent scheduled task.");
                }
            }
            catch (OperationCanceledException)
            {
                _loggerService.Warn("Timed out while removing legacy Local Agent scheduled task.");
            }
            catch (Exception ex)
            {
                _loggerService.Debug($"Could not remove legacy Local Agent scheduled task: {ex.Message}");
            }
        }
    }
}
