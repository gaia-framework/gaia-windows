using Gaia.Sdk.Code;
using Gaia.Sdk.Core;
using GaiaDesktop.Shared.Services.Auth;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using System;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace GaiaDesktop.WinUI.Views.Pages;

public sealed partial class CodePage
{
    private static string PlatformLabel(string? platform) => platform switch
    {
        "web" => "Web browser",
        "windows" => "Windows",
        "ios" => "iPhone",
        "ipados" => "iPad",
        "macos" => "Mac",
        "android" => "Android",
        _ => platform ?? "Code"
    };

    private const string PendingDevice = "pending";
    private const string DevicesTitle = "Paired devices";
    private sealed record DeviceSelection(CodeDevice Device, bool Remove);

    private async void DevicesClick(object sender, RoutedEventArgs args)
    {
        var visit = lifetime;
        if (challenge != null || visit == null || !model.CanPair) return;

        var token = visit.Token;
        var account = await DeviceAccountAsync(visit);
        if (account == null || visit != lifetime || !model.CanPair) return;
        var devices = await model.DevicesAsync(token);
        while (visit == lifetime && devices != null && model.CanPair)
        {
            DeviceSelection? selected = null;
            var panel = DeviceListPanel(account, devices, choice =>
            {
                selected = choice;
                challenge?.Hide();
            });
            bool reload = await ShowDecisionAsync(DevicesTitle, panel, "Refresh");
            if (visit != lifetime || !model.CanPair) return;
            if (selected == null && !reload) return;
            devices = selected == null ? await model.DevicesAsync(token)
                : await ReviewDeviceAsync(account, selected, devices, visit);
        }
    }

    private async Task<string?> DeviceAccountAsync(CancellationTokenSource visit)
    {
        try
        {
            var user = await App.Current.ServiceHost.Services.GetRequiredService<IAuthService>().GetCurrentUserAsync();
            var account = string.IsNullOrWhiteSpace(user.Email) ? user.Name : user.Email;
            if (string.IsNullOrWhiteSpace(account)) throw new InvalidOperationException();
            return account;
        }
        catch (Exception error) when (error is HttpRequestException or OperationCanceledException or GaiaApiException
            or InvalidOperationException or System.Text.Json.JsonException)
        {
            if (visit == lifetime)
                await ShowDecisionAsync(DevicesTitle, Description("Couldn’t confirm your account. Sign in again and retry."), null);
            return null;
        }
    }

    private StackPanel DeviceListPanel(string account, CodeDevice[] devices, Action<DeviceSelection> select)
    {
        var panel = new StackPanel { Spacing = 12 };
        panel.Children.Add(Description($"{account}\n{model.PairingEndpoint}"));
        panel.Children.Add(Description("Approve only a device you opened yourself. Removing a device blocks further access. Accepted runs continue unless you stop them."));
        if (devices.Length == 0) panel.Children.Add(Description("No paired Code devices."));
        foreach (var device in devices.OrderByDescending(d => d.State == PendingDevice))
            panel.Children.Add(DeviceRow(device, select));
        return panel;
    }

    private static StackPanel DeviceRow(CodeDevice device, Action<DeviceSelection> select)
    {
        var row = new StackPanel { Spacing = 5 };
        var label = device.Label ?? $"Session {device.Id[..8]}";
        var status = device.State switch { PendingDevice => "Waiting for approval", "trusted" => "Trusted", _ => "Temporary" };
        row.Children.Add(new TextBlock { Text = label, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
        var expiry = device.UntilRemoved ? "Until removed" : $"Expires {device.ExpiresAt.LocalDateTime:g}";
        row.Children.Add(Description($"{status} · {PlatformLabel(device.Platform)} · {expiry}"));
        if (device.LastUsedAt is { } date) row.Children.Add(Description($"Last used {date.LocalDateTime:g}"));
        if (device.State == PendingDevice) row.Children.Add(Description($"Matching code   {device.VerificationCode}"));
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        if (device.State is PendingDevice or "trusted")
            AddAction(device.State == PendingDevice ? "Review" : "Verify again", false);
        AddAction("Remove", true);
        row.Children.Add(actions);
        return row;

        void AddAction(string text, bool revoke)
        {
            var button = new Button { Content = text };
            AutomationProperties.SetName(button, $"{text} {label}");
            button.Click += (_, _) => select(new(device, revoke));
            actions.Children.Add(button);
        }
    }

    private async Task<CodeDevice[]?> ReviewDeviceAsync(string account, DeviceSelection selected,
        CodeDevice[] devices, CancellationTokenSource visit)
    {
        var token = visit.Token;
        var (request, remove) = selected;
        var confirmation = new StackPanel { Spacing = 10 };
        confirmation.Children.Add(Description($"{account}\n{model.PairingEndpoint}\n{request.Label ?? request.Id[..8]} · {PlatformLabel(request.Platform)}"));
        var until = new CheckBox { Content = "Keep signed in until removed", IsChecked = false };
        var action = "Verify again";
        if (remove)
        {
            action = "Remove";
            confirmation.Children.Add(Description("Remove this device and end its interactive access? Running tasks will continue."));
        }
        else if (request.State == PendingDevice)
        {
            action = "Approve";
            confirmation.Children.Add(Description("Check that the device shows this exact code. It can access approved repositories, including edits and commands where allowed."));
            confirmation.Children.Add(new TextBlock { Text = request.VerificationCode, FontSize = 28, CharacterSpacing = 120 });
            var policy = await LoadDevicePolicyAsync(visit);
            if (policy == null || visit != lifetime || !model.CanPair) return null;
            confirmation.Children.Add(Description($"Access expires after {policy.IdleDays} days of inactivity."));
            if (policy.AllowUntilRemoved && request.CanStayUntilRemoved) confirmation.Children.Add(until);
        }
        else
            confirmation.Children.Add(Description("Confirm this device can request actions that need a recent sign-in. Review the action in Code before trying again."));

        if (!await ShowDecisionAsync(action + " device?", confirmation, action)) return devices;
        if (visit != lifetime || !model.CanPair) return null;
        var updated = await model.DevicesAsync(token, request, remove, until.IsChecked == true);
        if (visit == lifetime && model.NeedsDeviceSignIn) await VerifySignInAsync();
        return updated;
    }

    private async Task<CodeDevicePolicy?> LoadDevicePolicyAsync(CancellationTokenSource visit)
    {
        try
        {
            if (!Uri.TryCreate(model.PairingEndpoint, UriKind.Absolute, out var server)) return null;
            var policy = await CodeConnection.DevicePolicyAsync(server, visit.Token);
            return policy.Enabled ? policy : null;
        }
        catch (Exception error) when (error is HttpRequestException or OperationCanceledException or ArgumentException
            or System.Text.Json.JsonException)
        {
            if (visit == lifetime)
                await ShowDecisionAsync("Device policy unavailable", Description("Check your connection and review this request again."), null);
            return null;
        }
    }

    private async Task VerifySignInAsync()
    {
        var visit = lifetime;
        if (!await ShowDecisionAsync("Verify your sign-in?",
            Description("After you sign in, reopen Paired devices and review the request again. No approval will be sent automatically."),
            "Sign in") || visit != lifetime || visit == null) return;

        try
        {
            await App.Current.ServiceHost.Services.GetRequiredService<IAuthService>().SignInAsync();
        }
        catch (Exception)
        {
            if (visit == lifetime)
                await ShowDecisionAsync("Sign-in incomplete", Description("Your device approval was not submitted. Try again from Paired devices."), null);
        }
    }
}
