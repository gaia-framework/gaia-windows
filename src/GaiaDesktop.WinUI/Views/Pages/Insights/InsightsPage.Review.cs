using System;
using System.Globalization;
using System.Threading.Tasks;
using Gaia.Sdk.Contracts.Dto.Conversations;
using Gaia.Sdk.Insights;
using GaiaDesktop.Shared.Enums;
using GaiaDesktop.Shared.Services.Common.Navigation;
using GaiaDesktop.Shared.Services.Conversations;
using GaiaDesktop.Shared.ViewModels.Insights;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.System;

namespace GaiaDesktop.WinUI.Views.Pages;

public sealed partial class InsightsPage
{
    private async void Discuss(object sender, RoutedEventArgs args)
    {
        var discussion = await viewModel.ReviewDiscussionAsync((destination, draft) =>
            ConfirmAsync("Discuss with GAIA?",
                $"New regular chat · {destination}\n\n" +
                "This draft quotes only the summary. You can edit it before sending. Sending starts a saved chat, even if you usually use Fresh. Cancelling creates no chat.\n\n" +
                draft, "Open draft"), token);
        if (discussion != null && viewModel.Current && !token.IsCancellationRequested)
            NavigateFromDetail(discussion);
        else
            ArrangePanels();
    }

    private async void Feedback(object sender, RoutedEventArgs args)
    {
        if (sender is not FrameworkElement { Tag: string action })
            return;

        if (action == "mute" && !await ConfirmAsync("Stop similar suggestions?",
            "GAIA will stop showing similar suggestions. Existing reminders and tasks will continue.", "Stop suggestions"))
            return;

        await viewModel.FeedbackAsync(action, token);
        ArrangePanels();
    }

    private async void Snooze(object sender, RoutedEventArgs args)
    {
        if (sender is FrameworkElement { Tag: string value } && int.TryParse(value, CultureInfo.InvariantCulture, out var hours))
        {
            await viewModel.FeedbackAsync("snooze", token, TimeSpan.FromHours(hours));
            ArrangePanels();
        }
    }

    private async void Clear(object sender, RoutedEventArgs args)
    {
        if (await ConfirmAsync("Clear insight history?",
            "This removes closed insights across devices. Active and snoozed items, source records and independent tasks stay in place. Any unsaved settings will be discarded.",
            "Clear history"))
        {
            await viewModel.ClearHistoryAsync(token);
            ArrangePanels();
        }
    }

    private async void RevokeAll(object sender, RoutedEventArgs args)
    {
        if (await ConfirmAsync("Remove all Insights permissions?",
            "This turns off Insights, removes source permissions and Insights history, and stops alerts, briefings and voice offers across devices. Your source records and separate tasks stay in place.",
            "Remove permissions"))
        {
            await viewModel.RevokeAllAsync(token);
            ArrangePanels();
        }
    }

    private async void Review(object sender, RoutedEventArgs args)
    {
        if (sender is Button { Tag: InsightAction action })
        {
            await viewModel.ReviewAsync(action.Id, ReviewPreviewAsync, token, ChooseReminderTimeAsync);
            ArrangePanels();
        }
    }

    private Task<bool> ReviewPreviewAsync(InsightPreview preview)
    {
        var approval = preview.RequiresApproval ? "This step requires approval." : "No separate approval is required.";
        return ConfirmAsync(preview.Title,
            $"{preview.Description}\n\n{approval}\nPreview expires {preview.ExpiresAt.ToLocalTime():g}.", "Confirm");
    }

