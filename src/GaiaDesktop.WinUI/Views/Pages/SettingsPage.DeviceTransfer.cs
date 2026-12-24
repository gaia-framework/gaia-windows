using System;
using GaiaDesktop.Shared.ViewModels.Pages;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GaiaDesktop.WinUI.Views.Pages;

public sealed partial class SettingsPage
{
    private async void MoveDeviceClick(object sender, RoutedEventArgs args)
    {
        if (DataContext is not SettingsPageViewModel vm || sender is not Button button) return;
        button.IsEnabled = false;
        string message = "Finish local work, stop the Assistant helper, and confirm you’re signed in to the original account.";
        try
        {
            var known = await vm.GetTransferDeviceAsync();
            if (known is { } device && IsLoaded)
            {
                var content = new StackPanel { Spacing = 12, Margin = new Thickness(4, 4, 16, 4) };
                var pid = new TextBox { Header = "Tray process ID", MaxLength = 10 };
                content.Children.Add(new TextBlock
                {
                    TextWrapping = TextWrapping.Wrap,
                    Text = "In the standalone tray, select Connect device and use a device key issued for this device. " +
                        "The original sign-in, permissions and folders stay in Assistant."
                });
                content.Children.Add(new TextBlock
                {
                    TextWrapping = TextWrapping.Wrap,
                    IsTextSelectionEnabled = true,
                    Text = $"{device.Endpoint}\n{device.Device:D}"
                });
                content.Children.Add(new TextBlock
                {
                    TextWrapping = TextWrapping.Wrap,
                    Text = $"After connecting, allow a status check for Assistant process {Environment.ProcessId} in the tray. " +
                        "Verification checks this device and server before turning off Assistant’s agent startup. " +
                        "Choose sign-in startup separately in the tray."
                });
                content.Children.Add(pid);
                var dialog = new ContentDialog
                {
                    XamlRoot = XamlRoot,
                    Title = "Move this device?",
                    Content = new ScrollViewer { Content = content },
                    PrimaryButtonText = "Verify and switch",
                    CloseButtonText = "Cancel",
                    DefaultButton = ContentDialogButton.Close,
                    IsPrimaryButtonEnabled = false
                };
                pid.TextChanged += (_, _) => dialog.IsPrimaryButtonEnabled = int.TryParse(pid.Text, out var id) && id > 0;
                if (await dialog.ShowAsync() != ContentDialogResult.Primary || !IsLoaded ||
                    !int.TryParse(pid.Text, out var process)) return;
                message = await vm.CompleteTransferAsync(device.Endpoint, device.Device, process)
                    ? "This device is connected through the standalone tray. You can close Assistant."
                    : "The switch wasn’t completed. Check the tray connection, device ID and Windows startup settings.";
            }
        }
        catch (Exception)
        {
            message = "Couldn’t complete the switch. Check your connection and Windows startup settings before retrying.";
        }
        finally { button.IsEnabled = true; }
        if (IsLoaded && XamlRoot != null)
            await new ContentDialog { Title = "Local Agent", Content = message, CloseButtonText = "Done", XamlRoot = XamlRoot }.ShowAsync();
    }
}
