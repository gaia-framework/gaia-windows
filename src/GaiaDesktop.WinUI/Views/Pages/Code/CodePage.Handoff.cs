using Gaia.Sdk.Code;
using GaiaDesktop.Shared.ViewModels.Code;
using Microsoft.UI.Xaml;
using System;
using System.Linq;
using System.Threading.Tasks;
using Windows.System;

namespace GaiaDesktop.WinUI.Views.Pages;

public sealed partial class CodePage
{
    private string? repositoryOwner;

    private CodeTarget? SelectedRepository =>
        model.Access != null && Target.Visibility == Visibility.Visible ? Target.SelectedItem as CodeTarget : null;

    private static string SessionLocation(CodeSession session)
    {
        var modelLabel = CodeEffortOption.Describe(session.Model, session.ReasoningEffort);
        return session.ChatOnly ? $"Chat  ·  {modelLabel}" :
            $"{session.Repository}  ·  {session.Host}  ·  {modelLabel}  ·  {session.Branch}";
    }

    private string ChatHint()
    {
        if (model.Access?.RepositoryOptional != true || model.Detail is { ChatOnly: false }) return "";
        var suggested = model.Access.Targets?.FirstOrDefault(item => item.Id == model.Detail?.SuggestedTargetId);
        return suggested == null ? "Chat without opening a checkout." : $"Suggested repository · {suggested.Caption}";
    }

    private void ChooseRepository(object sender, RoutedEventArgs args)
    {
        TaskBranch.Text = "";
        Target.SelectedItem = null;
        RenderComposer(model.Detail);
        if (Target.Visibility == Visibility.Visible) Target.IsDropDownOpen = true;
    }

    private void RenderRepository(CodeSession? session)
    {
        if (repositoryOwner != session?.Id)
        {
            repositoryOwner = session?.Id;
            UseRepository.IsChecked = false;
            Target.SelectedItem = null;
        }

        var optional = model.Access is { RepositoryOptional: true };
        var available = session == null || model.Access?.CanAttachRepository(session) == true;
        var choosing = available && (!optional || UseRepository is { IsChecked: true });
        UseRepository.Visibility = optional && available && model.Access?.Targets?.Length > 0
            ? Visibility.Visible : Visibility.Collapsed;
        UseRepository.IsEnabled = !model.Busy;
        UseRepository.Content = choosing ? "Remove repository" : "Choose repository";
        Target.Visibility = choosing ? Visibility.Visible : Visibility.Collapsed;
        TaskBranch.Visibility = choosing && (model.Access?.CustomBranches == true || TaskBranch.Text.Length > 0)
            ? Visibility.Visible : Visibility.Collapsed;
        RestoreSelection(optional);
        if (optional && session == null && !choosing) Send.Content = "Start chat";
        if (session != null && choosing) Send.Content = "Attach and send";
    }

    private void RestoreSelection(bool optional)
    {
        var previous = SelectedRepository?.Id;
        Target.ItemsSource = model.Access?.Targets;
        Target.SelectedItem = model.Access?.Targets?.FirstOrDefault(item => item.Id == previous)
            ?? (optional || HasDraft ? null : model.Access?.Targets?.FirstOrDefault());
    }

    private async void OpenCodeClick(object sender, RoutedEventArgs args)
    {
        if (challenge != null || lifetime is not { } visit || model.Detail is not { } session ||
            CodeSessionLinks.Native(session.Id) is not { } native) return;

        var web = CodeSessionLinks.Web(model.Access?.WebOrigin, session.Id);
        bool Current() => visit == lifetime && model.Detail?.Id == session.Id;
        if (await OpenLinkAsync(native, checkHandler: true) || !Current()) return;
        if (web != null)
        {
            var proceed = await ShowDecisionAsync("Open GAIA Code on the web?",
                Description($"The Windows app could not open. Continue at {web.Authority} with this session ID? You may need to pair again."), "Open web");
            if (!proceed || !Current() || await OpenLinkAsync(web, checkHandler: false)) return;
        }

        if (Current())
            await ShowDecisionAsync("Open GAIA Code", Description(
                "Install GAIA Code for Windows, then use Pair GAIA Code to connect it to this server. Choose this session from your task list."), null);
    }

    private static async Task<bool> OpenLinkAsync(Uri link, bool checkHandler)
    {
        try
        {
            if (checkHandler && await Launcher.QueryUriSupportAsync(link, LaunchQuerySupportType.Uri) != LaunchQuerySupportStatus.Available)
                return false;

            return await Launcher.LaunchUriAsync(link);
        }
        catch (Exception error) when (error is InvalidOperationException or UnauthorizedAccessException or
            System.Runtime.InteropServices.COMException)
        {
            return false;
        }
    }
}
