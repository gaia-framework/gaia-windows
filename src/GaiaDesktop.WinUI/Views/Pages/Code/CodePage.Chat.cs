using Gaia.Sdk.Code;
using Gaia.Sdk.Contracts.Dto.Conversations;
using Gaia.Sdk.Core;
using GaiaDesktop.Shared.Enums;
using GaiaDesktop.Shared.Services.Common.Navigation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using System;
using System.Linq;

namespace GaiaDesktop.WinUI.Views.Pages;

internal class CodeGithubVisit
{
    private static IServiceProvider Services => App.Current.ServiceHost.Services;
    protected static INavigationService Navigation => Services.GetRequiredService<INavigationService>();
    private static (string, long?) Scope => (Services.GetRequiredService<IGaiaEndpointProvider>().ApiBaseUrl,
        (Services.GetRequiredService<IGaiaTokenProvider>() as IGaiaAuthorizationNotifications)?.AuthorizationGeneration);
    private readonly (string, long?) owner = Scope;

    public bool Current => owner == Scope;

    public static void ManageGithub() => Navigation.NavigateTo(NavigationPageKeys.IntegrationsSettingsPage, new CodeGithubVisit());
}

internal sealed class CodeVisit(ConversationDto conversation, string? task, bool manage) : CodeGithubVisit
{
    public ConversationDto Conversation { get; } = conversation;
    public string? TaskId { get; } = task;
    public bool Manage { get; set; } = manage;

    public static void Open(ConversationDto conversation, string? task, bool manage) =>
        Navigation.NavigateTo(NavigationPageKeys.CodePage, new CodeVisit(conversation, task, manage));

    public void Return()
    {
        if (Current) Navigation.NavigateTo(NavigationPageKeys.ChatPage, Conversation);
    }
}

public sealed partial class CodePage
{
    private CodeVisit? source;

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        source = e.Parameter as CodeVisit;
    }

    private async void BackToChat(object sender, RoutedEventArgs args)
    {
        if (lifetime == null || model.Busy || source is not { Current: true }) return;
        if (HasDraft && !await ShowDecisionAsync("Discard your draft?",
            Description("Returning to chat clears the unsent Code instructions."), "Discard")) return;
        if (lifetime != null) source.Return();
    }

    private async void GithubClick(object sender, RoutedEventArgs args)
    {
        if (HasDraft && !await ShowDecisionAsync("Discard your draft?",
            Description("Opening Integrations clears the unsent Code instructions."), "Discard")) return;
        OpenGithub();
    }

    private void OpenGithub()
    {
        if (lifetime != null && model.Access != null && generation == auth?.AuthorizationGeneration)
            CodeGithubVisit.ManageGithub();
    }

    private async void AddRepositoryClick(object sender, RoutedEventArgs args)
    {
        if (lifetime is not { } visit || model.Busy || challenge != null) return;
        var page = 1;
        while (lifetime == visit)
        {
            var catalog = await model.ListGithubAsync(page, visit.Token);
            if (lifetime != visit || catalog == null) return;
            if (!catalog.Connected)
            {
                if (await ShowDecisionAsync("GitHub", Description(
                    "Link a GitHub account in Assistant’s Integrations, then return to Code to choose a repository."), "Manage GitHub"))
                    OpenGithub();
                return;
            }

            var picker = new ComboBox { Header = "Repository", ItemsSource = catalog.Available,
                DisplayMemberPath = nameof(CodeGitHubRepository.Repository), HorizontalAlignment = HorizontalAlignment.Stretch };
            var panel = new StackPanel { Spacing = 10 };
            panel.Children.Add(Description("Add a repository to Code using your existing GitHub connection. No task will start."));
            if (catalog.Available.Length > 0) panel.Children.Add(picker);
            else panel.Children.Add(Description("No more repositories are available on this page. Check your GitHub installation access."));
            var detail = Description("");
            panel.Children.Add(detail);
            picker.SelectionChanged += (_, _) =>
            {
                if (picker.SelectedItem is not CodeGitHubRepository choice || challenge == null) return;
                detail.Text = $"{choice.Repository} · {choice.Branch} · {(choice.Private ? "Private" : "Public")}";
                challenge.IsPrimaryButtonEnabled = true;
                challenge.PrimaryButtonText = "Add repository";
            };

            var label = catalog.HasMore ? "Next page" : catalog.Available.Length == 0 ? null : "Add repository";
            if (!await ShowDecisionAsync("Add from GitHub", panel, label, catalog.HasMore) || visit != lifetime) return;
            if (picker.SelectedItem is CodeGitHubRepository selected)
            {
                if (await model.ImportGithubAsync(selected, visit.Token) && lifetime == visit &&
                    model.Access?.Targets?.FirstOrDefault(t => t.Name == selected.Repository) is { } imported)
                {
                    UseRepository.IsChecked = true;
                    RenderComposer(model.Detail);
                    Target.SelectedItem = imported;
                }
                return;
            }
            if (!catalog.HasMore || ++page > 1000) return;
        }
    }
}
