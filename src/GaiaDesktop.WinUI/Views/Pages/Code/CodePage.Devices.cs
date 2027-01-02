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

    private async void DevicesClick(object sender, RoutedEventArgs args)
    {
        var visit = lifetime;
        if (challenge != null || visit == null || !model.CanPair) return;

        var token = visit.Token;
        string? account;
        try
        {
            var user = await App.Current.ServiceHost.Services.GetRequiredService<IAuthService>().GetCurrentUserAsync();
            account = string.IsNullOrWhiteSpace(user.Email) ? user.Name : user.Email;
            if (string.IsNullOrWhiteSpace(account)) throw new InvalidOperationException();
        }
        catch (Exception error) when (error is HttpRequestException or OperationCanceledException or GaiaApiException
            or InvalidOperationException or System.Text.Json.JsonException)
        {
            if (visit == lifetime)
                await ShowDecisionAsync("Paired devices", Description("Couldn’t confirm your account. Sign in again and retry."), null);
            return;
        }

        if (visit != lifetime || !model.CanPair) return;
        var devices = await model.DevicesAsync(token);
        while (visit == lifetime && devices != null && model.CanPair)
        {
            CodeDevice? selected = null;
            bool remove = false;
            var panel = new StackPanel { Spacing = 12 };
            panel.Children.Add(Description($"{account}\n{model.PairingEndpoint}"));
            panel.Children.Add(Description("Approve only a device you opened yourself. Removing a device blocks further access. Accepted runs continue unless you stop them."));
            if (devices.Length == 0) panel.Children.Add(Description("No paired Code devices."));
            foreach (var device in devices.OrderByDescending(d => d.State == "pending"))
            {
                var row = new StackPanel { Spacing = 5 };
                var label = device.Label ?? $"Session {device.Id[..8]}";
                var status = device.State switch { "pending" => "Waiting for approval", "trusted" => "Trusted", _ => "Temporary" };
                row.Children.Add(new TextBlock { Text = label, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
                var expiry = device.UntilRemoved ? "Until removed" : $"Expires {device.ExpiresAt.LocalDateTime:g}";
                row.Children.Add(Description($"{status} · {PlatformLabel(device.Platform)} · {expiry}"));
                if (device.LastUsedAt is { } date) row.Children.Add(Description($"Last used {date.LocalDateTime:g}"));
                if (device.State == "pending") row.Children.Add(Description($"Matching code   {device.VerificationCode}"));
                var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
                if (device.State is "pending" or "trusted")
                    AddAction(device.State == "pending" ? "Review" : "Verify again", false);
                AddAction("Remove", true);
                row.Children.Add(actions);
                panel.Children.Add(row);

                void AddAction(string text, bool revoke)
                {
                    var button = new Button { Content = text };
                    AutomationProperties.SetName(button, $"{text} {label}");
                    button.Click += (_, _) =>
                    {
                        selected = device;
                        remove = revoke;
                        challenge?.Hide();
                    };
                    actions.Children.Add(button);
                }
            }

            bool reload = await ShowDecisionAsync("Paired devices", panel, "Refresh");
            if (visit != lifetime || !model.CanPair) return;
            if (selected == null)
            {
                if (!reload) return;
                devices = await model.DevicesAsync(token);
                continue;
            }

            var request = selected;
            var confirmation = new StackPanel { Spacing = 10 };
            confirmation.Children.Add(Description($"{account}\n{model.PairingEndpoint}\n{request.Label ?? request.Id[..8]} · {PlatformLabel(request.Platform)}"));
            var until = new CheckBox { Content = "Keep signed in until removed", IsChecked = false };
            bool pending = request.State == "pending";
            if (remove)
                confirmation.Children.Add(Description("Remove this device and end its interactive access? Running tasks will continue."));
            else if (pending)
            {
                confirmation.Children.Add(Description("Check that the device shows this exact code. It can access approved repositories, including edits and commands where allowed."));
                confirmation.Children.Add(new TextBlock { Text = request.VerificationCode, FontSize = 28, CharacterSpacing = 120 });
                try
                {
                    if (!Uri.TryCreate(model.PairingEndpoint, UriKind.Absolute, out var server)) return;
                    var policy = await CodeConnection.DevicePolicyAsync(server, token);
                    if (visit != lifetime || !model.CanPair || !policy.Enabled) return;
                    confirmation.Children.Add(Description($"Access expires after {policy.IdleDays} days of inactivity."));
                }
                catch (Exception error) when (error is HttpRequestException or OperationCanceledException or ArgumentException
                    or System.Text.Json.JsonException)
                {
                    if (visit == lifetime)
                        await ShowDecisionAsync("Device policy unavailable", Description("Check your connection and review this request again."), null);
                    return;
                }
                if (request.CanStayUntilRemoved) confirmation.Children.Add(until);
            }
            else
                confirmation.Children.Add(Description("Confirm this device can request actions that need a recent sign-in. Review the action in Code before trying again."));

            string action = remove ? "Remove" : pending ? "Approve" : "Verify again";
            if (!await ShowDecisionAsync(action + " device?", confirmation, action)) continue;
            if (visit != lifetime || !model.CanPair) return;
            devices = await model.DevicesAsync(token, request, remove, until.IsChecked == true);
            if (visit == lifetime && model.NeedsDeviceSignIn)
            {
                await VerifySignInAsync();
                return;
            }
        }
    }

    private async Task VerifySignInAsync()
    {
        if (!await ShowDecisionAsync("Verify your sign-in?",
            Description("After you sign in, reopen Paired devices and review the request again. No approval will be sent automatically."),
            "Sign in") || lifetime == null) return;

        try
        {
            await App.Current.ServiceHost.Services.GetRequiredService<IAuthService>().SignInAsync();
        }
        catch (Exception)
        {
            if (lifetime != null)
                await ShowDecisionAsync("Sign-in incomplete", Description("Your device approval was not submitted. Try again from Paired devices."), null);
        }
    }
}
