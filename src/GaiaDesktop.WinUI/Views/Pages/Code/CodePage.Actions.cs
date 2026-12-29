using Gaia.Sdk.Code;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace GaiaDesktop.WinUI.Views.Pages;

public sealed partial class CodePage
{
    private ContentDialog? challenge;

    private void SetAction(AppBarButton button, string action)
    {
        button.Visibility = model.Access?.Allows(model.Detail, action) == true ? Visibility.Visible : Visibility.Collapsed;
        button.IsEnabled = model.Allows(action);
    }

    private async void InspectTray(object sender, RoutedEventArgs args)
    {
        if (lifetime == null || challenge != null) return;

        var token = lifetime.Token;
        try
        {
            await InspectTrayAsync(token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // Navigation or an account change ended this page's visit.
        }
    }

    private async Task InspectTrayAsync(CancellationToken token)
    {
        var pid = new TextBox { Header = "Tray process ID", MaxLength = 10 };
        var content = new StackPanel { Spacing = 10 };
        content.Children.Add(Description($"From the GAIA Local Agent Preview tray menu, allow status checks for process {Environment.ProcessId}. Enter the tray’s process ID below. This only checks the connection."));
        content.Children.Add(pid);
        if (!await ShowDecisionAsync("Local Agent", content, "Check") || token.IsCancellationRequested) return;

        var state = int.TryParse(pid.Text, out var id)
            ? await WindowsAgentStatus.ReadAsync(id, token) : WindowsAgentState.Unavailable;
        if (token.IsCancellationRequested) return;

        bool canCheck = state is not (WindowsAgentState.Denied or WindowsAgentState.Unavailable)
            && await WindowsAgentStatus.CanCheckUpdatesAsync(id, token);
        if (token.IsCancellationRequested) return;

        var summary = Description($"Device status · {WindowsAgentStatus.Describe(state)}");
        if (!await ShowDecisionAsync("Local Agent", summary, canCheck ? "Check for updates" : null) ||
            !canCheck || token.IsCancellationRequested) return;

        var result = await WindowsAgentStatus.RequestUpdateCheckAsync(id, token);
        if (!token.IsCancellationRequested)
            await ShowDecisionAsync("Local Agent updates", Description(WindowsAgentStatus.UpdateCheckResult(result)), null);
    }

    private async void PairClick(object sender, RoutedEventArgs args)
    {
        if (challenge != null || lifetime == null) return;
        var visit = lifetime;
        var ticket = await model.PairAsync(visit.Token);
        if (lifetime != visit || ticket == null || !model.CanPair) return;

        var content = new StackPanel { Spacing = 10 };
        content.Children.Add(Description("Open GAIA Code on your device. Connect to this server and enter the one-time code."));
        if (model.PairingEndpoint is { } endpoint)
        {
            content.Children.Add(new TextBlock { Text = "Server", FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
            var endpointLabel = Description(endpoint);
            endpointLabel.IsTextSelectionEnabled = true;
            content.Children.Add(endpointLabel);
        }
        content.Children.Add(new TextBlock { Text = "Pairing code", FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
        content.Children.Add(new TextBlock
        {
            Text = ticket.Code,
            FontFamily = new Microsoft.UI.Xaml.Media.FontFamily("Consolas"),
            FontSize = 26,
            IsTextSelectionEnabled = true,
            TextWrapping = TextWrapping.Wrap
        });
        content.Children.Add(Description($"Expires at {ticket.ExpiresAt.ToLocalTime():T}. Keep this code private."));
        await ShowDecisionAsync("Pair GAIA Code", content, null);
    }

    private async void InspectRetainedClick(object sender, RoutedEventArgs args)
    {
        if (lifetime != null && model.Detail is { } session)
            await model.ActAsync(session, "snapshot", null, null, null, lifetime.Token);
    }

    private async void RecoverClick(object sender, RoutedEventArgs args)
    {
        if (!model.Allows("recover") || model.Detail is not { } session || challenge != null) return;
        var text = $"{session.Repository} · {session.Host}\n{session.Branch}\nReview  {session.Review?.Revision}\n\n" +
            "Verify the retained files against this review. No interrupted command or queued follow-up will run again.";
        if (await ShowDecisionAsync("Verify retained checkout?", Description(text), "Verify") && lifetime != null)
            await model.ActAsync(session, "recover", null, null, null, lifetime.Token);
    }

    private async void RerunClick(object sender, RoutedEventArgs args)
    {
        if (lifetime != null && model.Detail is { } session)
            await model.ActAsync(session, "rerun", null, null, null, lifetime.Token);
    }

    private async void CommentClick(object sender, RoutedEventArgs args)
    {
        if (model.Detail is not { } session || !model.Allows("comment")) return;
        var paths = (session.Review?.Files ?? []).OfType<CodeChange>().Select(file => file.Path).Prepend("Entire review").ToArray();
        var file = new ComboBox { Header = "Comment on", ItemsSource = paths, SelectedIndex = 0, HorizontalAlignment = HorizontalAlignment.Stretch };
        var line = new TextBox { Header = "Line (optional)", IsEnabled = false };
        file.SelectionChanged += (_, _) => line.IsEnabled = file.SelectedIndex > 0;
        var note = new TextBox { Header = "Comment", AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 90 };
        var content = new StackPanel { Spacing = 8 };
        content.Children.Add(file);
        content.Children.Add(line);
        content.Children.Add(note);
        bool CanPost() => !string.IsNullOrWhiteSpace(note.Text) && (!line.IsEnabled || line.Text.Length == 0 ||
            (int.TryParse(line.Text, NumberStyles.None, CultureInfo.InvariantCulture, out int value) && value > 0));

        void Changed(object _, object __)
        {
            if (challenge != null) challenge.IsPrimaryButtonEnabled = CanPost();
        }
        note.TextChanged += Changed;
        line.TextChanged += Changed;
        file.SelectionChanged += Changed;

        if (await ShowDecisionAsync("Add review comment", content, "Post comment", false) && lifetime != null && CanPost())
        {
            int? number = line.IsEnabled && line.Text.Length > 0 ? int.Parse(line.Text, CultureInfo.InvariantCulture) : null;
            await model.ActAsync(session, "comment", note.Text.Trim(), file.SelectedIndex > 0 ? paths[file.SelectedIndex] : null,
                number, lifetime.Token);
        }
    }

    private async void CommitClick(object sender, RoutedEventArgs args) => await PublishAsync("commit");

    private async void PushClick(object sender, RoutedEventArgs args) => await PublishAsync("push");

    private async void DraftClick(object sender, RoutedEventArgs args) => await PublishAsync("draft");

    private async Task PublishAsync(string action)
    {
        if (model.Detail is not { } session || !model.Allows(action)) return;
        if (model.LocalReview && (lifetime == null || !await model.VerifyWorkspaceAsync(lifetime.Token) ||
            model.Detail != session || !model.Allows(action))) return;
        var visit = lifetime;
        if (visit == null) return;

        var (title, label) = action switch
        {
            "draft" => ("Open draft pull request?", "Open draft"),
            "push" => ("Push commit", "Push"),
            "commit" => ("Commit changes", "Commit"),
            _ => throw new ArgumentOutOfRangeException(nameof(action))
        };
        bool push = action == "push";
        var (content, message) = PublicationPrompt(session, push, action == "draft");
        if (await ShowDecisionAsync(title, content, label, push) && visit == lifetime)
            await model.ActAsync(session, action, push ? null : message.Text.Trim(), null, null, visit.Token);
    }

    private (StackPanel Content, TextBox Message) PublicationPrompt(CodeSession session, bool push, bool draft)
    {
        var message = new TextBox { Header = draft ? "Pull request title" : "Commit message", MaxLength = draft ? 200 : 500 };
        var content = new StackPanel { Spacing = 8 };
        content.Children.Add(Description(session.PublicationSummary));
        if (push)
            content.Children.Add(Description($"Push {session.CommitSha ?? "the reviewed commit"} to {session.Destination}?"));
        else
        {
            content.Children.Add(Description(draft ? $"Open a GitHub draft for {session.Pushed}?\n{session.Destination}" : "Commit all reviewed files in this workspace. Pushing requires separate approval."));
            content.Children.Add(message);
            message.TextChanged += (_, _) =>
            {
                if (challenge != null) challenge.IsPrimaryButtonEnabled = !string.IsNullOrWhiteSpace(message.Text);
            };
        }

        return (content, message);
    }

    private async Task<bool> ShowDecisionAsync(string title, FrameworkElement content, string? label, bool enabled = true,
        ContentDialogButton defaultAction = ContentDialogButton.Close)
    {
        if (challenge != null || lifetime == null) return false;
        var dialog = new ContentDialog
        {
            Title = title,
            XamlRoot = XamlRoot,
            Content = new ScrollViewer { Content = content, MaxHeight = Math.Clamp(ActualHeight - 210, 130, 520), Padding = new Thickness(0, 0, 12, 0) },
            CloseButtonText = label == null ? "Done" : "Cancel",
            PrimaryButtonText = label ?? "",
            IsPrimaryButtonEnabled = enabled,
            DefaultButton = defaultAction
        };
        challenge = dialog;
        try
        {
            return await dialog.ShowAsync() == ContentDialogResult.Primary && challenge == dialog;
        }
        finally
        {
            if (challenge == dialog) challenge = null;
        }
    }

    private static TextBlock Description(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap };
}