    private async void OpenSource(object sender, RoutedEventArgs args)
    {
        if (sender is not Button { DataContext: InsightCitation { CanOpenMessage: true } citation })
            return;

        var selected = viewModel.Selected;
        try
        {
            var services = App.Current.ServiceHost.Services;
            var conversation = await services.GetRequiredService<IConversationService>()
                .GetConversationByIdAsync(citation.Data.ConversationId!);

            if (token.IsCancellationRequested || !viewModel.Current || viewModel.Selected != selected)
                return;

            if (conversation == null || conversation.Id != citation.Data.ConversationId || conversation.Fresh != false ||
                conversation.AssistantId != viewModel.Scope.AssistantId ||
                conversation.ProjectId != viewModel.Scope.ProjectId)
            {
                await SyncAsync();
                await UnavailableAsync();
                return;
            }

            if (!await viewModel.RecheckCitationAsync(citation, token))
            {
                ArrangePanels();
                return;
            }

            NavigateFromDetail(new IdentitySourceTarget(ConversationDto.FromConversation(conversation),
                citation.Data.MessageId!, FromInsights: true), citation.Data.MessageId);
        }
        catch (Exception)
        {
            await UnavailableAsync();
        }
    }

    private async void OpenRun(object sender, RoutedEventArgs args)
    {
        var activity = (sender as Button)?.DataContext as InsightActivityRow;
        var id = activity?.Data.ConversationId ?? viewModel.Receipt?.ConversationId;
        var linked = activity?.IsLinkedAutomation ?? viewModel.Receipt?.Status == "review_requested";
        if (string.IsNullOrWhiteSpace(id) || !viewModel.Current)
            return;

        var selected = viewModel.Selected;
        try
        {
            var services = App.Current.ServiceHost.Services;
            var chat = await services.GetRequiredService<IConversationService>().GetConversationByIdAsync(id);
            if (token.IsCancellationRequested || !viewModel.Current || selected != viewModel.Selected)
                return;

            if (chat == null || chat.Id != id || chat.Fresh != !linked || chat.ProjectId != viewModel.Scope.ProjectId ||
                chat.AssistantId != null || viewModel.Scope.AssistantId != null)
            {
                await UnavailableAsync();
                return;
            }

            services.GetRequiredService<INavigationService>().NavigateTo(NavigationPageKeys.ChatPage,
                ConversationDto.FromConversation(chat));
        }
        catch (Exception)
        {
            await UnavailableAsync();
        }
    }

    private async void ReviewWebsite(object sender, RoutedEventArgs args)
    {
        if (sender is not Button { DataContext: InsightCitation { WebSource: { } uri } citation })
            return;

        if (!await ConfirmAsync("Open external website?", $"This link opens in your browser.\n\n{uri.AbsoluteUri}", "Open link"))
            return;

        if (!await viewModel.RecheckCitationAsync(citation, token))
        {
            ArrangePanels();
            return;
        }

        try
        {
            if (!await Launcher.LaunchUriAsync(uri))
                await UnavailableAsync();
        }
        catch (Exception)
        {
            await UnavailableAsync();
        }
    }

    private Task<bool> UnavailableAsync() => ConfirmAsync("Source unavailable",
        "This source could not be opened. It may no longer be available in this view.", "");

    private async Task<bool> ConfirmAsync(string title, string description, string confirm)
    {
        if (dialog != null || token.IsCancellationRequested || !viewModel.Current || XamlRoot == null)
            return false;

        dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            RequestedTheme = ActualTheme,
            Title = title,
            Content = new ScrollViewer
            {
                MaxHeight = 350,
                Content = new TextBlock
                {
                    Text = description,
                    TextWrapping = TextWrapping.Wrap,
                    IsTextSelectionEnabled = true,
                    Margin = new Thickness(0, 0, 20, 0)
                }
            },
            PrimaryButtonText = confirm,
            CloseButtonText = confirm.Length == 0 ? "Close" : "Cancel",
            DefaultButton = ContentDialogButton.Close
        };

        try
        {
            return await dialog.ShowAsync() == ContentDialogResult.Primary && !token.IsCancellationRequested && viewModel.Current;
        }
        catch (System.Runtime.InteropServices.COMException)
        {
            return false;
        }
        finally
        {
            dialog = null;
        }
    }
}
