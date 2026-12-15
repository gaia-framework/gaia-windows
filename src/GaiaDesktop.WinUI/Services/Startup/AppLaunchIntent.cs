using GaiaDesktop.Shared.Services.ConnectedDevices;
using Microsoft.Windows.AppLifecycle;
using System;
using System.Linq;
using Windows.ApplicationModel.Activation;

namespace GaiaDesktop.WinUI.Services.Startup
{
    internal sealed class AppLaunchIntent
    {
        private AppLaunchIntent(bool background, bool startLocalAgent, bool push = false)
        {
            Background = background;
            StartLocalAgent = startLocalAgent;
            Push = push;
        }

        public bool Background { get; }
        public bool StartLocalAgent { get; }
        public bool Push { get; }

        private static AppLaunchIntent PushActivation { get; } = new(background: true, startLocalAgent: false, push: true);

        public bool HasAnyIntent => Background || StartLocalAgent;

        public static AppLaunchIntent Empty { get; } = new(false, false);

        public static AppLaunchIntent FromCommandLineArgs(string[]? args)
        {
            return args == null || args.Length == 0
                ? Empty
                : FromArguments(string.Join(' ', args));
        }

        public static AppLaunchIntent FromArguments(string? arguments)
        {
            if (HasFlag(arguments, "----WindowsAppRuntimePushServer:"))
                return PushActivation;

            return new AppLaunchIntent(
                HasFlag(arguments, "--background"),
                HasFlag(arguments, "--start-local-agent"));
        }

        public static AppLaunchIntent FromActivation(AppActivationArguments? activationArguments)
        {
            if (activationArguments?.Kind == ExtendedActivationKind.Push)
                return PushActivation;

            if (activationArguments?.Kind == ExtendedActivationKind.StartupTask
                && activationArguments.Data is IStartupTaskActivatedEventArgs startupTask
                && string.Equals(
                    startupTask.TaskId,
                    ILocalAgentStartupTaskService.LocalAgentStartupTaskId,
                    StringComparison.OrdinalIgnoreCase))
            {
                return new AppLaunchIntent(background: true, startLocalAgent: true);
            }

            if (activationArguments?.Kind == ExtendedActivationKind.Launch
                && activationArguments.Data is ILaunchActivatedEventArgs launchArguments)
            {
                return FromArguments(launchArguments.Arguments);
            }

            return FromArguments(null);
        }

        private static bool HasFlag(string? arguments, string flag)
        {
            if (string.IsNullOrWhiteSpace(arguments))
            {
                return false;
            }

            return arguments
                .Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Any(argument => string.Equals(argument, flag, StringComparison.OrdinalIgnoreCase));
        }
    }
}
