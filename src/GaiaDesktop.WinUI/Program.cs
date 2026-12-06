using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;
using GaiaDesktop.WinUI.Services.Startup;
using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace GaiaDesktop.WinUI
{
    public class Program
    {
        internal static AppLaunchIntent InitialLaunchIntent { get; private set; } = AppLaunchIntent.Empty;

        // Documentation for Single-Instance applications: https://learn.microsoft.com/en-us/windows/apps/windows-app-sdk/applifecycle/applifecycle-single-instance
        [STAThread]
        static int Main(string[] args)
        {
            InitialLaunchIntent = AppLaunchIntent.FromCommandLineArgs(args);
            WinRT.ComWrappersSupport.InitializeComWrappers();
            bool isRedirect = DecideRedirection();

            if (!isRedirect)
            {
                Application.Start((p) =>
                {
                    var context = new DispatcherQueueSynchronizationContext(
                        DispatcherQueue.GetForCurrentThread());
                    SynchronizationContext.SetSynchronizationContext(context);
                    _ = new App();
                });
            }

            return 0;
        }

        private static bool DecideRedirection()
        {
            AppInstance keyInstance = AppInstance.FindOrRegisterForKey(Services.ServiceConfiguration.UsesReleaseProtocol()
                ? "GaiaDesktopInstance" : "GaiaDesktopSelfHostedInstance");

            if (keyInstance.IsCurrent)
            {
                keyInstance.Activated += OnActivated;
                // A cold toast launch must start the UI and register its COM callback
                // before Windows App SDK can supply notification activation data.
                return false;
            }

            var args = AppInstance.GetCurrent().GetActivatedEventArgs();
            var launchIntent = AppLaunchIntent.FromActivation(args);
            RedirectActivationTo(args, keyInstance, launchIntent.HasAnyIntent ? launchIntent : InitialLaunchIntent);
            return true;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr CreateEvent(
            IntPtr lpEventAttributes, bool bManualReset,
            bool bInitialState, string? lpName);

        [DllImport("kernel32.dll")]
        private static extern bool SetEvent(IntPtr hEvent);

        [DllImport("ole32.dll")]
        private static extern uint CoWaitForMultipleObjects(
            uint dwFlags, uint dwMilliseconds, ulong nHandles,
            IntPtr[] pHandles, out uint dwIndex);

        [DllImport("user32.dll")]
        static extern bool SetForegroundWindow(IntPtr hWnd);

        private static IntPtr redirectEventHandle = IntPtr.Zero;

        // Do the redirection on another thread, and use a non-blocking
        // wait method to wait for the redirection to complete.
        private static void RedirectActivationTo(
            AppActivationArguments args,
            AppInstance keyInstance,
            AppLaunchIntent launchIntent)
        {
            redirectEventHandle = CreateEvent(IntPtr.Zero, true, false, null);
            Task.Run(() =>
            {
                keyInstance.RedirectActivationToAsync(args).AsTask().Wait();
                SetEvent(redirectEventHandle);
            });

            uint CWMO_DEFAULT = 0;
            uint INFINITE = 0xFFFFFFFF;
            _ = CoWaitForMultipleObjects(
               CWMO_DEFAULT, INFINITE, 1,
               [redirectEventHandle], out uint handleIndex);

            if (!launchIntent.Background)
            {
                Process process = Process.GetProcessById((int)keyInstance.ProcessId);
                SetForegroundWindow(process.MainWindowHandle);
            }
        }

        private static void OnActivated(object? sender, AppActivationArguments args)
        {
            ExtendedActivationKind kind = args.Kind;
        }
    }
}
